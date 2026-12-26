using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Evidence;

namespace GoNextAdvisor.Tests;

public class EvidenceTests
{
    private static readonly Knowledge Known = Knowledge.Load();

    // hits: one number for each minute. events: seconds, item and source letter.
    private static RunLog Log(string items = "", string damage = "0Claw:100", string stats = "", int[]? hits = null, (int At, string Item)[]? events = null, string weapons = "Claw:1")
    {
        hits ??= [1, 1, 1, 1, 1];
        events ??= [];
        var names = events.Select(e => e.Item).Distinct().ToList();
        var last = 0;
        var log = string.Join("/", events.Select(e => { var text = $"{e.At - last}.{names.IndexOf(e.Item)}c"; last = e.At; return text; }));
        var held = string.Concat(items.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(i => $",it.{i.Replace(':', '=')}"));
        return RunLog.Parse("test", $"""
            # Go Next run log (RunStatsLog v1) - one finished run.
            character: Zeus
            kills: {hits.Length * 100}
            timeSec: {hits.Length * 60}
            weapons: {weapons}
            items: {items}
            damage: {damage}
            stats: v=1{held}{(stats == "" ? "" : "," + stats)},ilog.names={string.Join("/", names)},ilog={log}
            timeline: 1|60|0|t,k,h,b|{string.Join(";", hits.Select(h => $"60,100,,{h}"))}

            == RUN ==
              ignored: yes
            """);
    }

    private static Finding Find(string start, params RunLog[] logs) => SynergyTests.Run(Known, logs).First(f => f.Test.StartsWith(start, StringComparison.Ordinal));

    [Fact]
    public void Reads_a_log()
    {
        var log = RunLog.Parse("x", """
            character: Verdicta
            kills: 60
            timeSec: 90.5
            weapons: JudgmentArrow:5,Claw:2
            items: Day-One DLC  The Dash:2
            damage: 0JudgmentArrow:12.5,2CharacterPassive:7,1Hot Skull:3
            stats: v=1,it.Day-One DLC: The Dash=2,ilog.names=Day-One DLC: The Dash/Rage,ilog=10.0s/5.1c/7.0b/3.1r
            timeline: 1|60|0|t,w,k,h,b|60,61,40,90,3;30,30,20
            """);
        Assert.Equal(5, log.Weapons["JudgmentArrow"]);
        Assert.Equal(2, Assert.Single(log.Items, i => i.Key == "Day-One DLC: The Dash").Value);
        Assert.Equal(12.5, log.WeaponDamage["JudgmentArrow"]);
        Assert.Equal(3, Assert.Single(log.ItemDamage).Value);
        Assert.Equal([10, 15, 22, 25], log.ItemEvents.Select(e => e.Seconds));
        Assert.Equal(15, log.PickedUpAt("Rage"));
        Assert.Equal(new RunMinute(60, 90, 20, 0, 0), log.Minutes[1]);
    }

    [Fact]
    public void Refuses_other_files() => Assert.Throws<FormatException>(() => RunLog.Parse("x", "hello: world"));

    [Fact]
    public void An_item_that_worked_without_its_need_is_evidence_against_the_need()
    {
        Assert.Equal(Outcome.Against, Find("Ice Cube Tray does nothing", Log("Ice Cube Tray:1", "0Claw:100,1Ice Cube Tray:50")).Outcome);

        var pair = Find("Goblin Glue gives", Log("Ice Cube Tray:1,Goblin Glue:1", "0Claw:100,1Ice Cube Tray:50"));
        Assert.Equal((Outcome.Supported, "Goblin Glue", "Ice Cube Tray"), (pair.Outcome, pair.A, pair.B));
    }

    [Fact]
    public void Two_possible_sources_prove_neither() => Assert.DoesNotContain(
        SynergyTests.Run(Known, [Log("Ice Cube Tray:1,Goblin Glue:1,Refrigerator:1", "0Claw:100,1Ice Cube Tray:50")]), f => f.Test.Contains("that Ice Cube Tray needs"));

