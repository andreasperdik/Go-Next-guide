using GoNextAdvisor.Core.Advice;

namespace GoNextAdvisor.Tests;

public class CardOddsTests
{
    [Theory]
    [InlineData(0, 57.28, 0.94)]
    [InlineData(1, 48.29, 2.53)]
    public void Rarity_chances_follow_the_games_table(double luck, double common, double legendary)
    {
        var chances = CardRules.Chances(luck);
        Assert.Equal(common, chances[0] * 100, 1);
        Assert.Equal(legendary, chances[3] * 100, 1);
    }

    [Fact]
    public void The_best_of_a_deal_draws_no_card_twice()
    {
        (double, IEnumerable<(double, double)>) One(double value) => (1, [(value, 1)]);
        // Two of three equal weights: the card worth 3 is in two of three deals.
        var odds = new CardOdds([One(1), One(2), One(3)], 2);
        Assert.Equal(2 * (1.0 / 3) + 3 * (2.0 / 3), odds.Expected, 6);
        Assert.Equal(2, odds.Below(0.2));
    }
}
