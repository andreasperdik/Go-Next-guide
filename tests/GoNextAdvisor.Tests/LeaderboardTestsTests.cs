using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Evidence;

namespace GoNextAdvisor.Tests;

public class LeaderboardTestsTests
{
    private static readonly Knowledge Known = Knowledge.Load();

    private static LeaderboardRun Run(int i, string character, double own, params string[] items) =>
        new(character, 1000 + i, 20 + i % 7, null, new() { ["Whip"] = 5 }, items.ToDictionary(x => x, _ => 1), [new("item", items[0], own), new("weapon", "Whip", 1000)]);

    [Fact]
    public void Reads_the_shared_file()
    {
        var run = Assert.Single(LeaderboardTests.Read("""
            [{"character":"Zeus","kills":5,"minutes":60,"map":"Void","version":"1.0","strong":false,"weapons":{"Whip":3},"items":{"Rage":2},"astronomy":["Hubble"],
              "damage":[{"kind":"weapon","name":"Whip","damage":1e20},{"kind":"item","name":"Smite","damage":3e20}]}]
            """));
        Assert.Equal(("Zeus", 5L, 2), (run.Character, run.Kills, run.Items["Rage"]));
        Assert.Equal(4e20, run.TotalDamage);
        Assert.Equal(1e20, run.DamageOf("weapon", "Whip"));
    }

    [Fact]
    public void Finds_a_partner_that_helps()
    {
        var runs = Enumerable.Range(0, 40).Select(i => i % 2 == 0 ? Run(i, "Zeus", 50 + i % 5, "Hot Take", "Ignition") : Run(i, "Zeus", 5 + i % 5, "Hot Take", "Rusty Spoon")).ToList();
        var pairs = new LeaderboardTests(Known, runs).Pairs();
        var finding = Assert.Single(LeaderboardTests.Findings(pairs));
        Assert.Equal(("Ignition", "Hot Take", Outcome.Supported, Strength.Weak), (finding.A, finding.B, finding.Outcome, finding.Strength));
    }

    [Fact]
    public void A_partner_that_only_comes_with_the_character_proves_nothing()
    {
        // All of Zeus's runs have the partner and a big share, none of Verdicta's do. The character can be the reason.
        var runs = Enumerable.Range(0, 40).Select(i => i % 2 == 0 ? Run(i, "Zeus", 50 + i % 5, "Hot Take", "Ignition") : Run(i, "Verdicta", 5 + i % 5, "Hot Take")).ToList();
        Assert.Empty(new LeaderboardTests(Known, runs).Pairs());
    }

    [Fact]
    public void Run_length_is_not_mistaken_for_a_partner()
    {
        var random = new Random(3);
        var length = Enumerable.Range(0, 200).Select(_ => random.NextDouble() * 5).ToArray();
        var y = length.Select(l => 2 * l + random.NextDouble()).ToArray();
        var x = length.Select(l => l + random.NextDouble() * 4 > 4.5 ? 1.0 : 0).ToArray();
        var zeus = Enumerable.Repeat("Zeus", 200).ToList();
        Assert.True(LeaderboardTests.Compare(y, x, length.Select(_ => new[] { 0.0 }).ToList(), zeus)!.Value.P < 0.01);
        Assert.True(LeaderboardTests.Compare(y, x, length.Select(l => new[] { l }).ToList(), zeus)!.Value.P > 0.05);
    }

    [Fact]
    public void Chance_alone_is_called_clear_about_as_often_as_promised()
    {
        var random = new Random(5);
        var groups = Enumerable.Range(0, 60).Select(i => i % 6 == 0 ? "Zeus" : "Verdicta").ToList();
        var low = Enumerable.Range(0, 300).Count(_ =>
        {
            double[] Noise() => groups.Select(_ => random.NextDouble() + random.NextDouble()).ToArray();
            var controls = groups.Select(_ => new[] { random.NextDouble(), random.NextDouble() }).ToList();
            return LeaderboardTests.Compare(Noise(), groups.Select(_ => random.Next(2) * 1.0).ToArray(), controls, groups)!.Value.P < 0.05;
        });
        Assert.InRange(low, 5, 27); // 15 expected
    }

    [Fact]
    public void Almost_no_damage_without_the_need_speaks_for_the_need()
    {
        var runs = Enumerable.Range(0, 4).Select(i => i < 2 ? Run(i, "Zeus", 50, "Ice Cube Tray", "Goblin Glue") : Run(i, "Zeus", 0.001, "Ice Cube Tray")).ToList();
        Assert.Equal(Outcome.Supported, Assert.Single(new LeaderboardTests(Known, runs).Needs()).Outcome);
        var fine = Enumerable.Range(0, 4).Select(i => i < 2 ? Run(i, "Zeus", 50, "Ice Cube Tray", "Goblin Glue") : Run(i, "Zeus", 40, "Ice Cube Tray")).ToList();
        Assert.Equal(Outcome.Against, Assert.Single(new LeaderboardTests(Known, fine).Needs()).Outcome);
    }

    [Fact]
    public void A_run_counts_for_the_build_it_is_closest_to()
    {
        // Half of the runs hold all of one build. The other build shares nothing with them, and must not add to it.
        BuildPlan[] plans = [new("One", "Zeus", [], ["Hot Take", "Ignition", "Smite"], "Own idea"), new("Two", "Zeus", [], ["Rage", "Bait"], "Own idea")];
        var runs = Enumerable.Range(0, 60).Select(i => (i % 2 == 0 ? Run(i, "Zeus", 5, "Hot Take", "Ignition", "Smite") : Run(i, "Zeus", 5, "Rage", "Rusty Spoon", "Curse")) with { Kills = (i % 2 == 0 ? 4000 : 1000) + i, Minutes = 20 + i % 7 }).ToList();
        var each = new LeaderboardTests(Known, runs).EachBuild(plans);
        Assert.Equal([(60, 30, 3), (60, 0, 1)], each.Select(e => (e.Runs, e.MostOfIt, e.Best)));
    }

    [Fact]
    public void The_range_holds_the_real_effect()
    {
        var random = new Random(9);
        var x = Enumerable.Range(0, 300).Select(_ => (double)random.Next(6)).ToArray();
        var y = x.Select(v => 0.1 * v + random.NextDouble()).ToArray();
        var (slope, p, error) = LeaderboardTests.Compare(y, x, x.Select(_ => new[] { random.NextDouble() }).ToList(), x.Select(_ => "Zeus").ToList())!.Value;
        Assert.InRange(0.1, slope - 3 * error, slope + 3 * error);
        Assert.True(p < 0.001 && error < 0.03);
    }
}
