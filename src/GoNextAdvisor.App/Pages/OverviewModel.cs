using Avalonia.Media;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App;

/// <summary>One thing to do next, at the top of the page.</summary>
public sealed record NextRow(string Label, string Name, string Why, IBrush Colour);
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
public sealed record OverviewModel(IReadOnlyList<NextRow> Next, IReadOnlyList<RaiseRow> Raise, string Leave, IReadOnlyList<LookForRow> LookFor, IReadOnlyList<NoteRow> Problems,
    string TargetName, string TargetProgress, string TargetSource, IReadOnlyList<PartRow> Missing, IReadOnlyList<PartRow> Have)
{
    public static OverviewModel Empty { get; } = new([], [], "", [], [], "", "", "", [], []);

    public bool HasLeave => Leave != "";
    public bool HasLookFor => LookFor.Count > 0;
    public bool HasProblems => Problems.Count > 0;
    public bool HasTarget => TargetName != "";
    public bool HasMissing => Missing.Count > 0;
    public bool HasHave => Have.Count > 0;

    /// <param name="live">False for a plan, whose stats are not known.</param>
    /// <param name="targetSource">What the written build rests on.</param>
    public static OverviewModel Of(BuildReview review, Snapshot run, bool live, string targetSource, Func<Thing, IBrush> colour, IBrush bad)
    {
        string Now(Stat s) => live ? $"now {s.Format(run.Shown.GetValueOrDefault(s.Key, run.Stats[s.Key]))}" : "";
        IBrush ColourOf(RankedPick pick) => colour(new Thing { Key = pick.Name, Name = pick.Name, Kind = ThingKind.Item, Tier = pick.Tier });
        PartRow Part(Thing t, bool held) => new(t.Name, colour(t), review.Target?.Why?.GetValueOrDefault(t.Name) is { } why ? $"{why}\n\n{t.Description}" : t.Description, held);

        var problems = review.Idle.Select(i => new NoteRow($"{i.Thing.Name} does nothing yet",
                $"It needs {string.Join(" and ", i.Needs)}." + (i.Fix is null ? "" : $" {i.Fix.Name} would switch it on."), bad))
            .Concat(review.Conflicts.Select(c => new NoteRow($"{c.A.Name} and {c.B.Name}", c.Explanation, bad)))
            .Concat(review.Gaps.Select(g => new NoteRow(g.Title, g.Fix is null ? g.Text : $"{g.Text} {g.Fix.Name} would help.", bad))).ToList();

        var next = new List<NextRow>();
        if (review.Raise.FirstOrDefault() is { } stat) next.Add(new("Raise first", stat.Stat.Name, stat.Worth, Brushes.White));
        if (review.Items.FirstOrDefault() is { } item) next.Add(new("Look for", item.Name, item.Reasons[0], ColourOf(item)));
        if (review.Weapon is { } weapon) next.Add(new(weapon.IsNew ? "Get a second weapon" : "Level first", weapon.Name, weapon.Why, Brushes.White));
        if (problems.FirstOrDefault() is { } problem) next.Add(new("Fix", problem.Title, problem.Text, bad));

        return new OverviewModel(next,
            review.Raise.Select((r, i) => new RaiseRow($"{i + 1}", r.Stat.Name, Now(r.Stat), r.Worth, r.Why)).ToList(),
            review.LeaveStats.Count == 0 ? "" : $"Worth least to this build now: {string.Join(", ", review.LeaveStats).ToLowerInvariant()}.",
            review.Items.Select((p, i) => new LookForRow($"{i + 1}", p.Name, ColourOf(p), string.Join(" ", p.Reasons.Take(2)),
                run.Items.FirstOrDefault(h => h.Name == p.Name)?.Count is { } count ? $"You hold {count}" : "", p.Description)).ToList(),
            problems, review.Target?.Name ?? "", review.Target is null ? "" : $"You have {review.Progress.Have.Count} of {review.TargetParts.Count} parts.", targetSource,
            review.Progress.Need.Select(t => Part(t, false)).ToList(), review.Progress.Have.Select(t => Part(t, true)).ToList());
    }
}
