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
    [InlineData("RankedMode", "Coop", 1)]
    [InlineData("RankedMode", "Duel", 1)]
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
    public void A_ranked_solo_run_is_read_and_marked()
    {
        _game.StartRun();
        Assert.False(Run().Ranked);
        _game.Write(_game.Static("RankedMode", "Active"), 1);
        var run = Run();
        Assert.True(run.Ranked);
        Assert.Null(run.NotSoloReason);
        Assert.Null(run.WeaponSlots);
        _game.Write(_game.Static("RankedRandomAll", "s_latched"), 1);
        Assert.Equal(4, Run().WeaponSlots);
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

    [Fact]
    public void Max_hp_and_crit_damage_are_what_the_game_shows()
    {
        // The live run of 2026-12-26: the game showed 90/90 HP and 200% crit damage where 100 and 100% were stored.
        _game.StartRun();
        var health = _game.InstanceOf("PlayerHealth");
        _game.Set(health, "PlayerHealth", "maxHealth", 100);
        _game.Set(health, "PlayerHealth", "_authoredBase", 100);
        _game.SetStat("maxHealthMult", 0.9f);
        _game.SetStat("critDamageMult", 1);
        Assert.Equal(90, Run().MaxHealth);
        Assert.Equal(2, Run().Shown["critdamage"], 6);
        Assert.Equal(1, Run().Stats["critdamage"], 6);

        _game.Set(health, "PlayerHealth", "maxHealth", 130);
        Assert.Equal(120, Run().MaxHealth);
    }

    [Fact]
    public void Powerups_that_last_seconds_show_but_do_not_count_as_strength()
    {
        // The live run of 2026-12-26 at 21:44:33.
        _game.StartRun();
        _game.SetStat("damageMult", 10.123f);
        _game.SetStat("fireRateMult", 7.959f);
        _game.SetStat("powerupBoostMult", 1.21f);
        _game.SetStat("perKillDamageStack", 1);
        Assert.Equal(11.123, Run().Stats["damage"], 3);
        // Rage after a powerup that has no stat.
        _game.Write(_game.Static("PowerupManager", "s_buffs"), _game.Buffs(3, 4));
        var run = Run();
        Assert.Equal(["Rage"], run.Boosts);
        Assert.Equal(6.488, run.Stats["damage"], 0.002);
        Assert.Equal(3.52, run.Stats["attackspeed"], 0.002);
        Assert.Equal(11.123, run.Shown["damage"], 3);
        Assert.Equal(7.959, run.Shown["attackspeed"], 3);
    }

    [Fact]
    public void The_first_moments_of_a_map_are_not_read()
    {
        // In the live run of 2026-12-26, nearly every stat was too low in the first reading on the third map.
        _game.StartRun();
        var timer = _game.Show("GameTimer");
        _game.Set(timer, "GameTimer", "Elapsed", 0.8f);
        Assert.Equal(ReadState.NotReady, _game.Reader().Read().State);
        // A choice stops the clock, so it can't wait for later.
        _game.ShowCards(_game.Card("Shotgun", "Level 2", 0, "IsWeapon"));
        Assert.NotNull(Run().Offer);
        _game.Write(_game.Static("LevelUpUI", "IsShowing"), false);
        Assert.Equal(ReadState.NotReady, _game.Reader().Read().State);
        _game.Set(timer, "GameTimer", "Elapsed", 2.1f);
        Assert.Equal(ReadState.Run, _game.Reader().Read().State);
    }

    [Fact]
    public void Damage_holds_what_items_add_during_a_run()
    {
        // The live run of 2026-12-26: 548.8% was stored and the game showed 829%, with 30 different items for Gluttony and a full Stockholm Syndrome.
        _game.StartRun();
        _game.SetStat("damageMult", 5.488f);
        _game.SetStat("gluttonyItemDamageBonus", 1.8f);
        _game.SetStat("perKillDamageStack", 1);
        Assert.Equal(8.288, Run().Shown["damage"], 3);
        Assert.Equal(8.288, Run().Stats["damage"], 3);
    }

    [Fact]
    public void Bonuses_that_multiply_damage_show_but_do_not_make_other_bonuses_worth_less()
    {
        _game.StartRun();
        var health = _game.InstanceOf("PlayerHealth");
        _game.Set(health, "PlayerHealth", "maxHealth", 200);
        _game.Set(health, "PlayerHealth", "_authoredBase", 200);
        _game.Set(health, "PlayerHealth", "currentHealth", 50);
        // Rage at a quarter of the health, Plot Armor behind armor that stops half.
        _game.SetStat("rageDamagePerHpLostPct", 2);
        _game.SetStat("damageReductionMult", 0.5f);
        _game.SetStat("plotArmorDamagePerArmor", 2);
        _game.SetStat("runDamageMult", 1.5f);
        _game.SetStat("sickComboDamageBonus", 0.6f);
        _game.SetStat("_moveSpeedMult", 1.4f);
        _game.SetStat("hyperdriveDamagePerSpeed", 0.5f);
        _game.SetStat("fireRateMult", 1.2f);
        _game.SetStat("bossMusicBonus", 0.3f);
        _game.SetStat("overclockFireRateBonus", 0.1f);
        _game.SetStat("thornsDamage", 7);
        _game.SetStat("thornsMaxHpPct", 0.15f);
        var run = Run();
        Assert.Equal(1 + 1.5 + 1 + 0.5 + 0.3, run.Stats["damage"], 4);
        Assert.Equal(4.3 * 1.6 * 1.2, run.Shown["damage"], 4);
        Assert.Equal(1.6, run.Stats["attackspeed"], 4);
        Assert.Equal(37, run.Stats["thorns"], 4);

        // Two copies of Terms and Conditions, which also halve the health twice.
        _game.SetStat("termsHalvings", 2);
        Assert.Equal(4, Run().Shown["damage"] / Run().Stats["damage"] / 1.6 / 1.2, 4);
        _game.SetStat("termsHalvings", 7);
        Assert.Equal(65, Run().Shown["damage"] / Run().Stats["damage"] / 1.6 / 1.2, 3);
    }

    private void PokerHand(bool active, string hero = "", bool off = false)
    {
        var def = _game.New("WeaponDef");
        _game.Set(def, "WeaponDef", "Name", _game.Text("Playing Card"));
        _game.Set(def, "WeaponDef", "Type", 21);
        _game.Write(_game.Static("PowerUpCatalog", "Weapons"), _game.List(def));
        _game.Write(_game.Static("WeaponVariants", "All"), _game.List(_game.Variant("poker", 21, "Poker Hand", "Cards form a hand", hero), _game.Variant("other", 47, "Other", "")));
        _game.Write(_game.Static("WeaponVariants", "s_active"), _game.TextSet(active ? ["other", "poker"] : ["other"]));
        _game.Write(_game.Static("WeaponVariants", "s_heroOff"), _game.TextSet(off ? ["poker"] : []));
        _game.SetSlots(_game.Weapon(21, "Playing Card", 4), 0, 0, 0);
        _game.ShowCards(_game.Card("Playing Card", "High Card: 10% → 20%", 0, "IsWeapon"), _game.Card("Playing Card", "Fires random cards", 0, "IsWeapon"));
    }

    [Theory]
    [InlineData(true, "", false, "Poker Hand")]
    [InlineData(false, "", false, "Playing Card")]
    [InlineData(false, "Verdicta", false, "Poker Hand")]
    [InlineData(true, "Verdicta", true, "Playing Card")]
    public void A_variant_has_its_own_name_on_the_weapon_and_on_its_cards(bool active, string hero, bool off, string name)
    {
        _game.StartRun();
        PokerHand(active, hero, off);
        var run = Run();
        Assert.Equal(name, run.Weapons.Single().Name);
        Assert.All(run.Offer!.Cards, c => Assert.Equal(name, c.Name));
        Assert.Equal([1, 2], run.Offer.Cards.Select(c => c.Position));
        Assert.Equal("High Card: 10% → 20%", run.Offer.Cards[0].Description);
        Assert.Equal(name == "Poker Hand" ? "Cards form a hand" : "Fires random cards", run.Offer.Cards[1].Description);
    }

    [Fact]
    public void Weapon_damage_comes_from_the_games_count()
    {
        _game.StartRun();
        ulong Tally(string name, int kind, double damage)
        {
            var t = _game.New("Tally");
            _game.Set(t, "Tally", "Name", _game.Text(name));
            _game.Set(t, "Tally", "Kind", kind);
            _game.Set(t, "Tally", "Damage", damage);
            return t;
        }
        _game.Write(_game.Static("RunStats", "s_tallies"), _game.List(Tally("Shotgun", 0, 1234), Tally("Shotgun", 1, 9)));
        Assert.Equal(1234, Run().Weapons.Single().Damage);
    }

    [Fact]
    public void Reads_skulls_lamps_and_difficulty_when_the_game_has_them()
    {
        _game.StartRun();
        Assert.Equal((null, null, null, null), (Run().BossSkulls, Run().StreetLamps, Run().BonusBosses, Run().Difficulty));
        Assert.Null(Run().TotalDamage);
        _game.Write(_game.Static("PrestigeObjectives", "s_skullTotal"), 4);
        _game.Write(_game.Static("PrestigeObjectives", "s_skullsUsed"), 1);
        _game.Write(_game.Static("PrestigeObjectives", "s_lampTotal"), -1);
        _game.Write(_game.Static("WarboarBossSpawner", "s_bonusPerWave"), 2);
        _game.Write(_game.Static("RunDifficulty", "EnemyHealthMult"), 1.08f);
        _game.Write(_game.Static("RunStats", "TotalDamageDealt"), 1234.5);
        var run = Run();
        Assert.Equal((1, 4), run.BossSkulls);
        Assert.Null(run.StreetLamps);
        Assert.Equal(2, run.BonusBosses);
        Assert.Equal(0.08, run.Difficulty!.Value, 5);
        Assert.Equal(1234.5, run.TotalDamage);
        // Hubble Expansion makes all difficulty count half again.
        _game.Write(_game.Static("AstronomyItems", "s_run"), 1);
        Assert.Equal(0.12, Run().Difficulty!.Value, 5);
    }

    [Fact]
    public void Reads_the_health_bars_of_bosses()
    {
        _game.StartRun();
        Assert.Null(Run().Bosses);
        ulong Bar(bool used, double health, double max)
        {
            const string cls = "BossHealthBar.Slot";
            var slot = _game.New(cls);
            _game.Set(slot, cls, "inUse", used);
            _game.Set(slot, cls, "bossName", _game.Text("King"));
            _game.Set(slot, cls, "lastCur", health);
            _game.Set(slot, cls, "lastMax", max);
            return slot;
        }
        _game.Set(_game.Show("BossHealthBar"), "BossHealthBar", "_slots", _game.List(Bar(true, 2255, 2962), Bar(false, 10, 20), Bar(true, -1, -1)));
        Assert.Equal([new BossBar("King", 2255, 2962, false)], Run().Bosses!);
    }

    [Fact]
    public void Reads_the_clock_of_the_map_when_there_is_one()
    {
        _game.StartRun();
        Assert.Null(Run().MapSeconds);
        var timer = _game.Show("GameTimer");
        _game.Set(timer, "GameTimer", "Elapsed", 312.5f);
        Assert.Equal(312.5, Run().MapSeconds);
        _game.Set(timer, "GameTimer", "Elapsed", float.NaN);
        Assert.Null(Run().MapSeconds);
    }

    [Fact]
    public void Shows_what_a_merchant_and_a_vault_still_have()
    {
        _game.StartRun();
        var vendor = _game.OpenShop("VendorShopUI", [("Brittle", 250, false), ("Lucky Penny", 90, true), ("Gluttony", 1200, false)]);
        var offer = Run().Offer!;
        Assert.Equal(ChoiceKind.Merchant, offer.Kind);
        Assert.Equal([(1, "Brittle", 250), (3, "Gluttony", 1200)], offer.Cards.Select(c => (c.Position, c.Name, c.Price ?? -1)));
        // One thing per merchant.
        _game.Set(vendor, "VendorNPC", "hasPurchased", true);
        Assert.Null(Run().Offer);

        _game.OpenShop("VaultShopUI", [("Brittle", 0, false), ("Gluttony", 0, false), ("Lucky Penny", 0, false)]);
        offer = Run().Offer!;
        Assert.Equal(ChoiceKind.Vault, offer.Kind);
        Assert.Equal([0, 0, 0], offer.Cards.Select(c => c.Price ?? -1));
    }

    [Fact]
    public void Shows_an_altar_only_while_it_is_open()
    {
        _game.StartRun();
        var ui = _game.Show("AltarRewardUI");
        _game.Set(ui, "AltarRewardUI", "options", _game.Array(_game.Card("+12% Damage\n+5% Luck", "", 1), _game.Card("+20 Max HP\n+7% Range", "", 0)));
        Assert.Null(Run().Offer);
        _game.Set(ui, "AltarRewardUI", "open", true);
        Assert.Equal(["+12% Damage, +5% Luck", "+20 Max HP, +7% Range"], Run().Offer!.Cards.Select(c => c.Name));
        Assert.Equal("+12% Damage\n+5% Luck", Run().Offer!.Cards[0].Description);
        Assert.Equal(ChoiceKind.Altar, Run().Offer!.Kind);
    }

    [Fact]
    public void A_chest_is_not_read_before_it_shows_its_item()
    {
        _game.StartRun();
        var ui = _game.Show("ChestCinemaUI");
        _game.Set(ui, "ChestCinemaUI", "_rolled", _game.Item("Brittle"));
        _game.Set(ui, "ChestCinemaUI", "_phase", 4);
        _game.Set(ui, "ChestCinemaUI", "_btnReady", true);
        Assert.Null(Run().Offer);
        _game.Set(ui, "ChestCinemaUI", "_phase", 10);
        Assert.Equal("Brittle", Run().Offer!.Cards.Single().Name);
    }

    [Fact]
    public void A_choice_that_cannot_be_read_does_not_hide_the_build()
    {
        _game.StartRun();
        var ui = _game.Show("AltarRewardUI");
        _game.Set(ui, "AltarRewardUI", "open", true);
        _game.Set(ui, "AltarRewardUI", "options", 0x1234UL);
        Assert.Null(Run().Offer);
        Assert.Single(Run().Weapons);
    }
}
