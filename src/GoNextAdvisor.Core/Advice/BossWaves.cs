using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>When bosses come and how much health they have. The rules are from the game's code, build 27672196.</summary>
internal static class BossWaves
{
    private const double First = 180, Second = 420, SuperBoss = 600, Every = 180;
    // Worked out from the health bars of seven bosses in two runs on the first map, all to within 0.2%. The King is the
    // tougher regular boss, the Anvil Titan has 350. The game's files say 50 less for each, and why isn't known.
    private const double King = 410, Golem = 570;
    private static readonly double[] MapHealth = [0.7, 11.9, 185.94, 2707.25];
    // On later maps the health clock starts at this many seconds.
    private static readonly double[] ClockFloor = [0, 326, 430, 517];

    /// <summary>When the next wave comes, in seconds on the map's clock.</summary>
    public static double Next(double clock) => clock < First ? First : clock < Second ? Second : clock < SuperBoss ? SuperBoss
        : SuperBoss + Every * (Math.Floor((clock - SuperBoss) / Every) + 1);

    /// <summary>The health of a whole wave, if every regular boss is the tougher one. From 10:00 on, one boss is the superboss.</summary>
    public static double WaveHealth(int map, double clock, double difficulty, int bosses) =>
        bosses * Health(map, clock, difficulty) + (clock < SuperBoss ? 0 : Health(map, clock, difficulty, Golem) - Health(map, clock, difficulty));

    /// <summary>The health of one boss that comes at this time.</summary>
    /// <param name="difficulty">0.08 for +8%.</param>
    public static double Health(int map, double clock, double difficulty, double boss = King)
    {
        var m = Math.Clamp(map, 1, MapHealth.Length) - 1;
        var early = clock < SuperBoss;
        var bossBonus = m == 0 ? 1.2857 * (early ? 1.25 : 1) : 2.55;
        return boss * MapHealth[m] * bossBonus * Growth(m, clock) * (1 + 6 * difficulty);
    }

    private static double Growth(int m, double clock)
    {
        var t = clock < SuperBoss ? ClockFloor[m] + (SuperBoss - ClockFloor[m]) / SuperBoss * clock : clock;
        var grown = 1 + 149 * Math.Pow(Math.Min(1, t / 1800), 1.796);
        return clock <= SuperBoss ? grown : grown * Math.Pow(1 + Math.Min(1 + 0.3 * m, 1.6), (clock - SuperBoss) / 60);
    }

    /// <summary>
    /// How much more damage a player does with each minute: between the lower quarter and the middle
    /// of 397 runs on the public leaderboard (tools/run_pace.py), so that the answer leans to the careful side.
    /// </summary>
    public static double DamageGrowth(int map, double clock) => map > 1 ? 1.3 : clock < First ? 2.8 : clock < 360 ? 1.7 : 1.5;
}

/// <summary>Works out the damage per second from one read to the next. It starts again on each map, because the monsters and the clock start again there.</summary>
internal sealed class DamageRate
{
    // Long enough to even out the calm moments, short enough to notice a new weapon.
    private const double Window = 60, Enough = 20;

    private readonly Queue<(double Time, double Damage)> _reads = new();
    private (int Run, int Map, double Clock, double Damage)? _last;
    private double _time;

    /// <summary>The rate now. Until there are enough reads it is the average since the start of the run, which is lower.</summary>
    public (double? PerSecond, bool Measured) Add(Snapshot run, IReadOnlyList<double> runMinutes)
    {
        // The damage of the weapons is most of the total.
        var total = run.TotalDamage ?? run.Weapons.Sum(w => w.Damage);
        if (run.MapSeconds is not { } clock) return (null, false);
        if (_last is not { } last || last.Run != run.RunId || last.Map != run.MapNumber || total < last.Damage || clock < last.Clock) _reads.Clear();
        else _time += clock - last.Clock;
        _last = (run.RunId, run.MapNumber, clock, total);

        // The clock stands still while the game shows a choice.
        if (_reads.Count == 0 || _time > _reads.Last().Time) _reads.Enqueue((_time, total));
        while (_reads.Count > 2 && _time - _reads.ElementAt(1).Time >= Window) _reads.Dequeue();

        var from = _reads.Peek();
        if (_time - from.Time >= Enough) return ((total - from.Damage) / (_time - from.Time), true);
        var minutes = new RunPace(run, runMinutes).Now;
        return minutes > 0.5 ? (total / (minutes * 60), false) : (null, false);
    }
}
