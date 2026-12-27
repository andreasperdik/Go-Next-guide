using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

/// <summary>Reading the mixer and the phone booth.</summary>
public class MachineReaderTests
{
    private readonly FakeGame _game = new();

    private Snapshot Run()
    {
        var reader = _game.Reader();
        var result = reader.Read();
        Assert.True(result.State == ReadState.Run, result.Message);
        Assert.Null(reader.ChoiceProblem);
        return result.Snapshot!;
    }

    private ulong Drop(string name, int tier, int most = int.MaxValue, float weight = 1, float again = 1)
    {
        var item = _game.Item(name, tier);
        _game.Set(item, "ItemDef", "MaxDropCopies", most);
        _game.Set(item, "Drop.ItemDef", "BaseDropWeight", weight);
        _game.Set(item, "Drop.ItemDef", "OwnedDropWeightMult", again);
        return item;
    }

    private ulong Machine(int uses)
    {
        var machine = _game.New("LootSmoothie");
        _game.Set(machine, "LootSmoothie", "costPerUse", 120);
        _game.Set(machine, "LootSmoothie", "UsesLeft", uses);
        return machine;
    }

    [Fact]
    public void The_mixer_shows_every_pair_and_what_can_come_out()
    {
        _game.StartRun();
        _game.Write(_game.Static("ItemCatalog", "All"), _game.List(Drop("Energy Drink", 0), Drop("Brittle", 1), Drop("Curse", 1), Drop("Lazy Bullets", 3, most: 1), Drop("Rage", 1, weight: 0.5f, again: 0.5f), Drop("Bait", 2), Drop("Turret", 2)));
        _game.Write(_game.Static("PlayerUnlocks", "s_items"), _game.TextSet("Energy Drink", "Brittle", "Lazy Bullets", "Rage", "Bait", "Turret"));
        _game.Write(_game.Static("RunContentFilter", "s_itemsOff"), _game.TextSet("Brittle"));
        _game.Write(_game.Static("RunContentFilter", "s_runItemsOff"), _game.TextSet("Bait"));
        _game.Write(_game.Static("ChestItems", "s_banished"), _game.TextSet("Turret"));
        _game.SetItems("Energy Drink", "Energy Drink", "Energy Drink", "Lazy Bullets", "Rage");
        Assert.Null(Run().Offer);

        var panel = _game.Show("SmoothieFloatUI");
        Assert.Null(Run().Offer);
        _game.Set(panel, "SmoothieFloatUI", "_machine", Machine(2));
        var offer = Run().Offer!;
        Assert.Equal((ChoiceKind.Mixer, 2), (offer.Kind, offer.Uses));
        Assert.Equal([("Energy Drink", 120)], offer.Cards.Select(c => (c.Name, c.Price ?? 0)));
        // Curse is locked, Bait is switched off for this run, Turret is banished, and you hold the only Lazy Bullets. Brittle was switched off later.
        Assert.Equal([new("Energy Drink", 0, 1), new("Brittle", 1, 1), new("Rage", 1, 0.25)], offer.Results);
    }

    [Fact]
    public void The_mixer_is_no_choice_without_a_pair_or_without_uses()
    {
        _game.StartRun();
        _game.Write(_game.Static("ItemCatalog", "All"), _game.List(Drop("Rage", 1)));
        var window = _game.Show("SmoothieMachineUI");
        _game.Set(window, "SmoothieMachineUI", "machine", Machine(3));
        _game.Set(window, "SmoothieMachineUI", "open", true);
        _game.SetItems("Rage");
        Assert.Null(Run().Offer);
        _game.SetItems("Rage", "Rage");
        Assert.NotNull(Run().Offer);
        _game.Set(window, "SmoothieMachineUI", "machine", Machine(0));
        Assert.Null(Run().Offer);
    }

