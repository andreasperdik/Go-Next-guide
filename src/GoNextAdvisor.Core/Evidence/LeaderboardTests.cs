using System.Globalization;
using System.Text.Json;
using GoNextAdvisor.Core.Advice;

namespace GoNextAdvisor.Core.Evidence;

/// <summary>One finished run from the leaderboard, without anything that points to its player. Names are display names.</summary>
public sealed record LeaderboardRun(string Character, long Kills, double Minutes, string? Map, Dictionary<string, int> Weapons, Dictionary<string, int> Items,
    List<LeaderboardDamage>? Damage, bool SeenBefore = false)
{
    public double TotalDamage => Damage?.Sum(d => d.Damage) ?? 0;
    public double DamageOf(string kind, string name) => Damage?.Where(d => d.Kind == kind && d.Name == name).Sum(d => d.Damage) ?? 0;
}
public sealed record LeaderboardDamage(string Kind, string Name, double Damage);

/// <summary>What one linked pair does to the damage of its second half.</summary>
/// <param name="Ratio">How many times bigger its share of the damage is with the partner, other things equal.</param>
/// <param name="ShareWith">The middle share of all damage in the runs with the partner, from 0 to 1.</param>
/// <param name="Linked">False for pairs that the effects map does not link. They show what chance and hidden causes do.</param>
public sealed record PairEffect(string From, string To, bool Linked, int With, int Without, double Ratio, double P, double ShareWith = 0);

/// <summary>Do runs with more of something get more kills, for the same character and run length?</summary>
/// <param name="Low">With <paramref name="High"/>, the range that holds the real value in about 95% of such tests.</param>
public sealed record KillEffect(string What, int Runs, double PerStep, double P, double Low, double High);

/// <summary>
/// Tests synergies on the runs of top players. Runs are compared within one character and at the same run length and
/// size of build. Still only a hint: players choose their items, and good players choose good ones.
/// </summary>
public sealed class LeaderboardTests(Knowledge knowledge, IReadOnlyList<LeaderboardRun> runs)
{
    private const int Shuffles = 10_000;
    private const double ShortestRun = 3;

    private readonly SynergyEngine _engine = new(knowledge);
    private readonly Dictionary<string, Thing> _weapons = knowledge.Weapons.Values.ToDictionary(w => w.Name);
    private readonly List<LeaderboardRun> _runs = runs.Where(r => r.Minutes >= ShortestRun && r.Kills > 0).ToList();

    public static IReadOnlyList<LeaderboardRun> Read(string json) => JsonSerializer.Deserialize(json, EvidenceJson.Default.ListLeaderboardRun) ?? [];

    private IEnumerable<Thing> OwnAbilities(LeaderboardRun run) =>
        knowledge.Characters.TryGetValue(run.Character, out var c) ? [knowledge.Abilities[c.PassiveKey], knowledge.Abilities[c.ActiveKey]] : [];

    /// <summary>
    /// What else decides the kills: the length, the weapons,
    /// and the items of each tier. Without the tiers every rare item looks good, because lucky runs hold more of them.
    /// </summary>
    private double[] Circumstances(LeaderboardRun run)
    {
        var length = Math.Log(run.Minutes);
        var tiers = Enumerable.Range(0, 10).Select(t => Math.Log(1 + run.Items.Where(i => (knowledge.Items.GetValueOrDefault(i.Key)?.Tier ?? 0) == t).Sum(i => i.Value)));
        // Kills per minute jump late in a run, so the line may bend at each of these minutes.
        var bends = new[] { 15, 25, 35, 45, 50, 55, 60, 70, 85 }.Select(m => Math.Max(0, length - Math.Log(m)));
        return [length, .. bends, run.Weapons.Count, Math.Log(1 + run.Weapons.Values.Sum()), Math.Log(1 + run.Items.Count), .. tiers];
    }

    private Thing? Weapon(string name) => _weapons.GetValueOrDefault(name);

    private HashSet<Thing> Held(LeaderboardRun run) =>
        [.. run.Items.Keys.Select(i => knowledge.Items.GetValueOrDefault(i)).Concat(run.Weapons.Keys.Select(Weapon)).OfType<Thing>()];

