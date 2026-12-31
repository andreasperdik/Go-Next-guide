using Avalonia.Media;
using GoNextAdvisor.Core.Advice;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App;

/// <summary>One thing to do next, at the top of the page.</summary>
public sealed record NextRow(string Label, string Name, string Why, IBrush Colour, bool IsWeapon = false)
{
    /// <summary>What to draw next to the name. By default that is the thing itself.</summary>
    public IReadOnlyList<IconRow> Icons { get; init; } = [new(Name, IsWeapon)];
}
public sealed record ProblemRow(string Title, string Text, IReadOnlyList<IconRow> Icons);
/// <summary>A part of the build that the player chose.</summary>
public sealed record TargetPart(string Name, bool IsWeapon, bool Missing, IBrush Colour, string Tip);
public sealed record RaiseRow(string Place, string Name, string Now, string Worth, string Why)
{
    public bool HasWhy => Why != "";
}
/// <param name="Held">For example "You hold 2" or "You try it out", or empty.</param>
public sealed record LookForRow(string Place, string Name, IBrush Colour, string Why, string Held, string Description)
{
    public bool HasHeld => Held != "";
}

/// <summary>What a copied run held at the end of one map.</summary>
/// <param name="Short">What the player still needs for this map, or empty.</param>
public sealed record StageRow(string Title, string Weapons, IReadOnlyList<HeldRow> Items, string More, string Short)
{
    /// <summary>How many items are drawn. The rest had the fewest copies.</summary>
    private const int Drawn = 14;
    public bool HasShort => Short != "";
    public bool HasMore => More != "";

    /// <param name="current">The map that the run is on, or 0 before a run.</param>
    public static IReadOnlyList<StageRow> Of(IReadOnlyList<RunMap>? maps, Func<string, string> describe, int current = 0, Snapshot? run = null, bool pace = false) =>
        maps?.Select((map, i) =>
        {
            var items = map.Items.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();
            var missing = run is null || i + 1 != current ? [] : map.Weapons.Select(w => (w.Key, Want: w.Value, Have: run.Weapons.FirstOrDefault(h => h.Name == w.Key)?.Level ?? 0))
                .Concat(items.Take(Drawn).Select(x => (x.Key, Want: x.Value, Have: run.Items.FirstOrDefault(h => h.Name == x.Key)?.Count ?? 0)))
                .Where(x => x.Have < x.Want).Select(x => $"{x.Key} {x.Have} of {x.Want}").ToList();
            return new StageRow(
                $"{(pace ? $"Map {i + 1}, by minute {map.Minutes}" : $"End of map {i + 1}, minute {map.Minutes}")}{(i + 1 == current ? " (your map)" : "")}",
                string.Join(", ", map.Weapons.Select(w => $"{w.Key} level {w.Value}")),
                items.Take(Drawn).Select(x => new HeldRow(x.Key, $"{x.Value}", $"{x.Key} x{x.Value}\n\n{describe(x.Key)}".TrimEnd(), x.Value > 1)).ToList(),
                items.Count > Drawn ? $"And {items.Count - Drawn} more items with fewer copies." : "",
                missing.Count > 0 ? $"{(pace ? "Behind the pace" : "Still short on this map")}: {string.Join(", ", missing)}." : "");
        }).ToList() ?? [];
}

/// <summary>What to do in one part of the run.</summary>
public sealed record PlanRow(string Title, string Text)
{
    /// <param name="current">The map that the run is on, or 0 before a run.</param>
    public static IReadOnlyList<PlanRow> Of(PlayPlan? plan, int current = 0) => plan is null ? [] :
        new (int Map, string Title, string Text)[] { (0, "Early", plan.Early), (1, "Map 1", plan.Map1), (2, "Map 2", plan.Map2), (3, "Map 3", plan.Map3) }
            .Where(p => p.Text != "").Select(p => new PlanRow(p.Map > 0 && p.Map == current ? $"{p.Title} (your map)" : p.Title, p.Text)).ToList();
}

