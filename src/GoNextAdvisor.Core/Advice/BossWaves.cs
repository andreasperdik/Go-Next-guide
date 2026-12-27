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

    /// <summary>
    /// The hourglass shrine puts the clock 60 seconds ahead at once, from the game's code. Reads come several times a second,
    /// so a step this long was not played, whether the hourglass or a break in reading made it.
    /// </summary>
    public static bool Skipped(double from, double to) => to - from >= 30;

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

/// <summary>
/// Measures how fast the player's last boss fight went. The game counts only the health that a hit really takes away,
/// so against weak monsters, as at the start of a map, the damage per second is far below what the player can do.
/// Bosses have enough health to show it, and the player keeps that strength on the next map.
/// </summary>
internal sealed class BossFights
{
    private const double LongEnough = 10;

    private readonly Dictionary<(string Name, double MaxHealth), int> _seen = [];
    // The health of each bar at the last read, and what bosses still had when their bar went away too early for a kill.
    private Dictionary<(string Name, double MaxHealth), List<double>> _bars = [];
    private readonly Dictionary<(string Name, double MaxHealth), double> _escaped = [];
    private (int Run, int Map, double Clock)? _start;
    // What the bosses had lost before the first read, what they have left, and when that was read.
    private double _before, _left, _until;
    // The total damage, the map and the clock at the last read, and how much stronger the player should be since the last fight.
    private double? _total;
    private (int Run, int Map, double Clock)? _read;
    private double _growth = 1;
    // How much stronger a powerup made the player at the last read, and the seconds that the fight would have taken
    // longer without it, less the time that the hourglass skipped.
    private double _boost = 1, _extra;
    private (int Run, int Map, double PerSecond)? _last;

    public void Add(Snapshot run)
    {
        if (_last is { } l && l.Run != run.RunId) _last = null;
        if (run.MapSeconds is not { } clock) return;
        // A powerup such as Rage lasts seconds and may not be there for the next bosses.
        var boost = Boosts.DamageTimes(run);
        if (_start is { } f && f.Run == run.RunId && f.Map == run.MapNumber && _read is { } b4 && clock > b4.Clock)
            _extra += (clock - b4.Clock) * (BossWaves.Skipped(b4.Clock, clock) ? -1 : Math.Max(boost, _boost) - 1);
        _boost = boost;
        // A skipped minute still counts here, because the hourglass pays out its XP and gold.
        // The player keeps getting stronger on the next map, but the time between two maps doesn't count.
        if (_read is { } r && r.Run == run.RunId && r.Map == run.MapNumber && clock > r.Clock)
            _growth *= Math.Pow(BossWaves.DamageGrowth(run.MapNumber, clock), (clock - r.Clock) / 60);
        _read = (run.RunId, run.MapNumber, clock);
        // A boss often dies between two reads, some of them with nearly full health at the first one.
        // Then the total damage has gone up by at least what the boss still had.
        var dealt = run.TotalDamage - _total ?? 0;
        _total = run.TotalDamage;
        // A new map has no bars to read until its first bosses.
        if (run.Bosses is not { } bosses) return;
        // Leaving the map ends a fight without a win.
        if (_start is { } s && (s.Run != run.RunId || s.Map != run.MapNumber || clock < s.Clock)) Forget();
        if (bosses.Count > 0)
        {
            if (_start is null) (_start, _before) = ((run.RunId, run.MapNumber, clock), bosses.Sum(b => b.MaxHealth - b.Health));
            (_left, _until) = (bosses.Sum(b => b.Health), clock);
            var bars = bosses.GroupBy(b => (b.Name, b.MaxHealth)).ToDictionary(g => g.Key, g => g.Select(b => b.Health).Order().ToList());
            foreach (var (kind, health) in bars)
            {
                _seen[kind] = Math.Max(_seen.GetValueOrDefault(kind), health.Count);
                // It came back.
                if (health.Count > (_bars.GetValueOrDefault(kind)?.Count ?? 0)) _escaped.Remove(kind);
            }
            // While others are left, a bar that goes away is a kill if the damage covers it, or if its boss had lost half its health.
            // Else the boss is taken to be too far off.
            var gone = _bars.ToDictionary(b => b.Key, b => b.Value.Take(b.Value.Count - (bars.GetValueOrDefault(b.Key)?.Count ?? 0)).ToList());
            if (dealt < gone.Values.Sum(g => g.Sum()))
                foreach (var (kind, health) in gone)
                    if (health.Where(h => h > kind.MaxHealth / 2).Sum() is > 0 and var kept) _escaped[kind] = _escaped.GetValueOrDefault(kind) + kept;
            _bars = bars;
        }
        else if (_start is { } start)
        {
            // Without damage that covers it, only what was seen counts. A bar can also go away because its boss is too far off.
            if (dealt >= _left) (_left, _until) = (0, clock);
            var done = _seen.Sum(b => b.Key.MaxHealth * b.Value) - _before - _left - _escaped.Values.Sum();
            // Leaving the map also takes the bars away. A few seconds that leave the bosses most of their health are only a burst.
            var time = _until - start.Clock;
            var enough = Math.Min(time, time + _extra) >= LongEnough || done >= _seen.Sum(b => b.Key.MaxHealth * b.Value) / 2;
            if (done > 0 && time + _extra > 0 && enough) (_last, _growth) = ((run.RunId, run.MapNumber, done / (time + _extra)), Math.Pow(BossWaves.DamageGrowth(run.MapNumber, clock), (clock - _until) / 60));
            Forget();
        }
    }

