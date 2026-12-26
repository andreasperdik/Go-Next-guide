using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>When bosses come and how much health they have. The rules are from the game's code, build 27672196.</summary>
internal static class BossWaves
{
    private const double First = 180, Second = 420, SuperBoss = 600, Every = 180;
    // At these times on a map's clock all monsters get twice the health, and the health starts to double each minute once more.
    private const double Eclipse = 660, EndOfWorld = 900;
    // The King is the tougher regular boss, the Anvil Titan has 350. Both are worked out from health bars in two runs on the
    // first map. The game's files say 50 less, and why isn't known. The Golem, the first map's superboss, fits the files.
    private const double King = 410, Golem = 520;
    private static readonly double[] MapHealth = [0.7, 11.9, 185.94, 2707.25];
    // On later maps the health clock starts at this many seconds.
    private static readonly double[] ClockFloor = [0, 326, 430, 517];

    /// <summary>When the next wave comes, in seconds on the map's clock.</summary>
    public static double Next(double clock) => clock < First ? First : clock < Second ? Second : clock < SuperBoss ? SuperBoss
        : SuperBoss + Every * (Math.Floor((clock - SuperBoss) / Every) + 1);

    /// <summary>The health of a whole wave, if every regular boss is the tougher one. From 10:00 on, one boss is the superboss.</summary>
    public static double WaveHealth(int map, double clock, double difficulty, int bosses) =>
        bosses * Health(map, clock, difficulty) + (clock < SuperBoss ? 0 : SuperBossHealth(map, clock, difficulty) - Health(map, clock, difficulty));

    public static double SuperBossHealth(int map, double clock, double difficulty) => (map <= 1 ? 1.1 : 0.941177) * Health(map, clock, difficulty, Golem);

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
        // The slow growth stops at 10:00. From then on the game takes the middle between it and one that multiplies each minute.
        var t = Math.Min(SuperBoss, ClockFloor[m] + (SuperBoss - ClockFloor[m]) / SuperBoss * clock);
        var grown = 1 + 149 * Math.Pow(t / 1800, 1.796);
        var fast = Math.Pow(1 + Math.Min(1 + 0.3 * m, 1.6), Math.Max(0, clock - SuperBoss) / 60) * Math.Pow(2, Math.Max(0, clock - EndOfWorld) / 60);
        return grown * (1 + fast) / 2 * (clock >= Eclipse ? 2 : 1);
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