    private ulong OpenBooth(int world = 0, params int[] visited)
    {
        var shard = _game.Crafted("0a", "Iron Shard", 0, 45, [8, 0, 0, 0, 0, 0, 0], [], (4, 0, 3));
        var blade = _game.Crafted("0j", "Oathsworn Blade", 2, 380, [22, 0, 0, 0, 12, 0, 1], [shard], (4, 0, 16), (0, 6, 1));
        var helm = _game.Crafted("0l", "Rampart Helm", 2, 330, [20, 0, 0, 0, 9, 0, 1], [shard], (0, 7, 15), (11, 0, 0.8f), (0, 12, 8), (0, 1, 5));
        _game.Write(_game.Static("ForgeCatalog", "s_all"), _game.Array(shard, blade, helm));
        _game.Write(_game.Static("ForgeState", "s_visited"), _game.IntSet(visited));
        _game.Write(_game.Static("ForgeState", "s_owned"), _game.Table(("0a", 2)));
        _game.Write(_game.Static("ForgeState", "s_dealt"), _game.Table(("0j", 11)));
        _game.Write(_game.Static("ForgeState", "s_bossDealt"), _game.Table(("0j", 30)));
        _game.Write(_game.Static("ForgeState", "s_linesFrom"), _game.Table(("0j", _game.Text("0l")), ("0l", _game.Text("0j"))));
        var counts = new int[116];
        (counts[4], counts[21], counts[30]) = (50, 12, 1);
        _game.Write(_game.Static("ResourceInventory", "s_counts"), _game.Ints(counts));
        _game.Write(_game.Static("ArmorPrestigeCosts", "kMapScenes"), _game.Array([.. Enumerable.Range(0, 10).Select(i => _game.Text($"Map {i}"))]));
        var ui = _game.Show("ForgeUI");
        _game.Set(ui, "ForgeUI", "world", world);
        _game.Set(ui, "ForgeUI", "_rows", _game.Array(_game.List(shard), _game.List(), _game.List(blade, helm)));
        _game.Set(ui, "ForgeUI", "open", true);
        return ui;
    }

    [Fact]
    public void The_phone_booth_shows_its_items_with_this_runs_bonuses_and_costs()
    {
        _game.StartRun();
        var ui = OpenBooth(0, 0);
        var offer = Run().Offer!;
        Assert.Equal(ChoiceKind.PhoneBooth, offer.Kind);
        var booth = offer.Booth!;
        Assert.False(booth.LeftBehind);
        Assert.Equal([50, 12, 1], new[] { "Iron", "Diamond", "Crown" }.Select(r => booth.Resources[r]));
        var (shard, blade, helm) = (booth.Items[0], booth.Items[1], booth.Items[2]);
        Assert.Equal((2, 45, 0.03), (shard.Owned, shard.Gold, Math.Round(shard.Stats["damage"], 6)));
        // The two completed items swapped their bonuses.
        Assert.Equal((1.0, 0.16), (helm.Stats["projectiles"], Math.Round(helm.Stats["damage"], 6)));
        Assert.Equal((0.15, 0.8), (Math.Round(blade.Stats["maxhp%"], 6), Math.Round(blade.Stats["regen"], 6)));
        Assert.Equal(["+8% totem charge speed"], blade.Extras);
        Assert.Equal(("Titan Slayer", null), (blade.Passive, helm.Passive));
        Assert.Equal(["0a"], blade.Parts);
        Assert.Equal((22, 12, 1), (blade.Costs["Iron"], blade.Costs["Diamond"], blade.Costs["Crown"]));
        Assert.Equal(1, helm.Costs["boss drop"]);
        _game.Set(ui, "ForgeUI", "open", false);
        Assert.Null(Run().Offer);
    }

    [Fact]
    public void A_second_world_has_a_price_after_the_superboss_and_until_it_is_unlocked()
    {
        _game.StartRun();
        var ui = OpenBooth(0, 0);
        _game.Write(_game.Static("ForgeState", "RerollPrices"), _game.Ints([500, 900]));
        Assert.Null(Run().Offer!.Booth!.SecondWorld);
        _game.Write(_game.Static("PrestigeObjectives", "s_superBossDown"), true);
        Assert.Equal(500, Run().Offer!.Booth!.SecondWorld);
        Assert.Equal("Crown", Run().Offer!.Booth!.Items[1].BossDrop);
        _game.Set(ui, "ForgeUI", "bonusView", true);
        Assert.Null(Run().Offer!.Booth!.SecondWorld);
        _game.Set(ui, "ForgeUI", "bonusView", false);
        _game.Write(_game.Static("ForgeState", "s_bonus"), _game.NumberTable(0));
        Assert.Null(Run().Offer!.Booth!.SecondWorld);
    }

    [Fact]
    public void A_world_that_the_player_never_visited_stays_hidden_like_in_the_game()
    {
        _game.StartRun();
        OpenBooth(0, 3);
        Assert.Null(Run().Offer);
        OpenBooth(0, 0, 3);
        Assert.True(Run().Offer!.Booth!.LeftBehind);
    }
}
