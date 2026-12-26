namespace GoNextAdvisor.Core.Advice;

/// <param name="Runs">Strong runs that held it, out of <paramref name="Of"/>.</param>
public sealed record TopCount(string Name, int Runs, int Of);
public sealed record TopItem(string Name, double ShareOfCopies, int Runs);
public sealed record TopDamage(string Name, double Share);
/// <summary>An item that strong runs hold far more often than other long runs. Both are shares from 0 to 1.</summary>
public sealed record TopMark(string Name, double Strong, double Others);
public sealed record TopRun(int Kills, int Minutes, IReadOnlyDictionary<string, int> Weapons);

/// <summary>What strong runs held at their end. It shows what good players choose, not what makes a run strong. The lists are null when Runs is 0.</summary>
public sealed record TopHoldings(int Runs, IReadOnlyList<TopCount> Weapons, IReadOnlyDictionary<string, int> WeaponsHeld, IReadOnlyList<TopItem> MostCopied,
    IReadOnlyList<TopDamage> DamageShare, IReadOnlyList<TopRun>? BestRuns = null, bool EnoughRuns = false, IReadOnlyList<TopCount>? Astronomy = null, IReadOnlyList<TopMark>? ItemsThatSetThemApart = null);

/// <summary>Read from the public leaderboard by tools/leaderboard_builds.py. It holds no player names.</summary>
public sealed record Leaderboard(string Read, string Board, string StrongRun, TopHoldings Overall, IReadOnlyDictionary<string, TopHoldings> Characters)
{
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
