using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

public class BuildReviewTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private static readonly SynergyEngine Engine = new(Known);
    private readonly BuildPlanner _planner = new(Known, Engine);
    private readonly Advisor _advisor = new(Known, Engine);

    private BuildReview Review(Snapshot run, string? first = null) => new BuildReviewer(Known, Engine, _planner, _advisor).Review(run, first);
    private static HeldWeapon Weapon(int slot, string type, double damage = 0) => new(slot, type, Known.Weapons[type].Name, 5, 50, 10, 0.1, 0, 1, 0) { Damage = damage };

    [Fact]
    public void Every_stat_has_an_ordinary_bonus_that_the_advisor_can_value()
    {
        Assert.Equal(Stats.All.Select(s => s.Key).Order(), BuildReviewer.OrdinaryBonus.Keys.Order());
        // The worth starts with the stat's own number, so nothing was left out as unreadable.
        Assert.All(Review(AdviceTests.Run([])).Raise, t => Assert.StartsWith("+", t.Worth));
    }

    [Fact]
    public void Crit_damage_waits_until_there_is_crit_chance()
    {
        _advisor.Goal = Goal.Damage;
        int Place(BuildReview review, string stat) => review.Raise.Select(r => r.Stat.Key).ToList().IndexOf(stat);
        var low = Review(AdviceTests.Run([], new() { ["damage"] = 5, ["attackspeed"] = 5, ["projectiles"] = 9, ["critchance"] = 0 }, Weapon(1, "Katana")));
        Assert.Equal(-1, Place(low, "critdamage"));
        var high = Review(AdviceTests.Run([], new() { ["damage"] = 5, ["attackspeed"] = 5, ["projectiles"] = 9, ["critchance"] = 1 }, Weapon(1, "Katana")));
        Assert.InRange(Place(high, "critdamage"), 0, 4);
    }

    [Fact]
    public void A_capped_stat_is_not_recommended()
    {
        _advisor.Goal = Goal.Survive;
        var review = Review(AdviceTests.Run([], new() { ["movespeed"] = 4 }));
        Assert.DoesNotContain(review.Raise, r => r.Stat.Key == "movespeed");
        Assert.DoesNotContain("Move speed", review.LeaveStats);
    }

    [Fact]
    public void The_first_stat_stays_first_while_it_is_nearly_as_good()
    {
        // More damage and more attack speed are worth about the same here.
        _advisor.Goal = Goal.Damage;
        var run = AdviceTests.Run([], new() { ["damage"] = 1.3, ["projectiles"] = 9 });
        var order = Review(run).Raise.Select(r => r.Stat.Key).ToList();
        Assert.Equal(order[1], Review(run, order[1]).Raise[0].Stat.Key);
        Assert.Equal(order[0], Review(run, "pickup").Raise[0].Stat.Key);
    }

    [Fact]
    public void A_useless_item_comes_with_what_switches_it_on()
    {
        var idle = Assert.Single(Review(AdviceTests.Run(["Brittle"])).Idle, i => i.Thing.Name == "Brittle");
        Assert.NotNull(idle.Fix);
        Assert.Empty(Engine.MissingNeeds(idle.Thing, [idle.Thing, idle.Fix]));
        Assert.DoesNotContain(Review(AdviceTests.Run(["Brittle", "Goblin Glue"])).Idle, i => i.Thing.Name == "Brittle");
    }

    [Fact]
    public void One_weapon_asks_for_another_and_more_ask_for_levels()
    {
        Assert.True(Review(AdviceTests.Run([], null, Weapon(1, "Katana"))).Weapon!.IsNew);
        var two = Review(AdviceTests.Run([], null, Weapon(1, "Katana", 100), Weapon(2, "Shotgun", 300))).Weapon!;
        Assert.Equal(("Shotgun", false), (two.Name, two.IsNew));
        Assert.Contains("75%", two.Why);
        Assert.Null(Review(AdviceTests.Run([], null, Weapon(1, "Katana"), Weapon(2, "Shotgun"))).Weapon);
    }

    [Fact]
    public void Full_weapon_slots_ask_for_no_other_weapon()
    {
        _advisor.Target = Known.CharacterBuilds.First(b => b.Character == "Verdicta") with { Weapons = ["Katana", "Shotgun", "Whip", "Drill"] };
        var three = AdviceTests.Run([], null, Weapon(1, "Katana"), Weapon(2, "Shotgun"), Weapon(3, "Whip"));
        Assert.Equal(("Drill", true, false), (Review(three).Weapon!.Name, Review(three).Weapon!.IsNew, Review(three).SlotsFull));
        _advisor.WeaponSlots = 3;
        Assert.Equal(("Katana", false, true), (Review(three).Weapon!.Name, Review(three).Weapon!.IsNew, Review(three).SlotsFull));
        // The ranked mode with a random hero has all four, whatever the player set.
        Assert.False(Review(three with { WeaponSlots = 4 }).SlotsFull);
    }

    [Fact]
    public void Thorns_also_block_a_part_of_each_hit()
    {
        Assert.Equal([0, 0.01, 0.2, 0.2], new[] { 0, 100, 2000, 9000 }.Select(t => DamageModel.ThornsBlock(t)));
        double Defence(double thorns) => new DamageModel(AdviceTests.Run([], new() { ["thorns"] = thorns })).Of("thorns", 100).Defence;
        Assert.InRange(Defence(0), 0.01, 0.0102);
        Assert.Equal(0, Defence(2000), 9);
    }

    [Fact]
    public void Only_unlocked_things_are_recommended()
    {
        _planner.Collection = new Collection(Known, SaveData.Parse("""{"version":1,"entries":[{"k":"unlocks.weapons","v":"Black Hole|Aura"},{"k":"unlocks.items","v":"Lucky Penny|Brittle"}]}""")!);
        var review = Review(AdviceTests.Run(["Brittle"], null, Weapon(1, "Katana")));
        var verdicta = Known.Characters["Verdicta"];
        Assert.All(review.Items, i => Assert.True(_planner.Collection.CanAppear(Known.Items[i.Name], verdicta)));
        Assert.True(review.Idle.All(i => i.Fix is null || _planner.Collection.CanAppear(i.Fix, verdicta)));
        Assert.True(_planner.Collection.CanAppear(Known.Weapons.Values.First(w => w.Name == review.Weapon!.Name), verdicta));
    }

    [Fact]
    public void Gaps_close_when_the_build_covers_them()
    {
        var bare = Review(AdviceTests.Run([]));
        Assert.Contains(bare.Gaps, g => g.Title == "No healing" && g.Fix is not null);
        Assert.DoesNotContain(Review(AdviceTests.Run(["Vampire Floss"])).Gaps, g => g.Title == "No healing");
    }

    [Fact]
    public void A_plan_can_be_reviewed_without_a_run()
    {
        var plan = Known.StartOf(Known.Characters["Verdicta"]).Append(Known.Items["Brittle"]).ToList();
        var review = Review(BuildReviewer.AsRun(plan));
        Assert.Contains(review.Idle, i => i.Thing.Name == "Brittle");
        Assert.Equal(BuildReviewer.StatTips, review.Raise.Count);
    }
}
