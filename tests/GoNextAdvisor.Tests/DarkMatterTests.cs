using System.Text.Json;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

public sealed class DarkMatterTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private const string AllBought = "v=1;star=20,20,20,20,20,20,20,20;arm=7000,7000,7000;mod=1,1,1,1,1,1,1,1,1,1;one=1,1,1,1,1,1,1;ist=20,20,20,20,20,20,20,20,20,20;inm=,,,,,,,,,;chest=20;gold=20;bld=20,20,20,20,20,20,20,20;dm=0";
    private const string Branch = "Tesseract\tp|Flurry\tp|Rebound\tp|Overkill\ti|Smite";

    // Invented players. A real progress file must never be put in this repository.
    private static Collection Mine(int balance, string hole = "", string tree = "", string maps = "Tesseract", string passives = "", int materials = 0, string bosses = "", int astronomy = 0)
    {
        var bank = Enumerable.Repeat(materials, 115).ToArray();
        bank[90] = balance;
        var entries = new Dictionary<string, string>
        {
            ["unlocks.weapons"] = "Aura", ["unlocks.items"] = "Lucky Penny", ["passives.unlocked"] = passives, ["maps.visited"] = maps, ["unlocks.superbosses"] = bosses, ["astronomy.owned"] = $"{astronomy}",
            ["bank.resources"] = string.Join(',', bank), ["singularity.v1"] = hole, ["tree.layout.v1"] = "#2\n" + tree,
        };
        return new(Known, SaveData.Parse(JsonSerializer.Serialize(new { version = 1, seal = "x", entries = entries.Select(e => new { k = e.Key, v = e.Value }) }))!);
    }

    private static DarkAdvice Advise(Collection mine, Dictionary<string, WrittenBuild>? chosen = null) => new DarkMatterAdvisor(Known, new UnlockAdvisor(Known)).Advise(mine, chosen, Goal.Balanced);

    /// <summary>A build that wants these on top of its own parts.</summary>
    private static Dictionary<string, WrittenBuild> Wants(params string[] items)
    {
        var build = Known.CharacterBuilds.First(b => b.Character == "Agent Bald");
        return new() { [build.Character] = build with { Items = items } };
    }

    [Fact]
    public void Prices_follow_the_games_formulas()
    {
        Assert.Equal((104, 896, 7493), (DarkMatterAdvisor.StarPrice(1), DarkMatterAdvisor.StarPrice(20), Enumerable.Range(1, 20).Sum(DarkMatterAdvisor.StarPrice)));
        Assert.Equal((40, 160, 4000), (DarkMatterAdvisor.ArmPrice(1), DarkMatterAdvisor.ArmPrice(2), DarkMatterAdvisor.ArmPrice(10)));
        Assert.Equal((52, 65, 120), (DarkMatterAdvisor.BuildingPrice(1, 1), DarkMatterAdvisor.BuildingPrice(1, 2), DarkMatterAdvisor.GoldPrice(1)));
        Assert.Equal((900, 11000), (DarkMatterAdvisor.TreePrice(0, 24), DarkMatterAdvisor.TreePrice(23, 24)));
        Assert.Equal(new[] { -1, 0, 1, 1, 2, 16, 21, 22 }, new[] { 0, 1, 2, 3, 4, 21, 22, 23 }.Select(DarkMatterAdvisor.ParentOf));
    }

    [Fact]
    public void Names_one_purchase_and_says_whether_to_save()
    {
        var poor = Advise(Mine(1));
        Assert.False(poor.BuyNow);
        Assert.StartsWith("Save up for ", poor.Headline);
        Assert.Contains("you have 1 of", poor.Headline);
        var rich = Advise(Mine(5000));
        // The balance changes what can be paid, not what is best.
        Assert.Equal(poor.Next!.Name, rich.Next!.Name);
        Assert.True(rich.BuyNow);
        Assert.StartsWith("Buy now: ", rich.Headline);
        Assert.All(rich.Later, l => Assert.True(l.PerThousand <= rich.Next.PerThousand + 1e-9));
        Assert.Equal(rich.Later.Count, rich.Later.Select(l => l.Name).Distinct().Count());
    }

    [Fact]
    public void Counts_what_must_be_bought_first()
    {
        var advice = Advise(Mine(5000, AllBought, Branch), Wants("Smite"));
        Assert.Equal("Smite", advice.Next!.Name);
        Assert.Equal(["Flurry", "Rebound", "Smite"], advice.Next.Steps.Select(s => s.Name));
        Assert.Equal(Enumerable.Sum([0, 1, 3], i => DarkMatterAdvisor.TreePrice(i, 4)), advice.Next.Cost);
        Assert.StartsWith("Buy Flurry now for 900, on the way to Smite", advice.Headline);
        // What is owned already costs nothing any more.
        Assert.Equal(["Rebound", "Smite"], Advise(Mine(0, AllBought, Branch, passives: "Flurry"), Wants("Smite")).Next!.Steps.Select(s => s.Name));
    }

    [Fact]
    public void Leaves_out_maps_that_were_never_visited()
    {
        var advice = Advise(Mine(50000, AllBought, Branch, maps: "Synthcity"), Wants("Smite"));
        Assert.Null(advice.Next);
        Assert.StartsWith("Nothing left", advice.Headline);
    }

    [Fact]
    public void Never_spends_dark_matter_where_materials_pay()
    {
        var advice = Advise(Mine(50000, AllBought, Branch, materials: 100000), Wants("Smite"));
        Assert.Null(advice.Next);
        Assert.Contains("Smite", advice.Free);
    }

    [Fact]
    public void Materials_pay_only_once()
    {
        const string two = "Tesseract\ti|Smite\nSynthcity\ti|Gluttony";
        // Both maps ask for their own materials, so enough of each pays for both.
        Assert.Equal(2, Advise(Mine(0, AllBought, two, maps: "Tesseract|Synthcity", materials: 100000), Wants("Smite", "Gluttony")).Free.Count);
        var need = DarkMatterAdvisor.Materials(new TreeBranch("Tesseract", ["i|Smite"]), 0).Max(m => m.Amount);
        const string same = "Tesseract\ti|Smite\nTesseract\ti|Gluttony";
        var advice = Advise(Mine(0, AllBought, same, materials: need), Wants("Smite", "Gluttony"));
        Assert.Single(advice.Free);
        Assert.NotNull(advice.Next);
    }

    [Fact]
    public void A_damaged_tree_does_not_stop_the_app() => Assert.NotNull(Advise(Mine(100, "", "Tesseract\t\ti\ti|Smite\t")));

    [Fact]
    public void Astronomy_counts_only_once_it_is_open()
    {
        Assert.NotEqual("Planetary Alignment", Advise(Mine(0)).Next!.Name);
        Assert.Equal("Planetary Alignment", Advise(Mine(0, bosses: "Pyramid Necropolis")).Next!.Name);
        Assert.NotEqual("Planetary Alignment", Advise(Mine(0, bosses: "Pyramid Necropolis", astronomy: 128)).Next!.Name);
    }

    [Fact]
    public void Ranks_the_modifiers_that_suit_a_chosen_build()
    {
        // The build wants attack speed and has no lifesteal, so Pulsar suits it. Without a build nobody can say.
        var build = Known.CharacterBuilds.First(b => b.Character == "Agent Bald") with { Stats = ["attackspeed", "damage"] };
        Dictionary<string, WrittenBuild> chosen = new() { [build.Character] = build };
        const int alignment = 128;
        var advice = Advise(Mine(0, AllBought, bosses: "Pyramid Necropolis", astronomy: alignment), chosen);
        Assert.Equal("Pulsar", advice.Next!.Name);
        Assert.Contains(build.Name, advice.Next.Why);
        Assert.Null(Advise(Mine(0, AllBought, bosses: "Pyramid Necropolis", astronomy: alignment)).Next);
        chosen[build.Character] = build with { Stats = ["lifesteal"] };
        Assert.NotEqual("Pulsar", Advise(Mine(0, AllBought, bosses: "Pyramid Necropolis", astronomy: alignment), chosen).Next?.Name);
    }

    [Fact]
    public void Never_buys_kill_altars_or_boss_skulls()
    {
        // Everything else is bought. More kill altars only take the place of totems.
        var advice = Advise(Mine(5000, AllBought.Replace("bld=20,20,20,20,20,20,20,20", "bld=20,20,20,0,20,0,20,20")));
        Assert.Null(advice.Next);
    }

    [Fact]
    public void Says_how_sure_the_pick_is()
    {
        DarkBuy Buy(string name, double strength) => new(name, "", "", 100, strength, "", [(name, 100)]);
        string Sure(double rival) => new DarkAdvice(0, Buy("A", 0.01), [], [], null) { Rival = Buy("B", rival) }.Sureness;
        Assert.StartsWith("This is a close call", Sure(0.009));
        Assert.Contains("more than 40% too high", Sure(0.006));
        Assert.StartsWith("This is a clear pick", Sure(0.004));
        // The number beside it is the one that was compared, and not the average of several steps.
        var steps = Buy("B", 0.02) with { Times = 3, Cost = 400 };
        Assert.Contains("After it comes B, with 9.0% for its first step", (new DarkAdvice(0, Buy("A", 0.01), [steps], [], null) { Rival = Buy("B", 0.009) }).Numbers);
        // The pick and the runner-up are never the same purchase.
        var advice = Advise(Mine(0));
        Assert.NotEqual(advice.Next!.Name, advice.Rival!.Name);
        Assert.True(advice.Rival.PerThousand <= advice.Next.PerThousand);
    }

    [Fact]
    public void Offers_a_free_change_of_the_boosted_item()
    {
        const string hole = "v=1;ist=3;inm=Rusty%20Spoon";
        Assert.Contains("from Rusty Spoon to Energy Drink", Advise(Mine(0, hole), Wants("Energy Drink")).FreeChange);
        Assert.Null(Advise(Mine(0), Wants("Energy Drink")).FreeChange);
    }

    [Fact]
    public void An_unknown_version_of_the_singularity_gives_no_advice_about_it()
    {
        Assert.Null(SingularityLevels.Parse("v=2;star=1"));
        Assert.Null(Advise(Mine(5000, "v=2;star=1")).Next);
    }

    [Fact]
    public void Agrees_with_the_unlock_tips()
    {
        var (mine, chosen) = (Mine(0, AllBought, Branch), Wants("Smite"));
        var tips = new UnlockAdvisor(Known).Rank(mine, chosen).Where(t => t.Kind == UnlockKind.Item).ToList();
        Assert.Equal(tips[0].Name, Advise(mine, chosen).Next!.Name);
    }
}