    /// <summary>
    /// For every item and weapon with a damage line: is its share of the damage bigger with a partner? All partners are
    /// tested, also those that nothing links, because only the difference between the two groups says something.
    /// </summary>
    public IReadOnlyList<PairEffect> Pairs()
    {
        var listed = _runs.Where(r => r.TotalDamage > 0).Select(r => (Run: r, Held: Held(r))).ToList();
        var targets = knowledge.Items.Values.Select(i => (Name: i.Name, Thing: i, Kind: "item"))
            .Concat(listed.SelectMany(r => r.Run.Weapons.Keys).Distinct().Select(w => (Name: w, Thing: Weapon(w)!, Kind: "weapon")).Where(t => t.Thing is not null));
        var effects = new List<PairEffect>();
        foreach (var (name, to, kind) in targets)
        {
            var rows = listed.Select(r => (r.Run, r.Held, Own: r.Run.DamageOf(kind, name), Size: (kind == "item" ? r.Run.Items : r.Run.Weapons).GetValueOrDefault(name)))
                .Where(r => r.Own > 0 && r.Size > 0 && r.Own < r.Run.TotalDamage).ToList();
            if (rows.Count < 2 * SynergyTests.MinimumRuns) continue;
            var controls = rows.Select(r => new[] { Math.Log(r.Run.Minutes), Math.Log(r.Size), Math.Log(1 + r.Run.Items.Values.Sum()) }).ToList();
            var share = rows.Select(r => Math.Log(r.Own / (r.Run.TotalDamage - r.Own))).ToArray();
            foreach (var from in knowledge.All.Where(f => f.Kind is (ThingKind.Item or ThingKind.Weapon) && f.VariantOf is null && !f.SameSlotAs(to)))
            {
                var has = rows.Select(r => r.Held.Any(from.SameSlotAs) ? 1.0 : 0).ToArray();
                var with = (int)has.Sum();
                if (with < SynergyTests.MinimumRuns || rows.Count - with < SynergyTests.MinimumRuns) continue;
                if (Compare(share, has, controls, rows.Select(r => r.Run.Character).ToList()) is not { } result) continue;
                effects.Add(new(from.Name, name, _engine.Links(from, to).Count > 0, with, rows.Count - with, Math.Exp(result.Slope), result.P,
                    Middle(rows.Where((_, i) => has[i] == 1).Select(r => r.Own / r.Run.TotalDamage).ToList())));
            }
        }
        return effects;
    }

