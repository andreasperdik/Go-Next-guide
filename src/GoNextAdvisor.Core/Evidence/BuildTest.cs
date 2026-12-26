using System.Text.Json;
using GoNextAdvisor.Core.Advice;

namespace GoNextAdvisor.Core.Evidence;

/// <summary>A whole build to judge. Names are those in items.json and weapons.json.</summary>
/// <param name="Source">Where the build comes from. One made from the leaderboard can't be tested on the same runs.</param>
public sealed record BuildPlan(string Name, string? Character, List<string>? Weapons, List<string>? Items, string? Source = null);

public enum BuildVerdict
{
    /// <summary>By the effects map or a test, something in it can't work or works against the rest. The map can be wrong too.</summary>
    Problem,
    /// <summary>It fits together, but only the texts say so.</summary>
    OnPaper,
    /// <summary>Some of its links were tested.</summary>
    PartlyTested,
    /// <summary>Every part hangs on a tested link. The size of the effect can still be unknown.</summary>
    Tested,
}

public sealed record BuildReport(
    BuildPlan Plan,
    BuildVerdict Verdict,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> LooseParts,
    IReadOnlyList<string> Unknown,
    int TestedParts,
    int Parts,
    string? FadesBecause,
    string? CheckNext,
    string Runs);

/// <summary>
/// Judges a whole build. A chain is only as good as its weakest link, so this looks at every part: does something in
/// the build feed it or need it, was that link tested, and which open link does the most depend on?
/// </summary>
public sealed class BuildTest(Knowledge knowledge, IReadOnlyList<Evidence> evidence, IReadOnlyList<RunLog> logs, IReadOnlyList<CharacterPair>? characterPairs = null)
{
    private readonly SynergyEngine _engine = new(knowledge);
    private readonly Dictionary<(string, string), Evidence> _evidence = evidence.ToDictionary(e => (e.A, e.B));
    private readonly HashSet<string> _onCards = [.. SynergyTests.OnCards.Select(t => knowledge.Tags[t].Name)];
    private readonly List<RunLog> _runs = logs.Where(r => r.IsNormal && r.Seconds >= 180).ToList();

    public static IReadOnlyList<BuildPlan> ReadPlans(string json) => JsonSerializer.Deserialize(json, EvidenceJson.Default.ListBuildPlan) ?? [];

    public BuildReport Judge(BuildPlan plan)
    {
        // There is both a weapon and an item called Snowball.
        var parts = Find(plan.Weapons, ThingKind.Weapon).Concat(Find(plan.Items, ThingKind.Item)).ToList();
        var things = parts.Select(p => p.Thing).OfType<Thing>().ToList();
        var links = _engine.LinksWithin(things);

        var problems = things.SelectMany(t => _engine.MissingNeeds(t, things).Where(m => !_onCards.Contains(m)).Select(m => $"{t.Name} needs {m}, and nothing in the build gives it.")).ToList();
        problems.AddRange(_engine.ConflictsWithin(things).Select(c => c.Explanation));
        var refuted = links.Where(l => StatusOf(l) is "code-refuted" or "log-against").Select(l => $"{l.From.Name} was found not to help {l.To.Name}.").Distinct();
        problems.AddRange(refuted);

        // The character isn't a part of its own, but it can be what a part is there for.
        var own = (characterPairs ?? []).Where(p => plan.Character is not null && (p.A == $"{plan.Character} passive" || p.A == $"{plan.Character} active")).ToList();
        problems.AddRange(own.Where(p => !p.Works && things.Any(t => t.Name == p.B)).Select(p => $"{p.A} is thought to work against {p.B}."));

        // Tested pairs count even if the effects map has no link for them.
        var tested = (from a in things from b in things where a != b && Good(a, b) select (a, b)).ToList();
        var loose = things.Where(t => links.All(l => l.From != t && l.To != t) && tested.All(p => p.a != t && p.b != t) && !own.Any(p => p.Works && p.B == t.Name)).ToList();
        var settled = things.Count(t => tested.Any(p => p.a == t || p.b == t));

        var verdict = problems.Count > 0 ? BuildVerdict.Problem
            : settled == 0 ? BuildVerdict.OnPaper
            : settled == things.Count ? BuildVerdict.Tested : BuildVerdict.PartlyTested;
        return new BuildReport(plan, verdict, problems, loose.Select(t => t.Name).ToList(), parts.Where(p => p.Thing is null).Select(p => p.Name).ToList(),
            settled, things.Count, Fades(plan, things, links), CheckNext(links, tested), InRuns(plan, things));
    }

