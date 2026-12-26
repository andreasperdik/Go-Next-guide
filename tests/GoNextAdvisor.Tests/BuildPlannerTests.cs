using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

public class BuildPlannerTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private static readonly SynergyEngine Engine = new(Known);
    private static readonly BuildPlanner Planner = new(Known, Engine);
    private static readonly Advisor Advisor = new(Known, Engine);

    private static HeldWeapon Weapon(int slot, string type) => new(slot, type, Known.Weapons[type].Name, 5, 50, 10, 0.1, 0, 1, 0);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Invented_builds_are_whole_and_hold_up(bool creative)
    {
        for (var seed = 0; seed < 4; seed++)
        {
            var plans = Planner.Invent([], 3, creative, new Random(seed));
            Assert.Equal(3, plans.Count);
            Assert.Equal(3, plans.Select(p => p.Character).Distinct().Count());
            foreach (var plan in plans)
            {
                List<Thing> parts = [Known.Abilities[plan.Character.PassiveKey], Known.Abilities[plan.Character.ActiveKey], .. plan.Weapons, .. plan.Items];
                Assert.InRange(plan.Weapons.Count, 3, SynergyEngine.WeaponSlots);
                Assert.Equal(plan.Character.StartWeaponType, plan.Weapons[0].Key);
                Assert.InRange(plan.Items.Count, 6, 10);
                Assert.Equal(parts.Count, parts.Distinct().Count());
                Assert.All(parts, p => Assert.Empty(Engine.MissingNeeds(p, parts)));
                // What a character starts with can clash with itself: Dr. Singularity's active may push monsters out of his Black Holes.
                var start = Known.StartOf(plan.Character);
                Assert.All(Engine.ConflictsWithin(parts), c => Assert.True(start.Contains(c.A) && start.Contains(c.B), c.Explanation));
                Assert.All(plan.Items, i => Assert.True(i.Tier <= 3));
                Assert.All(plan.Rare, i => Assert.True(i.Tier > 3));
                Assert.InRange(plan.Steps.Count, 3, 7);
                Assert.NotEmpty(plan.Stats);
                Assert.All(plan.Stats, s => Assert.Contains(s, Stats.ByKey.Keys));
                if (!creative) Assert.All(plan.Steps, s => Assert.True(s.Sure));
            }
        }
    }

    [Fact]
    public void A_live_run_keeps_its_character_and_weapons()
    {
        var run = AdviceTests.Run(["Goblin Glue", "Brittle"], null, Weapon(1, "JudgmentArrow"), Weapon(2, "Shotgun"));
        var build = Advisor.BuildOf(run);
        var plans = Planner.Invent(build, 3, true, new Random(1));
        Assert.NotEmpty(plans);
        Assert.All(plans, p =>
        {
            Assert.Equal("Verdicta", p.Character.Name);
            Assert.Equal(["JudgmentArrow", "Shotgun"], p.Weapons.Take(2).Select(w => w.Key));
            var progress = Planner.ProgressOf([.. p.Weapons, .. p.Items], build);
            Assert.True(progress.Have.Count >= 2);
            Assert.Equal(p.Weapons.Count + p.Items.Count, progress.Have.Count + progress.Need.Count);
        });
    }

    [Fact]
    public void A_verdict_changes_the_label()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var plan = Planner.Invent([], 1, true, new Random(3))[0];
        new UserData(folder).Judge(plan.Key, true);
        Assert.Equal(Certainty.Tested, Planner.Invent([], 1, true, new Random(3), new UserData(folder).VerdictOn)[0].Certainty);
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Every_character_gets_a_build()
    {
        foreach (var character in Known.Characters.Values)
            Assert.True(Planner.Invent(Known.StartOf(character), 1, true, new Random(0)).Count == 1, character.Name);
    }

    [Fact]
    public void Written_builds_only_name_things_that_exist()
    {
        Assert.All(Known.CharacterBuilds, b =>
        {
            Assert.Contains(b.Character, Known.Characters.Keys);
            Assert.All(b.Weapons, w => Assert.Contains(w, Known.Weapons.Values.Select(x => x.Name)));
            Assert.All(b.Items.Concat(b.Rare), i => Assert.Contains(i, Known.Items.Keys));
            Assert.All(b.Stats, s => Assert.Contains(s, Stats.ByKey.Keys));
        });
    }

    [Fact]
    public void Picks_follow_the_build_the_player_chose()
    {
        var target = Known.CharacterBuilds.First(b => b.Character == "Verdicta") with { Weapons = ["Judgment Arrow", "Arrow Rain"] };
        var advisor = new Advisor(Known, Engine) { Target = target };
        var run = AdviceTests.Run([], null, Weapon(1, "JudgmentArrow")) with { Character = null };
        var other = Known.Weapons.Values.First(w => !target.Weapons.Contains(w.Name)).Name;
        OfferedCard Card(string name) => new(name, "", 0, CardKind.Weapon, new Dictionary<string, double>());
        var picks = advisor.Advise(new Offer([Card(other), Card(target.Weapons[1])], 0, 0), run).Picks;
        Assert.Equal(target.Weapons[1], picks[0].Name);
        Assert.Contains(picks[0].Reasons, r => r.Contains(target.Name));
    }

    [Fact]
    public void A_variant_replaces_its_original()
    {
        Assert.Equal(23, Known.Weapons.Values.Count(w => w.VariantOf is not null));
        Assert.All(Known.Weapons.Values.Where(w => w.VariantOf is not null), w => Assert.True(Known.Weapons.ContainsKey(w.VariantOf!)));
        for (var seed = 0; seed < 6; seed++)
            foreach (var plan in Planner.Invent([], 3, true, new Random(seed)))
                Assert.Equal(plan.Weapons.Count, plan.Weapons.Select(w => w.VariantOf ?? w.Key).Distinct().Count());

        // The game keeps the original's type for a variant, so the name decides.
        var build = Advisor.BuildOf(AdviceTests.Run([], null, new HeldWeapon(1, "Chainsaw", "Circular Saw", 5, 50, 10, 0.1, 0, 1, 0)));
        Assert.Contains(Known.Weapons["CircularSaw"], build);
        Assert.Single(Planner.ProgressOf([Known.Weapons["CircularSaw"]], build).Have);
        // A variant doesn't count as its original.
        Assert.Empty(Planner.ProgressOf([Known.Weapons["Chainsaw"]], build).Have);
    }

    [Fact]
    public void What_top_runs_hold_is_no_reason_to_pick_a_weapon()
    {
        var run = AdviceTests.Run([], null, Weapon(1, "Drill")) with { Character = "Professor Mole" };
        OfferedCard Card(string name) => new(name, "", 0, CardKind.Weapon, new Dictionary<string, double>());
        var picks = Advisor.Advise(new Offer([Card("Web Shot"), Card("Whip")], 0, 0), run).Picks;
        Assert.DoesNotContain(picks.SelectMany(p => p.Reasons), r => r.Contains("runs held"));
        // The build that the player chose decides, also against a weapon that nearly every top run holds.
        var advisor = new Advisor(Known, Engine) { Target = Known.CharacterBuilds.First(b => b.Character == "Professor Mole") with { Weapons = ["Drill", "Web Shot"] } };
        var advice = advisor.Advise(new Offer([Card("Whip"), Card("Web Shot")], 0, 0), run);
        Assert.Equal("Web Shot", advice.Picks[0].Name);
        // With one slot left, a weapon from outside must not take it.
        advisor.WeaponSlots = 2;
        Assert.Contains(advisor.Advise(new Offer([Card("Whip")], 0, 0), run).Picks[0].Reasons, r => r.Contains("the slot you need for Web Shot"));
    }

    [Fact]
    public void Leaderboard_names_exist()
    {
        var top = Known.Top!;
        var weapons = Known.Weapons.Values.Select(w => w.Name).ToHashSet();
        foreach (var holdings in top.Characters.Values.Append(top.Overall).Where(h => h.Runs > 0))
        {
            Assert.All(holdings.Weapons, w => Assert.Contains(w.Name, weapons));
            Assert.All(holdings.MostCopied, i => Assert.Contains(i.Name, Known.Items.Keys));
        }
        Assert.All(top.Characters.Keys, c => Assert.Contains(c, Known.Characters.Keys));
    }
}