    [Theory]
    [InlineData(80, Outcome.Supported)]
    [InlineData(2, Outcome.Against)]
    public void A_jump_in_hits_must_come_with_the_yoyo(int after, Outcome expected)
    {
        var yoyo = Log("Cursed Yo-Yo:1", hits: [2, 2, 2, 2, after, after, after, after], events: [(200, "Cursed Yo-Yo")]);
        var calm = Enumerable.Range(0, 25).Select(_ => Log("Rage:1", hits: [2, 2, 2, 2, 2, 2, 2, 2], events: [(200, "Rage")]));
        Assert.Equal(expected, Find("Cursed Yo-Yo's rebounds", [yoyo, .. calm]).Outcome);
    }

    [Fact]
    public void A_jump_that_every_pickup_shows_proves_nothing()
    {
        int[] hits = [2, 2, 2, 2, 80, 80, 80, 80];
        var others = Enumerable.Range(0, 25).Select(_ => Log("Rage:1", hits: hits, events: [(200, "Rage")]));
        Assert.Equal(Outcome.Untested, Find("Cursed Yo-Yo's rebounds", [Log("Cursed Yo-Yo:1", hits: hits, events: [(200, "Cursed Yo-Yo")]), .. others]).Outcome);
    }

    [Fact]
    public void A_wrong_formula_is_noticed()
    {
        Assert.Equal(Outcome.Supported, Find("Gluttony", Log("Gluttony:2,Rage:1", stats: "s.gluttonyItemDamageBonus=0.24")).Outcome);
        Assert.Equal(Outcome.Against, Find("Gluttony", Log("Gluttony:2,Rage:1", stats: "s.gluttonyItemDamageBonus=0.12")).Outcome);
    }

    [Theory]
    [InlineData(4.0, true)]
    [InlineData(1.0, false)]
    public void Comparing_runs_finds_a_planted_effect_and_not_a_missing_one(double effect, bool found)
    {
        // Ten runs with Fireball and ten without. Everything else is noise of about a third.
        var random = new Random(3);
        var logs = Enumerable.Range(0, 20).Select(i =>
        {
            var own = 50 * Math.Exp(0.3 * (2 * random.NextDouble() - 1)) * (i % 2 == 0 ? effect : 1);
            return Log("Smite:1" + (i % 2 == 0 ? ",Energy Drink:1" : ""), FormattableString.Invariant($"0Claw:100,1Smite:{own}"));
        }).ToArray();
        var finding = Find("Smite deals a bigger share with Energy Drink", logs);
        Assert.Equal(found ? (Outcome.Supported, Strength.Weak) : (Outcome.Untested, Strength.None), (finding.Outcome, finding.Strength));
    }

    [Fact]
    public void Too_few_runs_stay_untested() => Assert.Contains("At least 6",
        Find("Smite deals a bigger share with Energy Drink", Log("Smite:1,Energy Drink:1", "0Claw:100,1Smite:50")).Note);

    [Fact]
    public void Sandbox_runs_are_left_out() => Assert.All(
        SynergyTests.Run(Known, [Log("Ice Cube Tray:1", "0Claw:100,1Ice Cube Tray:50", "sandbox=1")]), f => Assert.Equal(Outcome.Untested, f.Outcome));

    [Fact]
    public void Character_pairs_are_compared_too()
    {
        var pairs = EvidenceFile.ParseCharacterPairs("""{"plans":[],"pairs":[{"a":"Zeus passive","b":"Smite","works":true}]}""");
        var finding = SynergyTests.Run(Known, [Log("Smite:1", "0Claw:100,1Smite:50")], pairs).Single(f => f.A == "Zeus passive");
        Assert.Equal((Outcome.Untested, 1), (finding.Outcome, finding.Runs));
    }

    [Fact]
    public void Code_evidence_is_kept_over_logs()
    {
        var code = new Evidence("Goblin Glue", "Ice Cube Tray", "code-refuted", "code", "x");
        var old = new Evidence("Rage", "Brittle", "log-supported", "logs", "from older runs");
        var found = SynergyTests.Run(Known, [Log("Ice Cube Tray:1,Goblin Glue:1", "0Claw:100,1Ice Cube Tray:50")]);
        Assert.Equal([code], EvidenceFile.Merge([code, old], found));
    }