    private IEnumerable<(string Name, Thing? Thing)> Find(List<string>? names, ThingKind kind) =>
        (names ?? []).Distinct().Select(n => (n, knowledge.All.FirstOrDefault(t => t.Kind == kind && t.Name == n)));

    private string? StatusOf(Link link) => _evidence.GetValueOrDefault((link.From.Name, link.To.Name))?.Status;
    private bool Good(Thing a, Thing b) => _evidence.GetValueOrDefault((a.Name, b.Name))?.Status is "code-confirmed" or "log-supported";

    // The game's own wiki: monsters resist slows from 7:00 on each map's clock and are immune at 20:00, or 15:00 in the Void.
    // Only the gravity field of Gumi's passive ignores that.
    private static string? Fades(BuildPlan plan, List<Thing> things, IReadOnlyList<Link> links)
    {
        var slowed = links.Where(l => l.Tag.Id == "slow").Select(l => l.To).Distinct().ToList();
        if (slowed.Count == 0 || plan.Character == "Gumi") return null;
        return $"{string.Join(", ", slowed.Select(t => t.Name))} ({slowed.Count} of {things.Count} parts) need or use slow. "
            + "Monsters resist it from 7:00 on a map and are immune at 20:00 (15:00 in the Void), and bosses always are.";
    }

    // The open link whose loss would hurt most: first the ones a part can't work without, then those with no second source.
    private string? CheckNext(IReadOnlyList<Link> links, List<(Thing a, Thing b)> tested)
    {
        var next = links.Where(l => !tested.Contains((l.From, l.To)))
            .OrderByDescending(l => l.Kind == LinkKind.Needs && links.Count(o => o.To == l.To && o.Tag == l.Tag) == 1)
            .ThenBy(l => l.Sure)
            .ThenBy(l => links.Count(o => o.To == l.To && o.Tag == l.Tag))
            .ThenByDescending(l => links.Count(o => o.From == l.To || o.To == l.From))
            .FirstOrDefault();
        return next is null ? null : $"{next.Explanation}{(next.Sure ? "" : " The source is a guess.")}";
    }

    private string InRuns(BuildPlan plan, List<Thing> things)
    {
        if (_runs.Count == 0 || things.Count == 0) return "No runs to compare.";
        // The logs name a variant by the type of its original.
        double Share(RunLog run) => things.Count(t => t.Kind == ThingKind.Weapon ? run.Weapons.ContainsKey(t.VariantOf ?? t.Key) : run.Items.ContainsKey(t.Key)) / (double)things.Count;
        bool Character(RunLog run) => plan.Character is null || run.Character == plan.Character;
        var most = _runs.Where(Character).Select(Share).DefaultIfEmpty(0).Max();
        var held = $"The closest run{(plan.Character is null ? "" : $" with {plan.Character}")} had {most * things.Count:0} of {things.Count} parts.";

        // Only runs with the same character, because characters differ more than builds do.
        // Kill speed against the average of all runs in the same minute, so a long run isn't better just for being long.
        var average = _runs.SelectMany(r => r.Minutes.Select((m, i) => (i, Value: Speed(m)))).GroupBy(x => x.i).ToDictionary(g => g.Key, g => g.Average(x => x.Value));
        double Score(RunLog run) => run.Minutes.Select((m, i) => Speed(m) - average[i]).DefaultIfEmpty(0).Average();
        var with = _runs.Where(r => Character(r) && Share(r) >= 0.75).Select(Score).ToList();
        var without = _runs.Where(r => Character(r) && Share(r) < 0.5).Select(Score).ToList();
        if (with.Count < SynergyTests.MinimumRuns || without.Count < SynergyTests.MinimumRuns)
            return $"{held} {with.Count} runs had at least three quarters of it, and {SynergyTests.MinimumRuns} are needed to compare.";
        var p = SynergyTests.PermutationP(with, without);
        var ratio = Math.Exp(with.Average() - without.Average());
        return FormattableString.Invariant($"{held} Runs with most of it killed {ratio:0.##}x as fast as runs with less than half ({with.Count} against {without.Count} runs, p = {p:0.###}). ")
            + (p < 0.05 ? "A hint, not proof: those runs differ in other ways too." : "Too close to chance.");

        static double Speed(RunMinute m) => Math.Log(60 * m.Kills / Math.Max(1, m.Length) + 1);
    }
}
