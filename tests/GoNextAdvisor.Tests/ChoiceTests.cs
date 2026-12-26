using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

/// <summary>What to take from altars, vaults, shops and chests.</summary>
public class ChoiceTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private readonly Advisor _advisor = new(Known, new SynergyEngine(Known));

    private static readonly HeldWeapon Shotgun = new(1, "Shotgun", "Shotgun", 5, 50, 0, 0.05, 0, 1, 0);

    private static Snapshot Run(int gold = 1000, params string[] items) => AdviceTests.Run(items, null, Shotgun) with { Gold = gold };

    // The game writes a blessing's bonuses where other cards have their name.
    private static Offer Altar(params string[] blessings) => new(blessings.Select((b, i) =>
        new OfferedCard(b.Replace("\n", ", "), b, 0, CardKind.Stat, new Dictionary<string, double>()) { Position = i + 1 }).ToList(), 0, 0) { Kind = ChoiceKind.Altar };

    private static OfferedCard Item(string name, int position, int? price = null, bool atLimit = false) =>
        new(name, Known.Items[name].Description, Known.Items[name].Tier, CardKind.Item, new Dictionary<string, double>()) { Position = position, Price = price, AtLimit = atLimit };

    private static Offer Shop(ChoiceKind kind, params OfferedCard[] items) => new(items, 0, 0) { Kind = kind };

    [Fact]
    public void An_altar_pick_comes_from_the_bonuses_and_not_from_rarity()
    {
        var advice = _advisor.Advise(Altar("+9% Range\n+8% Projectile Speed", "+12% Damage\n+9% Attack Speed", "+10% Gold Gain\n+10% Pickup Range"), Run());
        Assert.Equal("Take 2: +12% Damage, +9% Attack Speed", advice.Headline);
        Assert.False(advice.IsGuess);
        Assert.Contains("damage", advice.Picks[0].Reasons[0]);
    }

    [Fact]
    public void Every_bonus_that_a_blessing_can_have_is_known()
    {
        // The template list in the game's code, build 27672196.
        string[] percent = ["Damage", "Attack Speed", "Crit Chance", "Crit Damage", "Lifesteal", "Damage vs Elites", "Projectile Size", "Projectile Speed", "Knockback", "Range", "Armor", "Evasion",
            "Move Speed", "Dash Distance", "Pickup Range", "XP Gain", "Gold Gain", "Chest Drop", "Luck", "Powerup Chance", "Powerup Power", "Powerup Multiplier", "Difficulty"];
        string[] flat = ["Projectiles", "Max HP", "HP Regen", "Thorns", "Jump"];
        foreach (var text in percent.Select(n => $"+10% {n}").Concat(flat.Select(n => $"+1.5 {n}")))
        {
            Assert.Single(Advisor.BonusesIn(text, out var unknown));
            Assert.Empty(unknown);
        }
        Assert.Equal(0.1, Advisor.BonusesIn("+10% Damage vs Elites", out _)["elitedamage"], 6);
    }

    [Fact]
    public void A_bonus_without_a_value_is_named_and_makes_the_pick_a_guess()
    {
        var advice = _advisor.Advise(Altar("+12% Elite Spawn\n+12% Damage", "+9% Range\n+8% Knockback"), Run());
        Assert.StartsWith("Take 1", advice.Headline);
        Assert.True(advice.IsGuess);
        Assert.Contains(advice.Picks[0].Reasons, r => r.Contains("elite spawn"));
    }

    [Fact]
    public void Crit_blessings_gain_worth_with_the_crit_you_have()
    {
        var offer = Altar("+10% Crit Damage\n+9% Range", "+9% Attack Speed\n+9% Range");
        var low = AdviceTests.Run([], new() { ["critchance"] = 0 }, Shotgun);
        var high = AdviceTests.Run([], new() { ["critchance"] = 1 }, Shotgun);
        double Crit(Snapshot run) => _advisor.Advise(offer, run).Picks.Single(p => p.Position == 1).Score;
        Assert.True(Crit(high) > Crit(low));
    }

    [Fact]
    public void A_vault_and_a_shop_agree_on_the_same_items()
    {
        var run = Run(1000, "Goblin Glue");
        OfferedCard[] Stock(int? price) => [Item("Personal Space", 1, price), Item("Brittle", 2, price), Item("BIC Pen Springs", 3, price)];
        Assert.Equal("Take 2: Brittle", _advisor.Advise(Shop(ChoiceKind.Vault, Stock(0)), run).Headline);
        Assert.Equal("Buy 2: Brittle", _advisor.Advise(Shop(ChoiceKind.Merchant, Stock(100)), run).Headline);
    }

    [Fact]
    public void A_vault_with_nothing_useful_is_rerolled_but_still_names_one()
    {
        var offer = Shop(ChoiceKind.Vault, Item("Personal Space", 1, 0), Item("Plot Armor", 2, 0)) with { Rerolls = 2 };
        var advice = _advisor.Advise(offer, Run());
        Assert.True(advice.SuggestReroll);
        Assert.Contains("take", advice.Confidence);
        Assert.StartsWith("Take", _advisor.Advise(offer with { Rerolls = 0 }, Run()).Headline);
    }

    [Fact]
    public void A_shop_pick_is_one_you_can_pay()
    {
        var shop = Shop(ChoiceKind.Merchant, Item("Brittle", 1, 5000), Item("Rusty Spoon", 2, 300));
        var advice = _advisor.Advise(shop, Run(1000, "Goblin Glue"));
        Assert.Equal("Buy 2: Rusty Spoon", advice.Headline);
        Assert.True(advice.Picks.Single(p => p.Position == 1).TooExpensive);
    }

    [Fact]
    public void Without_enough_gold_the_shop_advice_names_what_to_save_for()
    {
        var advice = _advisor.Advise(Shop(ChoiceKind.Merchant, Item("Rusty Spoon", 1, 300), Item("Personal Space", 2, 200)), Run(100));
        Assert.Equal("Save up for 1: Rusty Spoon", advice.Headline);
        Assert.False(advice.TakeOne);
        Assert.Contains("200 more gold", advice.Confidence);
    }

    [Fact]
    public void Gold_is_kept_when_nothing_in_the_shop_helps()
    {
        var advice = _advisor.Advise(Shop(ChoiceKind.Merchant, Item("Personal Space", 1, 100), Item("Plot Armor", 2, 100)), Run());
        Assert.Equal("Buy nothing", advice.Headline);
        Assert.False(advice.TakeOne);
    }

    [Fact]
    public void An_item_at_the_games_limit_is_never_the_pick()
    {
        var advice = _advisor.Advise(Shop(ChoiceKind.Vault, Item("Rusty Spoon", 1, 0, atLimit: true), Item("Personal Space", 2, 0)), Run());
        Assert.Equal("Take 2: Personal Space", advice.Headline);
        Assert.Equal("Leave", _advisor.Advise(Shop(ChoiceKind.Vault, Item("Rusty Spoon", 1, 0, atLimit: true)), Run()).Headline);
    }

    [Fact]
    public void Effects_without_a_number_still_count_and_revives_are_not_judged_by_what_runs_held()
    {
        var advice = _advisor.Advise(Shop(ChoiceKind.Vault, Item("BIC Pen Springs", 1, 0), Item("Phoenix", 2, 0)), Run());
        Assert.Equal("Take 2: Phoenix", advice.Headline);
        Assert.True(advice.IsGuess);
        Assert.DoesNotContain(advice.Picks[0].Reasons, r => r.Contains("strong runs"));
    }

    [Fact]
    public void Halved_health_counts_against_doubled_damage()
    {
        var offer = Shop(ChoiceKind.Vault, Item("Terms and Conditions", 1, 0));
        double Score(Goal goal) { _advisor.Goal = goal; return _advisor.Advise(offer, Run()).Picks[0].Score; }
        Assert.True(Score(Goal.Survive) < Score(Goal.Balanced));
        Assert.True(Score(Goal.Balanced) < Score(Goal.Damage));
        Assert.Contains("halves", _advisor.Advise(offer, Run()).Picks[0].Reasons[0]);
    }

    [Fact]
    public void A_chest_gives_both_of_its_items()
    {
        var both = Shop(ChoiceKind.Chest, Item("Personal Space", 1), Item("Rusty Spoon", 2)) with { Banishes = 2 };
        Assert.Equal("Take both", _advisor.Advise(both, Run()).Headline);
        var one = Shop(ChoiceKind.Chest, Item("Personal Space", 1)) with { Banishes = 2 };
        Assert.Equal("Banish Personal Space", _advisor.Advise(one, Run()).Headline);
        Assert.Equal("Take Personal Space", _advisor.Advise(one with { Banishes = 0 }, Run()).Headline);
    }

    [Theory]
    [InlineData(ChoiceKind.Altar)]
    [InlineData(ChoiceKind.Vault)]
    [InlineData(ChoiceKind.Merchant)]
    public void One_choice_is_named_even_between_equals(ChoiceKind kind)
    {
        var offer = kind == ChoiceKind.Altar ? Altar("+12% Damage\n+9% Range", "+12% Damage\n+9% Range") : Shop(kind, Item("Rusty Spoon", 1, 10), Item("Rusty Spoon", 2, 10));
        var advice = _advisor.Advise(offer, Run());
        Assert.Contains(" 1: ", advice.Headline);
        Assert.True(advice.IsGuess);
    }
}