    [Fact]
    public void The_evidence_file_names_things_that_exist()
    {
        using var stream = typeof(Knowledge).Assembly.GetManifestResourceStream("evidence.json")!;
        var evidence = EvidenceFile.Read(new StreamReader(stream).ReadToEnd());
        Assert.NotEmpty(evidence);
        var names = Known.All.Select(t => t.Name).ToHashSet();
        Assert.All(evidence, e =>
        {
            Assert.All([e.A, e.B], n => Assert.True(names.Contains(n) || n.EndsWith(" passive") || n.EndsWith(" active"), n));
            Assert.Contains(e.Status, new[] { "code-confirmed", "code-refuted", "log-supported", "log-against", "untested" });
            Assert.Contains(e.Source, e.Status.StartsWith("code") ? new[] { "code" } : ["logs", "leaderboard"]);
        });
        Assert.Equal(evidence.Count, evidence.DistinctBy(e => (e.A, e.B)).Count());
    }

    private static BuildReport Judge(BuildPlan plan, Evidence[]? evidence = null, params RunLog[] logs) => new BuildTest(Known, evidence ?? [], logs).Judge(plan);
    private static BuildPlan Build(params string[] items) => new("test", null, null, [.. items]);
    private static Evidence Tested(string a, string b) => new(a, b, "log-supported", "logs", "");

    [Fact]
    public void A_build_is_only_tested_when_every_part_is()
    {
        var plan = Build("Goblin Glue", "Brittle", "Ice Cube Tray");
        Assert.Equal(BuildVerdict.OnPaper, Judge(plan).Verdict);
        var partly = Judge(plan, [Tested("Goblin Glue", "Brittle")]);
        Assert.Equal((BuildVerdict.PartlyTested, 2, 3), (partly.Verdict, partly.TestedParts, partly.Parts));
        Assert.Contains("Ice Cube Tray", partly.CheckNext);
        Assert.Equal(BuildVerdict.Tested, Judge(plan, [Tested("Goblin Glue", "Brittle"), Tested("Goblin Glue", "Ice Cube Tray")]).Verdict);
    }

    [Fact]
    public void A_build_with_a_missing_need_or_a_refuted_link_has_a_problem()
    {
        Assert.Contains("slow", Assert.Single(Judge(Build("Brittle", "Rusty Spoon")).Problems));
        var refuted = Judge(Build("Goblin Glue", "Brittle"), [new("Goblin Glue", "Brittle", "code-refuted", "code", "")]);
        Assert.Equal(BuildVerdict.Problem, refuted.Verdict);
    }

    [Fact]
    public void Parts_that_do_nothing_for_the_build_are_named()
    {
        var report = Judge(Build("Goblin Glue", "Brittle", "Lucky Penny", "No such item"));
        Assert.Equal(["Lucky Penny"], report.LooseParts);
        Assert.Equal(["No such item"], report.Unknown);
        Assert.Contains("20:00", report.FadesBecause);
        Assert.Null(Judge(report.Plan with { Character = "Gumi" }).FadesBecause);
    }

    [Theory]
    [InlineData(300, "A hint")]
    [InlineData(100, "Too close to chance")]
    public void Runs_with_most_of_a_build_are_compared_with_the_others(int kills, string expected)
    {
        var random = new Random(5);
        RunLog Killed(string items, int perMinute) => RunLog.Parse("x", $"""
            character: Zeus
            kills: 1
            timeSec: 300
            weapons: Claw:1
            stats: v=1{items}
            timeline: 1|60|0|t,k,h,b|{string.Join(";", Enumerable.Range(0, 5).Select(_ => $"60,{perMinute + random.Next(20)},,"))}
            """);
        var logs = Enumerable.Range(0, 8).SelectMany(_ => new[] { Killed(",it.Goblin Glue=1,it.Brittle=1", kills), Killed(",it.Rage=1", 100) }).ToArray();
        Assert.Contains(expected, Judge(Build("Goblin Glue", "Brittle"), null, logs).Runs);
        Assert.Contains("0 runs had", Judge(Build("Goblin Glue", "Brittle") with { Character = "Verdicta" }, null, logs).Runs);
    }

