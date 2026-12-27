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

    [Theory]
    [InlineData(520 * 0.941177, 600, 1.45, 3126583)]
    [InlineData(350, 600, 1.45, 2235958)]
    [InlineData(520 * 0.941177, 780, 1.68, 47025663)]
    [InlineData(410, 780, 1.68, 39395297)]
    [InlineData(350, 960, 2, 890283150)]
    [InlineData(410, 960, 2, 1042903134)]
    public void Boss_health_matches_on_the_second_map_from_ten_minutes_on(double boss, double clock, double difficulty, double seen) =>
        Assert.Equal(1, BossWaves.Health(2, clock, difficulty, boss) / seen, 0.005);

    [Theory]
    [InlineData(410, 180, 2, 37699797)]
    [InlineData(350, 180, 2, 32182756)]
    [InlineData(410, 420, 2.32, 54091774)]
    [InlineData(520 * 0.941177, 600, 2.4, 77560236)]
    [InlineData(410, 600, 2.4, 64975335)]
    [InlineData(520 * 0.941177, 780, 2.94, 1743938205)]
    [InlineData(350, 780, 2.94, 1247167303)]
    [InlineData(520 * 0.941177, 960, 3.17, 62403087345)]
    [InlineData(410, 960, 3.17, 52277581111)]
    public void Boss_health_matches_on_the_third_map(double boss, double clock, double difficulty, double seen) =>
        Assert.Equal(1, BossWaves.Health(3, clock, difficulty, boss) / seen, 0.005);

    [Fact]
    public void The_start_of_a_new_map_never_gets_a_yes()
    {
        // As in a live run: a huge total from the crowds of the last map, and a last boss fight that was only a two second burst
        // before the player left.
        var risk = new RiskAdvisor(_advisor);
        for (var t = 950; t < 960; t++) risk.Look(Run(t, 16e6 * t, 2) with { Kills = 9000, Difficulty = 2, Bosses = [] });
        for (var t = 960; t <= 962; t++) risk.Look(Run(t, 16e6 * t, 2) with { Kills = 9000, Difficulty = 2, Bosses = [new("Cable Rat", 1_042_903_134 - 26.7e6 * (t - 960), 1_042_903_134, false)] });
        risk.Look(Run(963, 16e6 * 963, 2) with { Kills = 9000, Difficulty = 2, Bosses = [] });
        for (var t = 5; t <= 110; t++)
        {
            var advice = risk.Look(Run(t, 16e6 * 963 + 100_000 * t, 3) with { Kills = 9000, Difficulty = 2, Bosses = [] });
            Assert.True(advice.Skull is { Yes: false }, $"skull at {t}");
            Assert.True(advice.Difficulty is { Yes: false }, $"difficulty at {t}");
        }
    }

    [Fact]
    public void A_boss_fight_on_this_map_counts_more_than_the_damage_to_crowds()
    {
        // A boss that takes 60 seconds, while the whole crowd loses many times more.
        var risk = new RiskAdvisor(_advisor);
        for (var t = 600; t < 660; t++) risk.Look(Run(t, 16e6 * t, 2) with { Bosses = [new("The Oracle", 6e6 - 1e5 * (t - 600), 6e6, true)] });
        var advice = risk.Look(Run(660, 16e6 * 660, 2) with { Bosses = [] });
        Assert.False(advice.Skull!.Yes);
        Assert.False(advice.Difficulty!.Yes);
    }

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
        Assert.InRange(fights.Expected(1, 791, out _)!.Value, 1000, 2000);

        // It comes back, and both die: 600,000 health in 20 seconds.
        BossBar Hurt(string name, double left) => new(name, left, 300_000, false);
        for (var t = 0; t <= 20; t++)
            fights.Add(Run(800 + t, 5_000_000 + 28_000 * t) with { Bosses = t is > 3 and < 8 ? [Hurt("King", 300_000 - 14_000 * t)] : t > 18 ? [Hurt("King", 10_000)] : [Hurt("Anvil Titan", 300_000 - 14_000 * t), Hurt("King", 300_000 - 14_000 * t)] });
        fights.Add(Run(821, 5_000_000) with { Bosses = [] });
        Assert.InRange(fights.Expected(1, 821, out _)!.Value, 25_000, 30_000);
    }

    [Fact]
    public void A_boss_that_dies_between_two_reads_counts_if_the_damage_covers_it()
    {
        // As in a live run: three bosses lose their bars with nearly full health, and the total goes up by more than that.
        double After(double jump)
        {
            var fights = new BossFights();
            BossBar Boss(double left) => new("Peacock", left, 46e6, false);
            for (var t = 420; t <= 425; t++) fights.Add(Run(t, 1e9, 3) with { Bosses = [Boss(46e6), Boss(45e6), Boss(44e6), Boss(46e6)] });
            fights.Add(Run(426, 1e9 + jump, 3) with { Bosses = [Boss(46e6)] });
            for (var t = 427; t < 440; t++) fights.Add(Run(t, 1e9 + jump, 3) with { Bosses = [Boss(46e6 - 2e6 * (t - 426))] });
            fights.Add(Run(440, 1e9 + jump * 2, 3) with { Bosses = [] });
            return fights.Expected(3, 440, out _)!.Value;
        }
        Assert.Equal(181e6 / 20, After(149e6), 1e5);
        Assert.True(After(5e6) < 2e6);
    }

    [Fact]
    public void Damage_while_Rage_is_on_is_not_lasting_strength()
    {
        // 700 a second gets a no with twice the difficulty. Four times that for 25 seconds must not change it.
        var risk = new RiskAdvisor(_advisor);
        RiskAdvice? advice = null;
        double total = 0;
        for (var t = 340; t <= 400; t++)
        {
            var rage = t is >= 365 and < 390;
            advice = risk.Look(Run(t, total) with { Difficulty = 0.8, Boosts = rage ? ["Rage"] : [] });
            Assert.False(advice.Skull!.Yes, $"at {t}");
            total += rage ? 2800 : 700;
        }
        // Haste only makes the player run faster.
        var fast = After(400, 20_000, r => r with { Boosts = ["Haste"] });
        Assert.True(fast.Skull!.Yes);
        // Nothing but Rage is nothing to go on.
        Assert.True(After(400, 20_000, r => r with { Boosts = ["Rage"] }).Skull is { Yes: false, Guess: true });
    }

    [Fact]
    public void A_minute_that_the_hourglass_skips_was_not_played()
    {
        // The skip comes 30 seconds in, and the damage per second stays 1,000.
        double Clock(int t) => 680 + t + (t >= 30 ? 60 : 0);
        var rate = new DamageRate();
        double? seen = null;
        for (var t = 0; t <= 50; t++) seen = rate.Add(Run(Clock(t), 1000 * t));
        Assert.Equal(1000, seen!.Value, 20.0);

        double Fight()
        {
            var fights = new BossFights();
            for (var t = 0; t < 50; t++) fights.Add(Run(Clock(t), 1000 * t) with { Bosses = [new("King", 50_000 - 1000 * t, 50_000, false)] });
            fights.Add(Run(Clock(50), 50_000) with { Bosses = [] });
            return fights.Expected(1, Clock(50), out _)!.Value;
        }
        Assert.Equal(1000, Fight(), 25.0);
    }

    [Fact]
    public void A_boss_fight_with_Rage_counts_as_a_longer_one()
    {
        double With(int rage)
        {
            var fights = new BossFights();
            for (var t = 0; t <= 20; t++)
                fights.Add(Run(780 + t, 1e6 * t, 2) with { Boosts = t > 0 && t <= rage ? ["Rage"] : [], Bosses = t == 20 ? [] : [new("The Oracle", 20e6 - 1e6 * t, 20e6, true)] });
            return fights.Expected(2, 800, out _)!.Value;
        }
        Assert.Equal(1e6, With(0), 1);
        // Rage does 1.55 times the damage 1.9 times as often. One more second counts, because it can end between two reads.
        Assert.Equal(20e6 / (9 + 11 * 1.55 * 1.9), With(10), 1);
    }

    [Fact]
    public void The_player_keeps_getting_stronger_on_the_next_map()
    {
        var fights = new BossFights();
        for (var t = 780; t < 800; t++) fights.Add(Run(t, 1e6 * t, 2) with { Bosses = [new("The Oracle", 20e6 - 1e6 * (t - 780), 20e6, true)] });
        fights.Add(Run(800, 800e6, 2) with { Bosses = [] });
        for (var t = 0; t <= 60; t++) fights.Add(Run(t, 800e6, 3) with { Bosses = null });
        var then = fights.Expected(3, 180, out var here)!.Value;
        Assert.False(here);
        Assert.Equal(1e6 * Math.Pow(1.3, 3), then, 1e3);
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
        Assert.True(risk.Look(Run(5, 590_000_001, 2) with { Kills = 3000 }).Skull is { Yes: false, Guess: true });
    }

    [Fact]
    public void The_chosen_build_decides_how_much_risk_is_worth_it()
    {
        // The same run with the same two items. Only the build that is made of them takes the bigger risk.
        Snapshot Holding(Snapshot r) => r with { Items = [new("Boss Music", 3, 1), new("Fresh Meat Detector", 3, 1)] };
        var other = Known.CharacterBuilds.First(b => !b.Items.Concat(b.Rare).Any(i => i is "Boss Music" or "Fresh Meat Detector"));

        _advisor.Target = other;
        Assert.False(After(400, 400, Holding).Skull!.Yes);
        Assert.False(After(400, 400, Holding).Difficulty!.Yes);

        _advisor.Target = other with { Items = [.. other.Items, "Boss Music", "Fresh Meat Detector"] };
        var skull = After(400, 400, Holding).Skull!;
        Assert.True(skull is { Yes: true, Guess: true });
        Assert.Contains("Boss Music", skull.Reason);
        Assert.Contains("Fresh Meat Detector", After(400, 400, Holding).Difficulty!.Reason);

        // A part that the player doesn't hold yet can't profit from anything.
        Assert.False(After(400, 400).Skull!.Yes);
    }
}