    /// <summary>The linked pairs that stay clear of chance.</summary>
    public static IReadOnlyList<Finding> Findings(IReadOnlyList<PairEffect> pairs) =>
        Clear(pairs.Where(p => p.Linked)).Select(p => new Finding($"{p.To} deals a bigger share with {p.From}", p.From, p.To, p.Ratio > 1 ? Outcome.Supported : Outcome.Against, Strength.Weak, p.With + p.Without,
            $"Top players' runs, same character, length and size of build: {Times(p.Ratio)} its share of damage in {p.With} runs with it, against {p.Without} without (p = {p.P.ToString("0.####", CultureInfo.InvariantCulture)}). With it, that is {(100 * p.ShareWith).ToString("0.##", CultureInfo.InvariantCulture)}% of all damage in the middle run.")).ToList();

    private static string Times(double ratio) => ratio >= 1000 ? "more than 1000x" : FormattableString.Invariant($"{ratio:0.##}x");

    /// <summary>
    /// How much damage an item deals in runs that hold nothing known to give what it needs. Almost nothing speaks for the
    /// need. Needs that level-up cards or stats can meet are left out, because the leaderboard doesn't show those.
    /// </summary>
    public IReadOnlyList<Finding> Needs()
    {
        var findings = new List<Finding>();
        foreach (var item in knowledge.Items.Values)
            foreach (var tag in item.Needs.Keys.Where(t => !SynergyTests.OnCards.Contains(t)))
            {
                var worked = _runs.Where(r => r.Items.ContainsKey(item.Name) && r.DamageOf("item", item.Name) > 0)
                    .Select(r => (Share: r.DamageOf("item", item.Name) / r.TotalDamage, Fed: Held(r).Concat(OwnAbilities(r)).Any(t => t != item && (t.Gives.ContainsKey(tag) || t.MaybeGives.ContainsKey(tag))))).ToList();
                if (worked.Count == 0) continue;
                var (fed, hungry) = (worked.Where(w => w.Fed).Select(w => w.Share).ToList(), worked.Where(w => !w.Fed).Select(w => w.Share).ToList());
                var name = knowledge.Tags[tag].Name;
                var note = $"{worked.Count} runs. Middle share of all damage: {Percent(fed)} in {fed.Count} runs with a known source of {name}, {Percent(hungry)} in {hungry.Count} without.";
                var against = hungry.Count > 0 && fed.Count > 0 && Middle(hungry) > Middle(fed) / 10;
                findings.Add(new($"{item.Name} does next to nothing without {name}", null, null, against ? Outcome.Against : hungry.Count >= 2 && fed.Count > 0 ? Outcome.Supported : Outcome.Untested,
                    against ? Strength.Medium : hungry.Count >= 2 && fed.Count > 0 ? Strength.Weak : Strength.None, worked.Count, note));
            }
        return findings;

        static string Percent(List<double> shares) => shares.Count == 0 ? "none" : (100 * Middle(shares)).ToString("0.######", CultureInfo.InvariantCulture) + "%";
    }

    private static double Middle(IReadOnlyList<double> values) { var sorted = values.Order().ToList(); return (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2; }

    /// <summary>Kills against the number of linked pairs in the build, and against how much of one of our written builds was held.</summary>
    public IReadOnlyList<KillEffect> Builds(IReadOnlyList<BuildPlan> plans)
    {
        var rows = BuildRows(null);
        var results = new List<KillEffect?> { Kills("each doubling of the linked pairs in the build", rows, r => Math.Log2(1 + r.Held.Sum(a => r.Held.Count(b => a != b && _engine.Links(a, b).Count > 0)))) };
        // A run counts for the build it is closest to, because nobody plays two builds at once.
        foreach (var source in plans.Where(p => p.Character is not null).GroupBy(p => p.Source ?? "no source given"))
        {
            var own = source.ToLookup(p => p.Character!, Parts);
            var covered = rows.Where(r => own.Contains(r.Run.Character)).ToList();
            results.Add(Kills($"each part of the closest written build ({source.Key}, {source.Count()} builds)", covered, r => own[r.Run.Character].Max(p => r.Held.Count(h => p.Contains(h.Name)))));
        }
        return results.OfType<KillEffect>().ToList();
    }

    /// <summary>The same for each build alone, where the character has enough runs. Also how many runs held at least three quarters of it.</summary>
    public IReadOnlyList<(BuildPlan Plan, int Runs, int MostOfIt, int Best, KillEffect? Effect)> EachBuild(IReadOnlyList<BuildPlan> plans) =>
        plans.Where(p => p.Character is not null).Select(plan =>
        {
            var parts = Parts(plan);
            var rows = BuildRows(plan.Character);
            var held = rows.Select(r => r.Held.Count(h => parts.Contains(h.Name))).ToList();
            var effect = rows.Count < 30 ? null : Kills($"each part of {plan.Name}", rows, r => r.Held.Count(h => parts.Contains(h.Name)));
            return (plan, rows.Count, held.Count(h => h >= 0.75 * parts.Count), held.DefaultIfEmpty(0).Max(), effect);
        }).ToList();

    private static HashSet<string> Parts(BuildPlan plan) => [.. plan.Items ?? [], .. plan.Weapons ?? []];

    private List<(LeaderboardRun Run, HashSet<Thing> Held)> BuildRows(string? character) =>
        _runs.Where(r => character is null ? knowledge.Characters.ContainsKey(r.Character) : r.Character == character).Select(r => (Run: r, Held: Held(r))).Where(r => r.Held.Count > 1).ToList();

    private KillEffect? Kills(string what, List<(LeaderboardRun Run, HashSet<Thing> Held)> rows, Func<(LeaderboardRun Run, HashSet<Thing> Held), double> value)
    {
        if (rows.Count == 0) return null;
        var result = Compare(rows.Select(r => Math.Log(r.Run.Kills)).ToArray(), rows.Select(value).ToArray(), rows.Select(r => Circumstances(r.Run)).ToList(), rows.Select(r => r.Run.Character).ToList());
        return result is not { } r ? null : new(what, rows.Count, Math.Exp(r.Slope), r.P, Math.Exp(r.Slope - 1.96 * r.Error), Math.Exp(r.Slope + 1.96 * r.Error));
    }

    /// <summary>Kills with and without one weapon or item, for the same character, run length and size of build.</summary>
    public IReadOnlyList<PairEffect> Parts(string? character = null)
    {
        var rows = _runs.Where(r => character is null || r.Character == character).ToList();
        var kills = rows.Select(r => Math.Log(r.Kills)).ToArray();
        var controls = rows.Select(Circumstances).ToList();
        var characters = rows.Select(r => r.Character).ToList();
        var effects = new List<PairEffect>();
        foreach (var name in rows.SelectMany(r => r.Weapons.Keys.Concat(r.Items.Keys)).Distinct())
        {
            var has = rows.Select(r => r.Weapons.ContainsKey(name) || r.Items.ContainsKey(name) ? 1.0 : 0).ToArray();
            var with = (int)has.Sum();
            if (with < SynergyTests.MinimumRuns || rows.Count - with < SynergyTests.MinimumRuns) continue;
            if (Compare(kills, has, controls, characters) is { } r) effects.Add(new(name, "kills", false, with, rows.Count - with, Math.Exp(r.Slope), r.P));
        }
        return effects;
    }

    /// <summary>The pairs that stay clear of chance when all of them are looked at together: about 1 in 10 of these is still luck.</summary>
    public static IReadOnlyList<PairEffect> Clear(IEnumerable<PairEffect> effects)
    {
        var order = effects.OrderBy(e => e.P).ToList();
        var last = 0;
        for (var i = 0; i < order.Count; i++) if (order[i].P <= 0.10 * (i + 1) / order.Count) last = i + 1;
        return order.Take(last).ToList();
    }

    /// <summary>
    /// The slope of y on x inside groups and next to the controls, with a permutation test on what the controls leave over
    /// (Freedman and Lane). Null if x hardly varies inside the groups.
    /// </summary>
    internal static (double Slope, double P, double Error)? Compare(double[] y, double[] x, IReadOnlyList<double[]> controls, IReadOnlyList<string> groups)
    {
        var n = y.Length;
        var members = groups.Select((g, i) => (g, i)).GroupBy(p => p.g).Select(g => g.Select(p => p.i).ToArray()).ToList();
        double[] Centre(double[] v)
        {
            var result = new double[n];
            foreach (var group in members)
            {
                var mean = group.Average(i => v[i]);
                foreach (var i in group) result[i] = v[i] - mean;
            }
            return result;
        }

        // Gram-Schmidt: makes each control independent of the ones before it, so they can be taken out one by one.
        var basis = new List<double[]>();
        void TakeOut(double[] v) { foreach (var b in basis) { var part = Dot(v, b); for (var i = 0; i < n; i++) v[i] -= part * b[i]; } }
        for (var c = 0; c < controls[0].Length; c++)
        {
            var v = Centre(controls.Select(row => row[c]).ToArray());
            var before = Math.Sqrt(Dot(v, v));
            TakeOut(v); TakeOut(v);
            var length = Math.Sqrt(Dot(v, v));
            if (length <= 1e-8 * Math.Max(1, before)) continue;
            basis.Add(v.Select(e => e / length).ToArray());
        }
        var (yLeft, xLeft) = (Centre(y), Centre(x));
        TakeOut(yLeft); TakeOut(xLeft);
        var (size, free) = (Dot(xLeft, xLeft), n - members.Count - basis.Count - 1);
        // Nothing to compare if x hardly varies inside a character, or follows from the controls.
        if (free < 5 || size < 0.01 * Dot(Centred(x), Centred(x)) || size < 1) return null;

        var seen = Math.Abs(Dot(xLeft, yLeft)) - 1e-12;
        // What is left over is smaller than the real noise, because the controls also fit some of the noise.
        var correction = Math.Sqrt((double)n / (free + 1));
        var random = new Random(1);
        var shuffled = (double[])yLeft.Clone();
        var asBig = 0;
        var done = 0;
        // Once 100 shuffles are as big, it is clear enough that this can be chance.
        while (done < Shuffles && asBig < 100)
        {
            random.Shuffle(shuffled);
            if (Math.Abs(Dot(xLeft, shuffled)) * correction >= seen) asBig++;
            done++;
        }
        var slope = Dot(xLeft, yLeft) / size;
        var error = Math.Sqrt(Math.Max(0, Dot(yLeft, yLeft) - slope * slope * size) / free / size);
        return (slope, (asBig + 1.0) / (done + 1), error);

        static double[] Centred(double[] v) { var mean = v.Average(); return v.Select(e => e - mean).ToArray(); }
        static double Dot(double[] a, double[] b) { var sum = 0.0; for (var i = 0; i < a.Length; i++) sum += a[i] * b[i]; return sum; }
    }
}