    /// <summary>The damage per second against bosses to expect at this time of the map, or null before the first fight of the run.</summary>
    /// <param name="here">The fight was on this map.</param>
    public double? Expected(int map, double at, out bool here)
    {
        here = _last?.Map == map;
        if (_last is not { } last || _read is not { } now) return null;
        return last.PerSecond * _growth * Math.Pow(BossWaves.DamageGrowth(map, now.Clock), Math.Max(0, at - now.Clock) / 60);
    }

    private void Forget()
    {
        _start = null;
        _extra = 0;
        _seen.Clear();
        _bars = [];
        _escaped.Clear();
    }
}

/// <summary>Works out the damage per second from one read to the next. It starts again on each map, because the monsters and the clock start again there.</summary>
internal sealed class DamageRate
{
    // Long enough to even out the calm moments, short enough to notice a new weapon.
    private const double Window = 60, Enough = 20;

    private readonly Queue<(double Time, double Damage)> _reads = new();
    private (int Run, int Map, double Clock, double Damage)? _last;
    private double _time, _skipped;
    private bool _boosted;

    /// <summary>The rate now, or null until there are enough reads on this map.</summary>
    public double? Add(Snapshot run)
    {
        // The damage of the weapons is most of the total.
        var total = run.TotalDamage ?? run.Weapons.Sum(w => w.Damage);
        if (run.MapSeconds is not { } clock) return null;
        var boosted = Boosts.DamageTimes(run) > 1;
        if (_last is not { } last || last.Run != run.RunId || last.Map != run.MapNumber || total < last.Damage || clock < last.Clock) _reads.Clear();
        // A powerup such as Rage lasts seconds, so what the player does in them isn't lasting strength.
        else if (boosted || _boosted || BossWaves.Skipped(last.Clock, clock)) _skipped += total - last.Damage;
        else _time += clock - last.Clock;
        _boosted = boosted;
        _last = (run.RunId, run.MapNumber, clock, total);

        // The clock stands still while the game shows a choice.
        if (_reads.Count == 0 || _time > _reads.Last().Time) _reads.Enqueue((_time, total - _skipped));
        while (_reads.Count > 2 && _time - _reads.ElementAt(1).Time >= Window) _reads.Dequeue();

        var from = _reads.Peek();
        return _time - from.Time >= Enough ? (total - _skipped - from.Damage) / (_time - from.Time) : null;
    }
}
