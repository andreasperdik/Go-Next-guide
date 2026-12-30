namespace GoNextAdvisor.Core.Advice;

/// <param name="Runs">Strong runs that held it, out of <paramref name="Of"/>.</param>
public sealed record TopCount(string Name, int Runs, int Of);
public sealed record TopItem(string Name, double ShareOfCopies, int Runs);
public sealed record TopDamage(string Name, double Share);
/// <summary>An item that strong runs hold far more often than other long runs. Both are shares from 0 to 1.</summary>
public sealed record TopMark(string Name, double Strong, double Others);
/// <summary>One player's run, as it ended. Weapons carry their level, items their number of copies.</summary>
public sealed record TopRun(int Kills, int Minutes, IReadOnlyDictionary<string, int> Weapons, IReadOnlyDictionary<string, int>? Items = null, IReadOnlyList<string>? Astronomy = null,
    IReadOnlyList<RunMap>? Maps = null);

/// <summary>What a run held when it finished a map, and at which minute that was. Weapons carry their level, items their copies.</summary>
public sealed record RunMap(int Minutes, IReadOnlyDictionary<string, int> Weapons, IReadOnlyDictionary<string, int> Items);

/// <summary>What strong runs held at their end. It shows what good players choose, not what makes a run strong. The lists are null when Runs is 0.</summary>
public sealed record TopHoldings(int Runs, IReadOnlyList<TopCount> Weapons, IReadOnlyDictionary<string, int> WeaponsHeld, IReadOnlyList<TopItem> MostCopied,
    IReadOnlyList<TopDamage> DamageShare, IReadOnlyList<TopRun>? BestRuns = null, bool EnoughRuns = false, IReadOnlyList<TopCount>? Astronomy = null, IReadOnlyList<TopMark>? ItemsThatSetThemApart = null);

/// <summary>Strong runs of one character, and how many of them held each weapon.</summary>
public sealed record HeldByCharacter(int Strong, IReadOnlyDictionary<string, int> Weapons);

/// <summary>
/// How many strong runs held each weapon and item at their end, and how many other runs of 25 minutes or more did.
/// Made by tools/held_in_runs.py. Holding something is not proof that it helped.
/// </summary>
public sealed record HeldInRuns(int Strong, int Others, IReadOnlyDictionary<string, int[]> Weapons, IReadOnlyDictionary<string, int[]> Items,
    IReadOnlyDictionary<string, HeldByCharacter> Characters, IReadOnlyDictionary<string, int[]> LongRunsByWeapons)
{
    // A character with few strong runs leans on all strong runs, as if there were this many more of them.
    private const double BorrowedRuns = 8;

    /// <summary>The share of strong runs that held this weapon, from 0 to 1.</summary>
    public double WeaponShare(string? character, string weapon)
    {
        var all = (double)(Weapons.GetValueOrDefault(weapon)?[0] ?? 0) / Strong;
        return character is null || Characters.GetValueOrDefault(character) is not { } own ? all
            : (own.Weapons.GetValueOrDefault(weapon) + BorrowedRuns * all) / (own.Strong + BorrowedRuns);
    }

    /// <summary>How much more often strong runs held this item than other long runs did, from -1 (half as often) to 1 (twice as often).</summary>
    public double ItemLift(string item) => Items.GetValueOrDefault(item) is { } n
        ? Math.Clamp(Math.Log2(((double)n[0] / Strong + 0.02) / ((double)n[1] / Others + 0.02)), -1, 1) : 0;
}

/// <summary>Read from the public leaderboard by tools/leaderboard_builds.py. It holds no player names.</summary>
public sealed record Leaderboard(string Read, string Board, string StrongRun, TopHoldings Overall, IReadOnlyDictionary<string, TopHoldings> Characters)
{
    /// <summary>When the best runs were read, if that was later than the rest.</summary>
    public string? BestRead { get; init; }
    // A character with few runs leans on what all strong runs hold, as if there were this many more of them.
    private const double BorrowedRuns = 8;

    /// <summary>The share of strong runs that hold this weapon, for one character. 0 to 1.</summary>
    public double WeaponShare(string character, string weapon)
    {
        var all = Overall.Weapons.FirstOrDefault(w => w.Name == weapon) is { } o ? (double)o.Runs / o.Of : 0;
        if (Characters.GetValueOrDefault(character) is not { Runs: > 0 } own) return all;
        return ((own.Weapons.FirstOrDefault(w => w.Name == weapon)?.Runs ?? 0) + BorrowedRuns * all) / (own.Runs + BorrowedRuns);
    }
}
