using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

/// <summary>Faults that came up when simulated runs followed the app's own advice, for every written build.</summary>
public class ReviewTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private static readonly SynergyEngine Engine = new(Known);
    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    private static WrittenBuild Build(string name) => Known.CharacterBuilds.First(b => b.Name == name);
    private static Thing Weapon(string name) => Known.Weapons.Values.First(w => w.Name == name);
    private static HeldWeapon Held(string name, double crit = 0, double damage = 0) => new(1, Weapon(name).VariantOf ?? Weapon(name).Key, name, 5, 50, 10, crit, 0, 1, 0) { Damage = damage };
    private static OfferedCard Card(int position, string name, string text = "", CardKind kind = CardKind.Weapon) => new(name, text, 0, kind, new Dictionary<string, double>()) { Position = position };
    private static SaveData Save(IEnumerable<string> weapons, IEnumerable<string> items) =>
        new(weapons.ToHashSet(), items.ToHashSet(), None, None, None, None, None, 0, 4, new Dictionary<string, string>(), new Dictionary<string, string>());

    [Fact]
    public void A_weapon_that_takes_a_needed_slot_loses_to_a_weak_card_and_to_a_skip()
    {
        var build = Known.CharacterBuilds.First(b => b.Character == "Verdicta") with { Weapons = ["Judgment Arrow", "Whip"], Avoid = [] };
        var advisor = new Advisor(Known, Engine) { Target = build, WeaponSlots = 2 };
        var run = AdviceTests.Run([], null, Held("Judgment Arrow"));
        var weak = Card(2, "Belt", "+1% Pickup Range", CardKind.Armor);
        Assert.Equal("Belt", advisor.Advise(new Offer([Card(1, "Dragon Egg"), weak], 0, 0), run).Picks[0].Name);
        var advice = advisor.Advise(new Offer([Card(1, "Dragon Egg"), Card(2, "Mushroom")], 0, 2), run);
        Assert.False(advice.TakeOne);
        Assert.Equal("Skip", advice.Headline);
    }

    [Fact]
    public void Crit_chance_from_weapon_upgrades_wakes_up_an_item_that_needs_crit()
    {
        var item = Known.Items["Crit Inception"];
        var advisor = new Advisor(Known, Engine);
        IReadOnlyList<string> Needs(double crit) => Engine.MissingNeeds(item, advisor.BuildOf(AdviceTests.Run([], null, Held("Judgment Arrow", crit))));
        Assert.NotEmpty(Needs(0));
        Assert.Empty(Needs(0.3));
    }

    [Fact]
    public void The_build_page_never_works_against_the_chosen_build()
    {
        var advisor = new Advisor(Known, Engine);
        var reviewer = new BuildReviewer(Known, Engine, new BuildPlanner(Known, Engine), advisor);
        foreach (var build in Known.CharacterBuilds)
        {
            advisor.Target = build;
            // Held without the main weapon, with a stranger that did most of the damage and an item that does nothing yet.
            var stranger = Known.Weapons.Values.First(w => !build.Weapons.Any(n => w.SameSlotAs(Weapon(n))));
            var run = AdviceTests.Run(["Pigeon Trauma"], null, Held(stranger.Name, damage: 900), Held(build.Weapons[1], damage: 100)) with { Character = build.Character, WeaponSlots = 2 };
            var review = reviewer.Review(run);
            Assert.Equal(build.Weapons[1], review.Weapon!.Name);
            Assert.DoesNotContain(review.LeaveStats, n => build.Stats.Any(s => Stats.ByKey[s].Name == n));
            Assert.All(review.Idle.Select(i => i.Fix).Concat(review.Gaps.Select(g => g.Fix)).OfType<Thing>(), f => Assert.DoesNotContain(f.Name, build.Avoid));
        }
    }

    [Fact]
    public void A_swap_never_brings_in_what_the_build_avoids_or_leaves_a_part_asleep()
    {
        var planner = new BuildPlanner(Known, Engine);
        var random = new Random(3);
        foreach (var share in new[] { 0, 0.3, 0.6 })
        {
            planner.Collection = new Collection(Known, Save(Known.Weapons.Values.Where(_ => random.NextDouble() < share).Select(w => w.Name), Known.Items.Keys.Where(_ => random.NextDouble() < share)));
            foreach (var build in Known.CharacterBuilds)
            {
                List<Thing> Parts(WrittenBuild b) => [.. b.Weapons.Select(Weapon), .. b.Items.Select(n => Known.Items[n]), .. Known.StartOf(Known.Characters[b.Character]).Where(t => t.Kind == ThingKind.Character)];
                var mine = Parts(planner.ForPlayer(build));
                Assert.DoesNotContain(mine, p => build.Avoid.Contains(p.Name));
                var worked = Parts(build).Where(p => Engine.MissingNeeds(p, Parts(build)).Count == 0);
                Assert.All(mine.Intersect(worked).Where(p => p.Kind == ThingKind.Item), p => Assert.Empty(Engine.MissingNeeds(p, mine)));
            }
        }
    }

    [Fact]
    public void The_setup_knows_that_cards_bring_crit_and_armor_to_every_run()
    {
        var build = Build("Iron Gym");
        var mine = new Collection(Known, Save(Known.Weapons.Values.Select(w => w.Name), Known.Items.Keys));
        var setup = new RunSetupAdvisor(Known, Engine).Of(build, mine, Goal.Balanced);
        Assert.DoesNotContain(setup.Items, s => s.Why.Contains("needs crit chance") || s.Why.Contains("needs armor"));
    }

    [Fact]
    public void Doubled_damage_is_worth_the_same_however_strong_the_run_is()
    {
        var item = Known.Items["Terms and Conditions"];
        double Worth(double damage, Thing thing) => new DamageModel(AdviceTests.Run([], new() { ["damage"] = damage })).Of(thing, "damage", 1).Attack;
        Assert.Equal(Math.Log(2), Worth(1, item), 6);
        Assert.Equal(Math.Log(2), Worth(20, item), 6);
        Assert.True(Worth(20, Known.Items["Rusty Spoon"]) < 0.05);
    }

    [Theory]
    [InlineData("Skeleton Key")]
    [InlineData("Pigeon Trauma")]
    [InlineData("Speeding Ticket")]
    public void What_every_run_has_is_no_missing_need(string item) => Assert.Empty(Engine.MissingNeeds(Known.Items[item], []));

    [Fact]
    public void Smite_is_judged_by_what_it_does_in_real_runs()
    {
        var run = AdviceTests.Run([]);
        Assert.InRange(Growth.Of("Smite", run, new DamageModel(run))!.Average.Attack, 0.005, 0.03);
    }

    [Fact]
    public void An_avoided_item_loses_to_an_ordinary_one_however_strong_it_is()
    {
        var run = AdviceTests.Run([], new() { ["damage"] = 20 }, Held("Judgment Arrow", 0.3));
        foreach (var build in Known.CharacterBuilds)
        {
            var advisor = new Advisor(Known, Engine) { Target = build };
            foreach (var name in build.Avoid.Where(Known.Items.ContainsKey))
            {
                var advice = advisor.Advise(new Offer([Card(1, name, "", CardKind.Item), Card(2, "Rusty Spoon", "", CardKind.Item)], 0, 0) { Kind = ChoiceKind.Vault }, run with { Character = build.Character });
                Assert.Equal("Rusty Spoon", advice.Picks[0].Name);
            }
        }
    }
}
