using Avalonia.Media;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App;

/// <summary>One thing to do next, at the top of the page.</summary>
public sealed record NextRow(string Label, string Name, string Why, IBrush Colour, bool IsWeapon = false);
/// <param name="Icon">The item, weapon or stat to show, or empty.</param>
public sealed record ProblemRow(string Icon, bool IsWeapon, string Title, string Text)
{
    public bool HasIcon => Icon != "";
}
/// <summary>A part of the closest written build.</summary>
public sealed record TargetPart(string Name, bool IsWeapon, bool Missing, IBrush Colour, string Tip);
public sealed record RaiseRow(string Place, string Name, string Now, string Worth, string Why)
{
    public bool HasWhy => Why != "";
}
/// <param name="Held">For example "You hold 2", or empty.</param>
public sealed record LookForRow(string Place, string Name, IBrush Colour, string Why, string Held, string Description)
{
    public bool HasHeld => Held != "";
}

/// <summary>Everything the build page says about one build. It is made new when the build or its stats change.</summary>
public sealed record OverviewModel(IReadOnlyList<NextRow> Next, IReadOnlyList<RaiseRow> Raise, string Leave, IReadOnlyList<LookForRow> LookFor, IReadOnlyList<ProblemRow> Problems,
    string TargetName, string TargetProgress, string TargetSource, IReadOnlyList<TargetPart> Parts)
{
    public static OverviewModel Empty { get; } = new([], [], "", [], [], "", "", "", []);

    public bool HasLeave => Leave != "";
    public bool HasLookFor => LookFor.Count > 0;
    public bool HasProblems => Problems.Count > 0;
    public string TargetTitle => $"Closest build: {TargetName}";
    public bool HasTarget => TargetName != "";

    /// <param name="live">False for a plan, whose stats are not known.</param>
    /// <param name="targetSource">What the written build rests on.</param>
    public static OverviewModel Of(BuildReview review, Snapshot run, bool live, string targetSource, Func<Thing, IBrush> colour, IBrush bad)
    {
        string Now(Stat s) => live ? $"now {s.Format(run.Shown.GetValueOrDefault(s.Key, run.Stats[s.Key]))}" : "";
        IBrush ColourOf(RankedPick pick) => colour(new Thing { Key = pick.Name, Name = pick.Name, Kind = ThingKind.Item, Tier = pick.Tier });
        TargetPart Part(Thing t, bool missing) => new(t.Name, t.Kind == ThingKind.Weapon, missing, missing ? colour(t) : Brushes.Gray,
            string.Join("\n\n", new[] { missing ? $"{t.Name}, missing" : $"{t.Name}, you have it", review.Target?.Why?.GetValueOrDefault(t.Name), t.Description }.Where(x => !string.IsNullOrEmpty(x))));
        string IconOf(Thing? t) => t is { Kind: ThingKind.Item or ThingKind.Weapon } ? t.Name : "";

        var problems = review.Idle.Select(i => new ProblemRow(IconOf(i.Thing), i.Thing.Kind == ThingKind.Weapon, i.Thing.Name,
                $"Does nothing yet. It needs {string.Join(" and ", i.Needs)}." + (i.Fix is null ? "" : $" {i.Fix.Name} would switch it on.")))
            .Concat(review.Conflicts.Select(c => new ProblemRow(IconOf(c.A), c.A.Kind == ThingKind.Weapon, $"{c.A.Name} and {c.B.Name}", c.Explanation)))
            .Concat(review.Gaps.Select(g => new ProblemRow(IconOf(g.Fix), false, g.Title, g.Fix is null ? g.Text : $"{g.Text} {g.Fix.Name} would help."))).ToList();

        var next = new List<NextRow>();
        if (review.Raise.FirstOrDefault() is { } stat) next.Add(new("Raise first", stat.Stat.Name, stat.Worth, Brushes.White));
        // Belonging to a written build is the weakest reason, because those builds are not proven.
        if (review.Items.FirstOrDefault() is { } item) next.Add(new("Look for", item.Name, item.Reasons.FirstOrDefault(r => !r.StartsWith("It is part of", StringComparison.Ordinal)) ?? item.Reasons[0], ColourOf(item)));
        if (review.Weapon is { } weapon) next.Add(new(weapon.IsNew ? "Get a second weapon" : "Level first", weapon.Name, weapon.Why, Brushes.White, true));
        if (problems.FirstOrDefault() is { } problem) next.Add(new("Fix", problem.Title, problem.Text, bad, problem.IsWeapon));

        return new OverviewModel(next,
            review.Raise.Select((r, i) => new RaiseRow($"{i + 1}", r.Stat.Name, Now(r.Stat), r.Worth, r.Why)).ToList(),
            review.LeaveStats.Count == 0 ? "" : $"Worth least to this build now: {string.Join(", ", review.LeaveStats.Select(InSentence))}.",
            review.Items.Select((p, i) => new LookForRow($"{i + 1}", p.Name, ColourOf(p), string.Join(" ", p.Reasons.Take(2)),
                run.Items.FirstOrDefault(h => h.Name == p.Name)?.Count is { } count ? $"You hold {count}" : "", p.Description)).ToList(),
            problems, review.Target?.Name ?? "", review.Target is null ? "" : review.Progress.Need.Count == 0 ? "You have every part." : $"You have {review.Progress.Have.Count} of {review.TargetParts.Count} parts. Missing: {string.Join(", ", review.Progress.Need.Select(t => t.Name))}.", targetSource,
            [.. review.Progress.Need.Select(t => Part(t, true)), .. review.Progress.Have.Select(t => Part(t, false))]);
    }

    private static string InSentence(string stat) => stat.StartsWith("HP", StringComparison.Ordinal) || stat.StartsWith("XP", StringComparison.Ordinal) ? stat : stat.ToLowerInvariant();
}
