using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

/// <summary>Crit chance above 100%, and banish and skip on the level-up screen.</summary>
public class ChargeTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private readonly Advisor _advisor = new(Known, new SynergyEngine(Known));

    private static HeldWeapon Weapon(int slot, string type, double crit = 0.05, double damage = 100) =>
        new(slot, type, Known.HeldWeapon(type, type)?.Name ?? type, 3, 50, 10, crit, 0, 1, 0) { Damage = damage };

    private static Snapshot Run(double crit, params HeldWeapon[] weapons) => AdviceTests.Run([], new() { ["critchance"] = crit }, weapons);

    private static OfferedCard Card(int position, string name, string text, CardKind kind, Dictionary<string, double>? amounts = null) =>
        new(name, text, 0, kind, amounts ?? []) { Position = position };

    private static OfferedCard Crit(int position) => Card(position, "Focus", "+10% Crit Chance", CardKind.Stat, new() { ["critchance"] = 10 });

    [Fact]
    public void Crit_chance_above_100_percent_counts_as_the_same_crit_damage()
    {
        var full = new DamageModel(Run(1.2, Weapon(1, "Shuriken")));
        Assert.Equal(0, full.CritRoom());
        Assert.Equal(full.Of("critdamage", 0.1).Attack, full.Of("critchance", 0.1).Attack, 9);
        var half = new DamageModel(Run(0.9, Weapon(1, "Shuriken")));
        Assert.Equal(0.5, half.CritRoom(), 6);
        Assert.InRange(half.Of("critchance", 0.1).Attack, half.Of("critdamage", 0.1).Attack, half.Of("critchance", 0.05).Attack * 2);
    }

    [Fact]
    public void Full_crit_chance_is_not_recommended_as_crit_chance()
    {
        _advisor.Target = Known.CharacterBuilds.First(b => b.Stats.Contains("critchance") && !b.Stats.Contains("critdamage") && !b.Stats.Contains("damage"));
        var offer = new Offer([Crit(1), Card(2, "Power", "+10% Damage", CardKind.Stat, new() { ["damage"] = 10 })], 0, 0);
        var full = _advisor.Advise(offer, Run(1.1, Weapon(1, "Shuriken")));
        Assert.Equal("Take 2: Power", full.Headline);
        Assert.Equal(BuildRole.Outside, full.Picks.Single(p => p.Name == "Focus").InBuild);
        Assert.Contains(full.Picks.Single(p => p.Name == "Focus").Reasons, r => r.Contains("crit nearly every time"));
        Assert.Equal("Take 1: Focus", _advisor.Advise(offer, Run(0.2, Weapon(1, "Shuriken"))).Headline);
    }

    [Fact]
    public void The_build_page_stops_asking_for_crit_chance_at_100_percent()
    {
        var engine = new SynergyEngine(Known);
        var reviewer = new BuildReviewer(Known, engine, new BuildPlanner(Known, engine), _advisor);
        Assert.DoesNotContain(reviewer.Review(Run(1, Weapon(1, "Shuriken"))).Raise, t => t.Stat.Key == "critchance");
    }

    [Fact]
    public void A_weapon_outside_the_build_is_banished_before_the_pick()
    {
        var build = Known.CharacterBuilds.First(b => b.Weapons.Count == 4 && !b.Weapons.Contains("Shotgun") && !b.Weapons.Contains("Shuriken"));
        _advisor.Target = build;
        var offer = new Offer([Card(1, "Shotgun", "New", CardKind.Weapon), Card(2, "Power", "+10% Damage", CardKind.Stat, new() { ["damage"] = 10 })], 0, 3) { Banishes = 5 };
        var advice = _advisor.Advise(offer, Run(0, Weapon(1, "Shuriken")));
        Assert.Equal("Banish 1: Shotgun, then take 2: Power", advice.Headline);
        Assert.Equal("Shotgun", advice.Banish?.Name);
        Assert.Contains("5 banishes left", advice.Confidence);
        Assert.Null(_advisor.Advise(offer with { Banishes = 0 }, Run(0, Weapon(1, "Shuriken"))).Banish);
    }

    [Fact]
    public void Armor_and_parts_of_the_build_are_never_banished()
    {
        var build = Known.CharacterBuilds.First(b => !b.Weapons.Contains("Shotgun"));
        _advisor.Target = build;
        var part = Known.Weapons.Values.First(w => w.Name == build.Weapons[0]);
        var offer = new Offer([Card(1, part.Name, "New", CardKind.Weapon), Card(2, "Waist Rope", "+5% Knockback", CardKind.Armor, new() { ["knockback"] = 5 })], 0, 3) { Banishes = 5 };
        Assert.Null(_advisor.Advise(offer, Run(0, Weapon(1, "Shuriken"))).Banish);
    }

    [Fact]
    public void Cards_that_give_nothing_are_skipped()
    {
        var offer = new Offer([Card(1, "Trial", "+6% Difficulty", CardKind.Armor), Card(2, "Test", "+8% Difficulty", CardKind.Armor)], 0, 2);
        var advice = _advisor.Advise(offer, Run(0, Weapon(1, "Shuriken")));
        Assert.Equal("Skip", advice.Headline);
        Assert.False(advice.TakeOne);
        Assert.Contains("2 skips left", advice.Confidence);
        Assert.Equal("Take the face-down card", _advisor.Advise(offer with { HasMysteryCard = true }, Run(0, Weapon(1, "Shuriken"))).Headline);
        // With a reroll left, that comes first, and without a skip one card has to be taken.
        Assert.Equal("Reroll", _advisor.Advise(offer with { Rerolls = 1 }, Run(0, Weapon(1, "Shuriken"))).Headline);
        Assert.StartsWith("Take", _advisor.Advise(offer with { Skips = 0 }, Run(0, Weapon(1, "Shuriken"))).Headline);
    }
}
