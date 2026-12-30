using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

public sealed class CopiedRunTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private static readonly SynergyEngine Engine = new(Known);
    private static readonly BuildPlanner Planner = new(Known, Engine);

    private static TopRun Run()
    {
        var items = new Dictionary<string, int> { ["Lucky Penny"] = 100, ["Energy Drink"] = 40, ["Holy Nova"] = 3 };
        return new TopRun(1234, 80, new Dictionary<string, int> { ["Whip"] = 150, ["Shotgun"] = 90 }, items, ["Supernova"],
        [
            new RunMap(20, new Dictionary<string, int> { ["Whip"] = 50 }, new Dictionary<string, int> { ["Energy Drink"] = 8 }),
            new RunMap(40, new Dictionary<string, int> { ["Whip"] = 90, ["Shotgun"] = 40 }, new Dictionary<string, int> { ["Energy Drink"] = 20, ["Lucky Penny"] = 10 }),
        ]);
    }

    private static WrittenBuild Copy() => Planner.FromRun(Known.Characters["Gumi"], Run());

    [Fact]
    public void A_run_becomes_a_build_with_its_maps()
    {
        var build = Copy();
        Assert.Equal(["Whip", "Shotgun"], build.Weapons);
        Assert.Equal(["Energy Drink", "Lucky Penny", "Holy Nova"], build.Items.Concat(build.Rare).Concat(build.Also!));
        Assert.Equal(2, build.Maps!.Count);
        Assert.Equal(["Supernova"], build.Astronomy!);
    }

    [Fact]
    public void Picks_take_what_the_run_had_by_this_map_first()
    {
        var advisor = new Advisor(Known, Engine) { Target = Planner.ForPlayer(Copy()) };
        var offer = new Offer([.. new[] { "Lucky Penny", "Energy Drink" }.Select((n, i) => new OfferedCard(n, Known.Items[n].Description, Known.Items[n].Tier, CardKind.Item,
            new Dictionary<string, double>()) { Position = i + 1 })], 0, 0) { Kind = ChoiceKind.Vault };
        var start = BuildReviewer.AsRun([Known.Weapons.Values.First(w => w.Name == "Whip")]);
        // On map 1 the run had Energy Drinks and no Lucky Penny yet.
        var first = advisor.Advise(offer, start with { MapNumber = 1 }).Picks[0];
        Assert.Equal("Energy Drink", first.Name);
        Assert.Contains(first.Reasons, r => r.Contains("By the end of map 1 the run had 8 of it."));
    }

    [Fact]
    public void Its_setup_uses_the_runs_modifiers()
    {
        var (on, why) = RunSetupAdvisor.Suits(Known, Known.Unlocks.Astronomy.ToList().FindIndex(a => a.Name == "Supernova"), Copy());
        Assert.True(on);
        Assert.Equal("The run had it on.", why);
    }
}
