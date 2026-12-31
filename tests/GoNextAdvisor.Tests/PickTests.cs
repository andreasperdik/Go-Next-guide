using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

/// <summary>Level-up picks. The texts have the form that the game used in the live run of 2026-12-26.</summary>
public class PickTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private static readonly Advisor Advisor = new(Known, new SynergyEngine(Known));

    private static HeldWeapon Weapon(int slot, string type, double damage = 0) => new(slot, type, Known.Weapons[type].Name, 5, 50, 10, 0.1, 0, 1, 0) { Damage = damage };
    private static OfferedCard Card(int position, string name, string text, int tier = 0, CardKind kind = CardKind.Weapon, Dictionary<string, double>? amounts = null) =>
        new(name, text, tier, kind, amounts ?? []) { Position = position };
    private static Snapshot Run(params HeldWeapon[] weapons) => AdviceTests.Run([], null, weapons) with { Character = "Verdicta" };

    [Fact]
    public void The_numbers_on_an_upgrade_decide_not_its_rarity()
    {
        // The case from the live run: this Rare card came last.
        var strong = Card(3, "Shuriken", "Proj. Count: 1.0 → 2.3\nProj. Size: 100% → 120%", 2);
        var weak = Card(1, "Shuriken", "Proj. Speed: 100% → 140%", 4);
        var advice = Advisor.Advise(new Offer([weak, Card(2, "Shuriken", "Damage: +0 → +2", 0), strong], 3, 2), Run(Weapon(1, "Shuriken")));
        Assert.Equal("Take 3: Shuriken", advice.Headline);
        Assert.Equal([3, 2, 1], advice.Picks.Select(p => p.Position));
        Assert.Contains("projectile count 1 to 2.3", advice.Picks[0].Reasons[0], StringComparison.OrdinalIgnoreCase);
        Assert.False(advice.IsGuess);
    }

    [Theory]
    [InlineData("Damage: +2 → +5", "Damage", 2, 5, false, true)]
    [InlineData("Crit Dmg: 0% → 25%", "Crit Damage", 0, 25, true, false)]
    [InlineData("Proj. Count: 1.0 → 2.3", "Projectile Count", 1, 2.3, false, false)]
    [InlineData("High Card: 10% → 20%", "High Card", 10, 20, true, false)]
    [InlineData("Effect Duration: 1.0s → 2.0s", "Effect Duration", 1, 2, false, false)]
    public void Reads_upgrade_lines(string text, string label, double old, double @new, bool percent, bool added) =>
        Assert.Equal(new UpgradeLine(label, old, @new, percent, added), WeaponCard.Read("Lv 2:\n" + text + "\nLast").Single());

    [Fact]
    public void Every_known_upgrade_label_raises_damage()
    {
        var model = new DamageModel(Run(Weapon(1, "Shuriken")));
        foreach (var label in new[] { "Damage", "Crit Chance", "Crit Dmg", "Proj. Size", "Proj. Speed", "Proj. Count", "Bounce Dmg", "High Card", "Attack Speed", "Roll Luck" })
            Assert.True(WeaponCard.Factor(WeaponCard.Read($"{label}: 10% → 20%"), model, Weapon(1, "Shuriken")) > 1, label);
        Assert.True(WeaponCard.Factor(WeaponCard.Read("Crit Chance: 10% → 20%\nCrit Dmg: 0% → 50%"), model) > WeaponCard.Factor(WeaponCard.Read("Crit Chance: 10% → 20%"), model));
    }

    [Fact]
    public void The_weapon_that_does_the_damage_gets_the_upgrade()
    {
        // Both do 8 damage of their own, so the same card raises both by as much.
        var run = Run(Weapon(1, "Shuriken", 9000), Weapon(2, "Firecracker", 1000));
        var advice = Advisor.Advise(new Offer([Card(1, "Firecracker", "Damage: +0 → +3"), Card(2, "Shuriken", "Damage: +0 → +3")], 0, 0), run);
        Assert.Equal("Take 2: Shuriken", advice.Headline);
        Assert.Contains(advice.Picks[0].Reasons, r => r.Contains("90% of your weapon damage"));
    }

    [Fact]
    public void Two_equal_cards_still_give_one_pick_marked_as_a_guess()
    {
        var card = Card(1, "Power", "+10% Damage", 0, CardKind.Stat, new() { ["damage"] = 10 });
        var advice = Advisor.Advise(new Offer([card, card with { Name = "Might", Position = 2 }], 0, 0), Run(Weapon(1, "Shuriken")));
        Assert.Equal("Take 1: Power", advice.Headline);
        Assert.True(advice.IsGuess);
        Assert.StartsWith("A guess", advice.Confidence);
    }

    [Fact]
    public void A_free_slot_alone_is_no_reason_to_take_a_weapon()
    {
        var run = Run(Weapon(1, "SwordOfDamocles"), Weapon(2, "Whip"), Weapon(3, "CircularSaw"));
        var advice = Advisor.Advise(new Offer([Card(1, "Combo Counter", "New"), Card(2, "Whip", "Damage: +0 → +4")], 0, 0), run);
        Assert.Equal("Take 2: Whip", advice.Headline);
        Assert.DoesNotContain(advice.Picks.SelectMany(p => p.Reasons), r => r.Contains("free slot"));
    }

    [Fact]
    public void Donation_depends_on_the_gold_you_hold()
    {
        RankedPick Pick(long gold) => Advisor.Advise(new Offer([Card(1, "Donation", "New")], 0, 0), Run(Weapon(1, "Shuriken")) with { Gold = (int)gold }).Picks[0];
        Assert.True(Pick(9000).Score > Pick(100).Score);
        Assert.Contains(Pick(9000).Reasons, r => r.Contains("+300% now"));
    }

    [Fact]
    public void Armor_cards_count_difficulty_and_random_stats()
    {
        var ring = Card(1, "Bent Copper Ring", "+7% Pickup Range\n+6% Difficulty", 0, CardKind.Armor, new() { ["pickup"] = 7 });
        var breeches = Card(2, "Torn Breeches", "Random stat ×2", 0, CardKind.Armor);
        var advice = Advisor.Advise(new Offer([ring, breeches], 0, 0), Run(Weapon(1, "Shuriken")));
        Assert.Equal("Take 2: Torn Breeches", advice.Headline);
        Assert.True(advice.IsGuess);
        Assert.Contains(advice.Picks[1].Reasons, r => r.Contains("adds 6% difficulty"));
        Assert.Contains("2 random stats", advice.Picks[0].Reasons[0]);
    }

    [Theory]
    [InlineData("+5% Crit Chance\n+5% XP")]
    [InlineData("+5% Crit Chance\n+5% Wisdom")]
    public void A_card_whose_numbers_are_all_known_is_not_called_partly_unknown(string text)
    {
        var rope = Card(1, "Waist Rope", text, 0, CardKind.Armor, new() { ["critchance"] = 5, ["xp"] = 5 });
        var pick = Advisor.Advise(new Offer([rope], 0, 0), Run(Weapon(1, "Shuriken"))).Picks[0];
        Assert.StartsWith("Numbers from the card", pick.Basis);
        Assert.False(pick.Guess);
        var part = Card(1, "Waist Rope", "+5% Crit Chance\n+5% Wisdom", 0, CardKind.Armor, new() { ["critchance"] = 5 });
        Assert.StartsWith("Part of this card", Advisor.Advise(new Offer([part], 0, 0), Run(Weapon(1, "Shuriken"))).Picks[0].Basis);
    }

    [Fact]
    public void Low_health_without_healing_makes_survival_count_more()
    {
        var offer = new Offer([Card(1, "Power", "+10% Damage", 0, CardKind.Stat, new() { ["damage"] = 10 }), Card(2, "Mend", "+0.4 HP Regen", 0, CardKind.Stat, new() { ["regen"] = 0.4 })], 0, 0);
        var run = Run(Weapon(1, "Shuriken")) with { MaxHealth = 90 };
        Assert.Equal("Take 1: Power", Advisor.Advise(offer, run with { Health = 90 }).Headline);
        Assert.Equal("Take 2: Mend", Advisor.Advise(offer, run with { Health = 8 }).Headline);
        var healing = run with { Health = 8, Stats = new Dictionary<string, double>(run.Stats) { ["regen"] = 1 } };
        Assert.InRange(new DamageModel(healing).Urgency, 1.01, new DamageModel(run with { Health = 8 }).Urgency - 0.5);
    }

    [Fact]
    public void Lifesteal_heals_by_hits_and_not_by_damage()
    {
        // The game gives 1 HP per hit with that chance, so it does little for one slow weapon and a lot for many fast ones.
        var one = Run(Weapon(1, "Shuriken"));
        var many = one with { Weapons = [Weapon(1, "Shuriken"), Weapon(2, "Aura"), Weapon(3, "Meteor")], Stats = new Dictionary<string, double> { ["attackspeed"] = 3, ["projectiles"] = 4 } };
        double Worth(Snapshot run) => new DamageModel(run).Of("lifesteal", 0.1).Defence;
        Assert.True(Worth(many) > 5 * Worth(one));
        // The damage of a hit changes nothing.
        Assert.Equal(Worth(many), Worth(many with { Stats = new Dictionary<string, double>(many.Stats) { ["damage"] = 9 } }), 9);
        // One HP every few seconds doesn't save a player who is nearly dead.
        var dying = one with { MaxHealth = 90, Health = 8 };
        Assert.Equal(new DamageModel(dying).Urgency, new DamageModel(dying with { Stats = new Dictionary<string, double> { ["lifesteal"] = 0.1 } }).Urgency, 9);
    }

    [Fact]
    public void Growth_stats_follow_the_games_own_curves()
    {
        var model = new DamageModel(Run(Weapon(1, "Shuriken")));
        double Growth(string stat) => model.Of(stat, 0.1).Growth;
        // Levels cost more and more XP, chests cost more and more gold, and luck only moves a few cards up a rarity.
        Assert.True(Growth("xp") > Growth("gold") && Growth("gold") > Growth("luck") && Growth("luck") > 0);
        // +100% Luck makes the average card and chest item about 3% and 13% better.
        Assert.InRange(DamageModel.LuckOn(1) - DamageModel.LuckOn(0), 0.10, 0.25);
        Assert.Equal(0.0025, DamageModel.EliteChest(0), 6);
        Assert.InRange(DamageModel.EliteChest(1000), 0.0195, 0.02);
        Assert.InRange(DamageModel.PowerupChance(1000), 5.9, 6);
        Assert.InRange(DamageModel.PowerupPower(1000), 2.9, 3);
    }

    [Fact]
    public void Difficulty_costs_what_the_monsters_gain_in_health()
    {
        var easy = new DamageModel(Run(Weapon(1, "Shuriken")) with { Difficulty = 0 }).Harder(0.1);
        var hard = new DamageModel(Run(Weapon(1, "Shuriken")) with { Difficulty = 1 }).Harder(0.1);
        // 0.5 ln 1.2 + 0.25 ln 1.6. The same step matters less in a run that is hard already.
        Assert.Equal(-0.2087, easy.Attack, 3);
        Assert.True(hard.Attack > easy.Attack && hard.Attack < 0 && easy.Defence < 0 && easy.Growth > 0);
        Assert.Equal(default, new DamageModel(null).Harder(0));
    }

    [Fact]
    public void Planetary_Alignment_means_take_every_card()
    {
        var offer = new Offer([Card(1, "Power", "+10% Damage", 0, CardKind.Stat, new() { ["damage"] = 10 }), Card(2, "Push", "+5% Knockback", 0, CardKind.Stat, new() { ["knockback"] = 5 })], 3, 0) { TakeAll = true };
        var advice = Advisor.Advise(offer, Run(Weapon(1, "Shuriken")));
        Assert.Equal("Take both cards", advice.Headline);
        Assert.EndsWith("Start with 1: Power.", advice.Confidence);
        // The last one left is a normal pick.
        Assert.Equal("Take 1: Power", Advisor.Advise(offer with { Cards = [offer.Cards[0]] }, Run(Weapon(1, "Shuriken"))).Headline);
    }

    [Fact]
    public void An_unknown_second_weapon_does_not_beat_a_measured_upgrade()
    {
        // Levels 6 and 7 of the live run: the new Shuriken came first against upgrades worth about 31% and 14%.
        PickAdvice Pick(string weapon, string upgrade, int level) =>
            Advisor.Advise(new Offer([Card(1, weapon, "New"), Card(2, "Judgment Arrow", upgrade)], 0, 0), Run(Weapon(1, "JudgmentArrow", 5000)) with { Level = level });
        Assert.Equal("Take 2: Judgment Arrow", Pick("Shuriken", "Damage: +0 → +3", 6).Headline);
        Assert.Equal("Take 2: Judgment Arrow", Pick("Shuriken", "Damage: +6 → +8", 7).Headline);
        // A missing weapon of the chosen build does, because the run needs it.
        var advisor = new Advisor(Known, new SynergyEngine(Known)) { Target = Known.CharacterBuilds.First(b => b.Character == "Verdicta") with { Weapons = ["Judgment Arrow", "Whip"] } };
        var whip = advisor.Advise(new Offer([Card(1, "Whip", "New"), Card(2, "Judgment Arrow", "Damage: +0 → +3")], 0, 0), Run(Weapon(1, "JudgmentArrow", 5000)) with { Level = 7 });
        Assert.Equal("Take 1: Whip", whip.Headline);
        Assert.Equal(BuildRole.Part, whip.Picks[0].InBuild);
    }

    [Fact]
    public void Crit_damage_counts_with_the_crit_chance_of_its_own_weapon()
    {
        var model = new DamageModel(Run(Weapon(1, "Shuriken")));
        var line = WeaponCard.Read("Lv 3:\nCrit Dmg: 22% → 42%");
        // Double damage plus 22% or 42%, at the weapon's own chance of 50%.
        Assert.Equal((1 + 0.5 * 1.42) / (1 + 0.5 * 1.22), WeaponCard.Factor(line, model, Weapon(1, "Shuriken") with { CritChance = 0.5 }), 6);
        Assert.Equal(1, WeaponCard.Factor(line, model, Weapon(1, "Shuriken") with { CritChance = 0 }), 6);
    }

    [Fact]
    public void Crit_chance_is_worth_something_from_the_start() =>
        // 10% chance to do double damage, on top of a weapon's 10%: from 1.10 to 1.20.
        Assert.Equal(Math.Log(1.2 / 1.1), new DamageModel(Run(Weapon(1, "Shuriken"))).Of("critchance", 0.1).Attack, 6);

    [Theory]
    [InlineData("+7% Pickup Range / +6% Difficulty", "pickup=0.07 difficulty=0.06")]
    [InlineData("+12% Damage +5% Luck", "damage=0.12 luck=0.05")]
    [InlineData("+20 Max HP, -10% Damage vs Elites", "maxhp=20 elitedamage=-0.1")]
    [InlineData("+1 Projectile Count", "projectiles=1")]
    [InlineData("Fires 3 cards", "")]
    public void Reads_bonuses_from_a_text(string text, string expected) =>
        Assert.Equal(expected, string.Join(" ", Advisor.BonusesIn(text).Select(b => FormattableString.Invariant($"{b.Key}={b.Value:0.##}"))));
}
