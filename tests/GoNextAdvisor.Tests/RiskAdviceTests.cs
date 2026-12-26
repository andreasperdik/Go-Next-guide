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
        Assert.Equal(1.6, BossWaves.Health(1, 420, 0.1) / BossWaves.Health(1, 420, 0), 6);
        // A minute later the middle of 1 and 2, and twice that from the eclipse on.
        Assert.Equal(3, BossWaves.Health(1, 660, 0) / BossWaves.Health(1, 600, 0), 6);
    }

    [Theory]
    [InlineData(410, 180, 0, 1559)]
    [InlineData(350, 420, 0.23, 11160)]
    [InlineData(410, 600, 0.29, 21944)]
    [InlineData(350, 600, 0.29, 18733)]
    [InlineData(520 * 1.1, 600, 0.29, 30614)]
    [InlineData(410, 780, 0.41, 249399)]
    [InlineData(350, 780, 0.41, 212901)]
    [InlineData(520 * 1.1, 780, 0.41, 347942)]
    public void Boss_health_matches_the_bars_of_a_live_run(double boss, double clock, double difficulty, double seen) =>
        Assert.Equal(1, BossWaves.Health(1, clock, difficulty, boss) / seen, 0.005);

    [Theory]
    [InlineData(180, 0.63, 576922)]
    [InlineData(420, 0.81, 1051113)]
    public void Boss_health_matches_on_the_second_map(double clock, double difficulty, double seen) =>
        Assert.Equal(1, BossWaves.Health(2, clock, difficulty, 350) / seen, 0.005);

    [Fact]
    public void A_boss_fight_shows_strength_that_weak_monsters_hide()
    {
        // 600,000 health in 10 seconds on the first map, then a new map where the monsters have little health to lose.
        var risk = new RiskAdvisor(_advisor);
        BossBar[] Two(double left) => [new("King", left, 300_000, false), new("King", left, 300_000, false)];
        RiskAdvice At(int map, double t, double total, params BossBar[] bosses) => risk.Look(Run(t, total, map) with { Kills = 3000, Difficulty = 0.5, Bosses = bosses });
        for (var t = 780; t < 790; t++) At(1, t, 5_000_000, Two(300_000 - 30_000 * (t - 780)));
        At(1, 790, 5_600_000);
        RiskAdvice? advice = null;
        for (var t = 60; t <= 115; t += 5) advice = At(2, t, 5_600_000 + 1000 * t);
        Assert.True(advice!.Difficulty is { Yes: true, Guess: true });

        // A fight that the player left says nothing, and neither does one of another run.
        var left = new RiskAdvisor(_advisor);
        for (var t = 780; t < 790; t++) left.Look(Run(t, 5_000_000) with { Bosses = Two(300_000 - 30_000 * (t - 780)) });
        for (var t = 60; t <= 115; t += 5) advice = left.Look(Run(t, 5_600_000 + 1000 * t, 2) with { Difficulty = 0.5, Bosses = [] });
        Assert.False(advice.Difficulty!.Yes);
        // Neither does a boss whose bar goes away without a scratch.
        var far = new RiskAdvisor(_advisor);
        for (var t = 780; t < 790; t++) far.Look(Run(t, 5_000_000) with { Bosses = Two(300_000) });
        far.Look(Run(790, 5_000_000) with { Bosses = [] });
        for (var t = 60; t <= 115; t += 5) advice = far.Look(Run(t, 5_600_000 + 1000 * t, 2) with { Difficulty = 0.5, Bosses = [] });
        Assert.False(advice.Difficulty!.Yes);
        for (var t = 60; t <= 115; t += 5) advice = risk.Look(Run(t, 1000 * t, 2) with { RunId = 9, Difficulty = 0.5, Bosses = [] });
        Assert.False(advice.Difficulty!.Yes);
    }

    [Fact]
    public void A_bar_that_goes_away_while_another_boss_is_left_does_not_count_as_a_kill()
    {
        // Both bosses lose 10,000 health. The first one loses its bar halfway, because it is too far off.
        var fights = new BossFights();
        BossBar Boss(string name, int t) => new(name, 300_000 - 1000 * (t - 780), 300_000, false);
        for (var t = 780; t <= 790; t++) fights.Add(Run(t, 5_000_000) with { Bosses = t < 785 ? [Boss("Anvil Titan", t), Boss("King", t)] : [Boss("King", t)] });
        fights.Add(Run(791, 5_000_000) with { Bosses = [] });
        Assert.InRange(fights.Expected(2, 180, out _)!.Value, 1000, 2000);

        // It comes back, and both die: 600,000 health in 20 seconds.
        BossBar Hurt(string name, double left) => new(name, left, 300_000, false);
        for (var t = 0; t <= 20; t++)
            fights.Add(Run(800 + t, 5_000_000) with { Bosses = t is > 3 and < 8 ? [Hurt("King", 300_000 - 14_000 * t)] : t > 18 ? [Hurt("King", 10_000)] : [Hurt("Anvil Titan", 300_000 - 14_000 * t), Hurt("King", 300_000 - 14_000 * t)] });
        fights.Add(Run(821, 5_000_000) with { Bosses = [] });
        Assert.InRange(fights.Expected(2, 180, out _)!.Value, 25_000, 30_000);
    }

    [Fact]
    public void From_ten_minutes_on_one_boss_is_the_superboss()
    {
        Assert.Equal(2 * BossWaves.Health(1, 420, 0), BossWaves.WaveHealth(1, 420, 0, 2), 3);
        Assert.Equal(BossWaves.SuperBossHealth(1, 600, 0) + BossWaves.Health(1, 600, 0), BossWaves.WaveHealth(1, 600, 0, 2), 3);
    }

    [Fact]
    public void A_skull_yes_never_stands_when_the_chests_would_not_be_gold()
    {
        // Difficulty from cards doubles the health of the bosses right after the yes, as in a live run.
        var risk = new RiskAdvisor(_advisor);
        RiskAnswer Ask(double t, double harder) => risk.Look(Run(t, 900 * t) with { Difficulty = harder }).Skull!;
        for (var t = 370; t < 400; t += 5) Ask(t, 0);
        Assert.True(Ask(400, 0).Yes);
        Assert.True(Ask(401, 0.1).Yes);
        Assert.False(Ask(402, 0.3).Yes);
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
        Assert.Equal(new RiskAdvice(null, null), new RiskAdvisor(_advisor).Look(Run(0, 100_000, 2) with { Kills = 3000 }));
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
        Assert.False(After(400, 350, Holding).Skull!.Yes);
        Assert.False(After(400, 350, Holding).Difficulty!.Yes);

        _advisor.Target = other with { Items = [.. other.Items, "Boss Music", "Fresh Meat Detector"] };
        var skull = After(400, 350, Holding).Skull!;
        Assert.True(skull is { Yes: true, Guess: true });
        Assert.Contains("Boss Music", skull.Reason);
        Assert.Contains("Fresh Meat Detector", After(400, 350, Holding).Difficulty!.Reason);

        // A part that the player doesn't hold yet can't profit from anything.
        Assert.False(After(400, 350).Skull!.Yes);
    }
}
