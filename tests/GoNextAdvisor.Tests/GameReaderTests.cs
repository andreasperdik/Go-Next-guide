using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

public class GameReaderTests
{
    private readonly FakeGame _game = new();

    private Snapshot Run()
    {
        var result = _game.Reader().Read();
        Assert.True(result.State == ReadState.Run, result.Message);
        return result.Snapshot!;
    }

    [Fact]
    public void Main_menu_is_no_run()
    {
        _game.Write(_game.Static("MainMenuScreen", "s_inMenu"), true);
        Assert.Equal(ReadState.NoRun, _game.Reader().Read().State);
    }

    [Fact]
    public void Classes_the_game_has_not_used_yet_are_no_run() => Assert.Equal(ReadState.NoRun, _game.Reader().Read().State);

    [Fact]
    public void Reads_character_stats_weapons_and_counted_items()
    {
        _game.StartRun("Gumi");
        _game.SetStat("critChance", 0.35f);
        _game.SetSlots(_game.Weapon(21, "Shotgun", 7), 0, _game.Weapon(47, "Blood Crescent", 3), 0);
        _game.SetItems("Brittle", "Goblin Glue", "Brittle");

        var run = Run();
        Assert.Equal("Gumi", run.Character);
        Assert.Equal(0.35, run.Stats["critchance"], 5);
        Assert.Equal([(1, "Shotgun", 7), (3, "Blood Crescent", 3)], run.Weapons.Select(w => (w.Slot, w.Name, w.Level)));
        Assert.Equal([("Brittle", 2), ("Goblin Glue", 1)], run.Items.Select(i => (i.Name, i.Count)));
        Assert.Null(run.NotSoloReason);
        Assert.Null(run.Offer);
    }

    [Fact]
    public void A_new_copy_shows_on_the_next_read()
    {
        _game.StartRun();
        var reader = _game.Reader();
        _game.SetItems("Brittle");
        Assert.Equal(1, reader.Read().Snapshot!.Items.Single().Count);
        _game.SetItems("Brittle", "Brittle");
        Assert.Equal(2, reader.Read().Snapshot!.Items.Single().Count);
    }

    [Fact]
    public void A_destroyed_player_is_no_run()
    {
        _game.StartRun();
        _game.Write(_game.InstanceOf("PlayerStats") + 0x10, 0UL);
        Assert.Equal(ReadState.NoRun, _game.Reader().Read().State);
    }

    [Fact]
    public void A_new_map_makes_new_objects_that_are_found_again()
    {
        _game.StartRun();
        var reader = _game.Reader();
        reader.Read();
        _game.StartRun();
        _game.SetStat("damageMult", 3);
        Assert.Equal(3, reader.Read().Snapshot!.Stats["damage"]);
    }

    [Fact]
    public void Another_class_in_the_slot_is_refused()
    {
        _game.StartRun();
        _game.MarkUnused("PlayerStats");
        _game.Class("PlayerStats", "SomethingElse");
        Assert.Equal(ReadState.NotReady, _game.Reader().Read().State);
    }

    [Fact]
    public void A_stat_that_is_not_a_number_is_refused()
    {
        _game.StartRun();
        _game.SetStat("critChance", float.NaN);
        var result = _game.Reader().Read();
        Assert.Equal(ReadState.NotReady, result.State);
        Assert.Null(result.Snapshot);
    }

    [Fact]
    public void Items_that_change_during_the_read_are_refused()
    {
        _game.StartRun();
        _game.SetItems("Brittle");
        var name = _game.Item("Brittle") + (ulong)_game.Layout.Classes["ItemDef"].Fields["Name"].Offset;
        _game.OnRead = at => { if (at == name) { _game.OnRead = null; _game.SetItems("Brittle", "Brittle"); } };
        Assert.Equal(ReadState.NotReady, _game.Reader().Read().State);
    }

    [Fact]
    public void Reads_offered_cards_only_while_they_are_shown()
    {
        _game.StartRun();
        _game.ShowCards(
            _game.Card("Power", "<b>+12% Damage</b>", 3, null, 1 << 0, (0, 0.12f)),
            _game.Card("Shotgun", "New weapon", 1, "IsWeapon", 1 << 0, (0, 0.5f)));

        var offer = Run().Offer!;
        Assert.Equal(2, offer.Rerolls);
        Assert.Equal("+12% Damage", offer.Cards[0].Description);
        Assert.Equal(2, offer.Cards[0].Tier);
        Assert.Equal(0.12, offer.Cards[0].Amounts["damage"], 5);
        Assert.Equal(CardKind.Weapon, offer.Cards[1].Kind);
        Assert.Empty(offer.Cards[1].Amounts);

        _game.Write(_game.Static("LevelUpUI", "IsShowing"), false);
        Assert.Null(Run().Offer);
    }

    [Theory]
    [InlineData("RankedMode", "Active", 1)]
    [InlineData("CoopRunMode", "Mode", 3)]
    [InlineData("ArcadeMode", "Current", 1)]
    [InlineData("NetworkServer", "active", 1)]
    [InlineData("NetworkClient", "connectState", 2)]
    public void Other_modes_are_not_solo(string cls, string field, int value)
    {
        _game.StartRun();
        _game.Write(_game.Static(cls, field), value);
        Assert.NotNull(Run().NotSoloReason);
    }

    [Fact]
    public void An_unreadable_mode_is_not_solo()
    {
        _game.StartRun();
        _game.MarkUnused("NetworkClient");
        Assert.NotNull(Run().NotSoloReason);
    }

    [Fact]
    public void Catalog_texts_lose_their_formatting()
    {
        _game.Write(_game.Static("ItemCatalog", "All"), _game.List(_game.Item("Brittle", 1)));
        var weapon = _game.New("WeaponDef");
        _game.Set(weapon, "WeaponDef", "Type", 21);
        _game.Set(weapon, "WeaponDef", "Name", _game.Text("Shotgun"));
        _game.Write(_game.Static("PowerUpCatalog", "Weapons"), _game.List(weapon));
        var catalog = _game.Reader().ReadCatalog()!;
        Assert.Equal("text of Brittle", catalog.Items.Single().Description);
        Assert.Equal("Shotgun", catalog.Weapons.Single().Type);
    }
}
