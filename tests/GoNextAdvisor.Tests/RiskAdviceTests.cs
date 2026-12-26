using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

public class RiskAdviceTests
{
    private static readonly Knowledge Known = Knowledge.Load();
    private readonly Advisor _advisor = new(Known, new SynergyEngine(Known));

    private static Snapshot Run(double clock, double damage, int map = 1) => AdviceTests.Run([], null) with
    {
        MapNumber = map, MapSeconds = clock, TotalDamage = damage, Difficulty = 0, BonusBosses = 0, BossSkulls = (0, 4), StreetLamps = (0, 8),
    };

    /// <summary>What the advisor says after half a minute with this much damage per second, ending at the clock's time.</summary>
    private RiskAdvice After(double clock, double perSecond, Func<Snapshot, Snapshot>? change = null)
    {
        var risk = new RiskAdvisor(_advisor);
        RiskAdvice? advice = null;
        for (var t = clock - 30; t <= clock; t += 5) advice = risk.Look((change ?? (r => r))(Run(t, perSecond * t)));
        return advice!;
    }

    [Theory]
    [InlineData(0, 180)]
    [InlineData(180, 420)]
    [InlineData(419, 420)]
    [InlineData(500, 600)]
    [InlineData(600, 780)]
    [InlineData(800, 960)]
    public void Knows_when_the_next_bosses_come(double clock, double wave) => Assert.Equal(wave, BossWaves.Next(clock));

    [Fact]
    public void Boss_health_follows_the_games_rules()
    {
        // 520 x 0.7 x 1.2857 x 1.25, times 1 + 149 x (420 / 1800)^1.796.
        Assert.Equal(6976, BossWaves.Health(1, 420, 0), 30.0);
        Assert.Equal(1.6, BossWaves.Health(1, 420, 0.1) / BossWaves.Health(1, 420, 0), 6);
        // After 10:00 it doubles every minute on the first map, on top of the usual growth.
        Assert.InRange(BossWaves.Health(1, 660, 0) / BossWaves.Health(1, 600, 0), 2, 2.5);
    }

    [Fact]
    public void Strong_damage_gets_a_yes_to_both()
    {
        var advice = After(400, 20_000);
        Assert.True(advice.Skull is { Yes: true, Guess: false });
        Assert.Contains("2 bosses at 7:00", advice.Skull!.Reason);
        Assert.Contains("can't undo", advice.Skull.Risk);
        Assert.True(advice.Difficulty is { Yes: true, Guess: false });
        Assert.Contains("whole run", advice.Difficulty!.Risk);
    }

    [Fact]
    public void Weak_damage_gets_a_no_to_both()
    {
        var advice = After(400, 50);
        Assert.True(advice.Skull is { Yes: false, Guess: false });
        Assert.True(advice.Difficulty is { Yes: false, Guess: false });
    }

    [Fact]
    public void Low_health_turns_a_yes_into_a_no()
    {
        var advice = After(400, 20_000, r => r with { Health = 20 });
        Assert.True(advice.Skull is { Yes: false });
        Assert.True(advice.Difficulty is { Yes: false });
        Assert.Contains("health is low", advice.Skull!.Reason);
    }

    [Fact]
    public void Every_skull_already_used_makes_the_next_one_harder()
    {
        Assert.True(After(400, 700).Skull!.Yes);
        Assert.False(After(400, 700, r => r with { BonusBosses = 3 }).Skull!.Yes);
        Assert.False(After(400, 700, r => r with { Difficulty = 0.8 }).Skull!.Yes);
    }

    [Fact]
    public void Says_nothing_where_there_is_nothing_to_decide()
    {
        Assert.Null(After(400, 700, r => r with { BossSkulls = (4, 4) }).Skull);
        Assert.NotNull(After(400, 700, r => r with { BossSkulls = (4, 4) }).Difficulty);
        Assert.Equal(new RiskAdvice(null, null), After(400, 700, r => r with { BossSkulls = (0, 0), StreetLamps = (0, 0) }));
        Assert.Equal(new RiskAdvice(null, null), After(400, 700, r => r with { MapSeconds = null }));
    }

    [Fact]
    public void Still_answers_when_the_game_hides_the_numbers_but_calls_it_a_guess()
    {
        var advice = After(400, 20_000, r => r with { Difficulty = null, BonusBosses = null, BossSkulls = null, StreetLamps = null });
        Assert.True(advice.Skull is { Yes: true, Guess: true });
        Assert.True(advice.Difficulty is { Yes: true, Guess: true });
    }

    [Fact]
    public void The_first_read_is_only_a_guess() => Assert.True(new RiskAdvisor(_advisor).Look(Run(400, 8_000_000)).Skull is { Guess: true });

    [Fact]
    public void Damage_from_the_last_map_does_not_count_for_the_new_one()
    {
        var risk = new RiskAdvisor(_advisor);
        for (var t = 500; t <= 590; t += 10) risk.Look(Run(t, t * 1_000_000d));
        Assert.True(risk.Look(Run(5, 590_000_001, 2) with { Kills = 3000 }).Skull is { Guess: true });
    }

    [Fact]
    public void The_chosen_build_decides_how_much_risk_is_worth_it()
    {
        // The same run with the same two items. Only the build that is made of them takes the bigger risk.
        Snapshot Holding(Snapshot r) => r with { Items = [new("Boss Music", 3, 1), new("Fresh Meat Detector", 3, 1)] };
        var other = Known.CharacterBuilds.First(b => !b.Items.Concat(b.Rare).Any(i => i is "Boss Music" or "Fresh Meat Detector"));

        _advisor.Target = other;
        Assert.False(After(400, 330, Holding).Skull!.Yes);
        Assert.False(After(400, 400, Holding).Difficulty!.Yes);

        _advisor.Target = other with { Items = [.. other.Items, "Boss Music", "Fresh Meat Detector"] };
        var skull = After(400, 330, Holding).Skull!;
        Assert.True(skull is { Yes: true, Guess: true });
        Assert.Contains("Boss Music", skull.Reason);
        Assert.Contains("Fresh Meat Detector", After(400, 400, Holding).Difficulty!.Reason);

        // A part that the player doesn't hold yet can't profit from anything.
        Assert.False(After(400, 330).Skull!.Yes);
    }
}