    [Fact]
    public void Builds_can_have_a_character_and_weapons()
    {
        var plan = Assert.Single(BuildTest.ReadPlans("""[{"name":"Arrows","character":"Verdicta","weapons":["Judgment Arrow"],"items":["Extra Hand"],"idea":"x"}]"""));
        var report = Judge(plan, [new("Extra Hand", "Judgment Arrow", "code-confirmed", "code", "")]);
        Assert.Equal((BuildVerdict.Tested, 2), (report.Verdict, report.Parts));
    }

    [Fact]
    public void A_part_can_be_there_for_the_character()
    {
        var plan = Build("Goblin Glue", "Brittle", "Lucky Penny") with { Character = "Zeus" };
        BuildReport With(bool works) => new BuildTest(Known, [], [], [new("Zeus passive", "Lucky Penny", works), new("Os passive", "Brittle", false)]).Judge(plan);
        Assert.Empty(With(true).LooseParts);
        Assert.Empty(With(true).Problems);
        Assert.Contains("Lucky Penny", Assert.Single(With(false).Problems));
    }

    [Fact]
    public void Every_build_names_things_that_exist() =>
        Assert.All(EvidenceFile.LoadBuilds(), b => Assert.Empty(new BuildTest(Known, [], []).Judge(b).Unknown));

    [Fact]
    public void The_weapon_and_the_item_called_Snowball_are_not_mixed_up()
    {
        var log = Log("Snowball:1", stats: "x=1");
        Assert.Contains("had 1 of 2", Judge(new("test", null, ["Snowball"], ["Snowball"]), null, log).Runs);
    }

    [Fact]
    public void Only_the_letter_r_is_a_loss()
    {
        var log = RunLog.Parse("x", """
            character: Zeus
            kills: 1
            stats: v=1,it.Rage=1,ilog.names=Rage,ilog=10.0m/5.0s/7.0r
            """);
        Assert.Equal([false, false, true], log.ItemEvents.Select(e => e.IsLoss));
        Assert.Equal(10, log.PickedUpAt("Rage"));
    }

    [Theory]
    [InlineData("1.3", Outcome.Supported)]  // a monster close by
    [InlineData("1", Outcome.Supported)]    // none close by
    [InlineData("1.45", Outcome.Against)]
    public void Hand_Warmer_only_counts_with_a_monster_close(string seen, Outcome expected) =>
        Assert.Equal(expected, Find("Hand Warmer", Log(stats: $"s.fireRateMult=1,s.closeRangeFireRateBonus=0.3,s.bossMusicBonus=0,w0.PlayerAttackRateFactor={seen}")).Outcome);

    [Fact]
    public void Crit_chance_can_come_from_cards_but_shields_cannot()
    {
        Assert.Empty(Judge(Build("Crit Inception", "Rusty Spoon")).Problems);
        Assert.Contains("shields", Assert.Single(Judge(Build("Forbidden Candy", "Rusty Spoon")).Problems));
    }

    [Fact]
    public void A_variant_counts_as_its_original_in_the_logs() =>
        Assert.Contains("had 1 of 1", Judge(new("test", null, ["Sword of Damocles"], []), null, Log(weapons: "JudgmentArrow:1", damage: "0JudgmentArrow:100")).Runs);

    [Fact]
    public void Results_from_one_source_do_not_replace_those_from_another()
    {
        Evidence[] known = [new("A", "B", "code-confirmed", "code", ""), new("C", "D", "log-supported", "logs", ""), new("E", "F", "log-supported", "leaderboard", "old")];
        var merged = EvidenceFile.Merge(known, [new("t", "A", "B", Outcome.Against, Strength.Weak, 20, ""), new("t", "G", "H", Outcome.Supported, Strength.Weak, 20, "")], "leaderboard");
        Assert.Equal(["A", "C", "G"], merged.Select(e => e.A));
        Assert.Equal("Seen in top players' runs", merged[2].Label);
    }
}