/// <summary>Everything the build page says about one build. It is made new when the build or its stats change.</summary>
public sealed record OverviewModel(IReadOnlyList<NextRow> Next, IReadOnlyList<RaiseRow> Raise, string Leave, IReadOnlyList<LookForRow> LookFor, IReadOnlyList<ProblemRow> Problems,
    string TargetName, string TargetProgress, string TargetSource, IReadOnlyList<TargetPart> Parts)
{
    /// <summary>The copied run map by map. Empty for any other build.</summary>
    public IReadOnlyList<StageRow> Stages { get; init; } = [];
    public bool HasStages => Stages.Count > 0;
    public IReadOnlyList<PlanRow> Plan { get; init; } = [];
    public IReadOnlyList<StageRow> Pace { get; init; } = [];
    public bool HasPlan => Plan.Count > 0 || Pace.Count > 0;
    /// <summary>The part of the plan for where the run is now, shown with the build. The rest is further down.</summary>
    public string PlanNow => (Plan.FirstOrDefault(p => p.Title.EndsWith("(your map)", StringComparison.Ordinal)) ?? Plan.FirstOrDefault()) is { } row
        ? $"{row.Title.Replace(" (your map)", "")}: {row.Text}" : "";
    public bool HasPlanNow => PlanNow != "";
    public static OverviewModel Empty { get; } = new([], [], "", [], [], "", "", "", []);

    public bool HasLeave => Leave != "";
    public bool HasLookFor => LookFor.Count > 0;
    public bool HasProblems => Problems.Count > 0;
    public string TargetTitle => $"Your build: {TargetName}";
    public bool HasTarget => TargetName != "";

    /// <param name="live">False before a run, when the stats are not known.</param>
    /// <param name="targetSource">How to play it.</param>
    public static OverviewModel Of(BuildReview review, Snapshot run, bool live, string targetSource, Func<Thing, IBrush> colour, IBrush bad, Func<string, string>? describe = null)
    {
        string Now(Stat s) => live ? $"now {s.Format(run.Shown.GetValueOrDefault(s.Key, run.Stats[s.Key]))}" : "";
        IBrush ColourOf(RankedPick pick) => colour(new Thing { Key = pick.Name, Name = pick.Name, Kind = ThingKind.Item, Tier = pick.Tier });
        TargetPart Part(Thing t, bool missing) => new(t.Name, t.Kind == ThingKind.Weapon, missing, missing ? colour(t) : Brushes.Gray,
            string.Join("\n\n", new[] { missing ? $"{t.Name}, missing" : live ? $"{t.Name}, you have it" : $"{t.Name}, your first weapon", review.Target?.Why?.GetValueOrDefault(t.Name), t.Description }.Where(x => !string.IsNullOrEmpty(x))));

        // A weapon and its variant are two weapons, and which one a run has is chosen before it. So the other one can't come up now.
        string? InPlaceOf(Thing part) => part.Kind != ThingKind.Weapon || run.Weapons.Any(w => w.Name == part.Name) ? null
            : run.Weapons.FirstOrDefault(w => w.Type == (part.VariantOf ?? part.Key) || w.Type == part.Key)?.Name;

        // With every weapon slot taken, a weapon that is still missing has no place in this run.
        bool NoRoom(Thing part) => part.Kind == ThingKind.Weapon && review.SlotsFull && InPlaceOf(part) is null;

        var problems = review.Idle.Select(i => new ProblemRow(i.Thing.Name,
                $"Does nothing yet. It needs {string.Join(" and ", i.Needs)}." + (i.Fix is null ? "" : $" {i.Fix.Name} would switch it on."), IconRow.Of([i.Thing])))
            .Concat(review.Conflicts.Select(c => new ProblemRow($"{c.A.Name} and {c.B.Name}", c.Explanation, IconRow.Of([c.A, c.B]))))
            .Concat(review.Gaps.Select(g => new ProblemRow(g.Title, g.Fix is null ? g.Text : $"{g.Text} {g.Fix.Name} would help.", g.Fix is null ? [] : IconRow.Of([g.Fix])))).ToList();

        var next = new List<NextRow>();
        if (review.Raise.FirstOrDefault() is { } stat) next.Add(new("Raise first", stat.Stat.Name, stat.Worth, Brushes.White));
        if (review.Items.FirstOrDefault() is { } item) next.Add(new("Look for", item.Name, item.Reasons[0], ColourOf(item)));
        if (review.Weapon is { } weapon) next.Add(new(weapon.IsNew ? run.Weapons.Count == 1 ? "Get a second weapon" : "Get this weapon" : "Level first", weapon.Name, weapon.Why, Brushes.White, true));
        if (problems.FirstOrDefault() is { } problem) next.Add(new("Fix", problem.Title, problem.Text, bad) { Icons = problem.Icons });

        return new OverviewModel(next,
            review.Raise.Select((r, i) => new RaiseRow($"{i + 1}", r.Stat.Name, Now(r.Stat), r.Worth, r.Why)).ToList(),
            review.LeaveStats.Count == 0 ? "" : $"Worth least to this build now: {string.Join(", ", review.LeaveStats.Select(InSentence))}.",
            review.Items.Select((p, i) => new LookForRow($"{i + 1}", p.Name, ColourOf(p), string.Join(" ", p.Reasons.Take(2)),
                run.Items.FirstOrDefault(h => h.Name == p.Name)?.Count is { } count ? live ? $"You hold {count}" : "You try it out" : "", p.Description)).ToList(),
            problems, review.Target?.Name ?? "", review.Target is null ? "" : ProgressText(), targetSource,
            [.. review.Progress.Need.Where(t => InPlaceOf(t) is null && !NoRoom(t)).Select(t => Part(t, true)), .. review.Progress.Have.Select(t => Part(t, false))])
        {
            Stages = StageRow.Of(review.Target?.Maps, describe ?? (_ => ""), live ? run.MapNumber : 0, live ? run : null),
            Plan = PlanRow.Of(review.Target?.Plan, live ? run.MapNumber : 0),
            // A copied run has its own maps, which say more than a pace.
            Pace = review.Target?.Maps is { Count: > 0 } ? [] : StageRow.Of(review.Target?.Goals, describe ?? (_ => ""), live ? run.MapNumber : 0, live ? run : null, pace: true),
        };

        string ProgressText()
        {
            if (!live) return $"You start with {string.Join(" and ", run.Weapons.Select(w => w.Name))}. Look for {string.Join(", ", review.Progress.Need.Select(t => t.Name))}.";
            var missing = review.Progress.Need.Where(t => InPlaceOf(t) is null && !NoRoom(t)).Select(t => t.Name).ToList();
            var swaps = review.Progress.Need.Where(t => InPlaceOf(t) is not null).Select(t => $" For a next run, equip {t.Name} in place of {InPlaceOf(t)}.");
            var late = review.Progress.Need.Where(NoRoom).Select(t => t.Name).ToList();
            return (review.Progress.Need.Count == 0 ? "You have every part." : $"You have {review.Progress.Have.Count} of {review.TargetParts.Count} parts.")
                + (missing.Count == 0 ? "" : $" Missing: {string.Join(", ", missing)}.") + string.Concat(swaps)
                + (late.Count == 0 ? "" : $" Your {run.Weapons.Count} weapon slots are full, so {string.Join(" and ", late)} can't join this run. For the next one, set Weapons per run as the setup says.");
        }
    }

    private static string InSentence(string stat) => stat.StartsWith("HP", StringComparison.Ordinal) || stat.StartsWith("XP", StringComparison.Ordinal) ? stat : stat.ToLowerInvariant();
}
