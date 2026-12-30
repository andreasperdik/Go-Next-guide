using System.Collections.Concurrent;

namespace GoNextAdvisor.Core.Advice;

using Evidence = GoNextAdvisor.Core.Evidence.Evidence;

public enum LinkKind { Needs, Uses, Spreads }

/// <summary>One thing gives an effect that another one needs, uses or passes on.</summary>
/// <param name="Sure">False if the source only probably gives the effect.</param>
/// <param name="Via">The effect that brings the tag along, if the source doesn't give it directly.</param>
public sealed record Link(Thing From, Thing To, Tag Tag, LinkKind Kind, bool Sure, Tag? Via, string Explanation, Evidence? Evidence = null, WrittenPair? Written = null);

/// <summary>All links through one effect, in one sentence.</summary>
public sealed record EffectLine(Tag Tag, IReadOnlyList<Thing> From, IReadOnlyList<Thing> To, bool Sure, string Text, string EvidenceLabel = "")
{
    public static IReadOnlyList<EffectLine> Group(IEnumerable<Link> links) => links.GroupBy(l => (l.Tag, l.Written)).Select(g =>
    {
        if (g.Key.Written is { } pair)
        {
            var link = g.First();
            return new EffectLine(link.Tag, [link.From], [link.To], link.Sure, $"{link.From.Name} and {link.To.Name}: {pair.Text}", link.Evidence?.Label ?? "");
        }
        var from = g.DistinctBy(l => l.From).ToList();
        var to = g.Select(l => l.To).Distinct().ToList();
        if (g.Key.Tag.Id.StartsWith(Knowledge.WeaponTag, StringComparison.Ordinal))
            return new EffectLine(g.Key.Tag, [from[0].From], to, g.All(l => l.Sure), $"{Join(to.Select(t => t.Name))} {(to.Count == 1 ? "works" : "work")} through {from[0].From.Name}.", from[0].Evidence?.Label ?? "");
        var givers = Join(from.Select(l => l.Via is null ? l.From.Name : $"{l.From.Name} (through {l.Via.Name})"));
        // "Your current stats give", but "Goblin Glue gives".
        var many = from.Count > 1 || from[0].From.Kind == ThingKind.Player;
        var sure = g.All(l => l.Sure);
        return new EffectLine(g.Key.Tag, from.Select(l => l.From).ToList(), to, sure,
            $"{Capital(givers)} {(sure ? "" : "probably ")}{(many ? "give" : "gives")} {g.Key.Tag.Name}, which helps {Join(to.Select(t => t.Name))}.",
            // One label speaks for the whole line, so every link in it must have the same one.
            g.Select(l => l.Evidence?.Label ?? "").Distinct().ToList() is [var label] ? label : "");
    }).ToList();

    internal static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static string Join(IEnumerable<string> names)
    {
        var all = names.ToList();
        // A long list hides the point, and the build page shows every item anyway.
        if (all.Count > 5) return $"{string.Join(", ", all.Take(4))} and {all.Count - 4} more";
        return all.Count == 1 ? all[0] : string.Join(", ", all.Take(all.Count - 1)) + " and " + all[^1];
    }
}

public sealed record Conflict(Thing A, Thing B, Tag? Tag, string Explanation);

/// <summary>How well one thing fits a build.</summary>
public sealed record Fit(Thing Thing, double Value, IReadOnlyList<Link> Links, IReadOnlyList<Conflict> Conflicts, IReadOnlyList<string> MissingNeeds)
{
    public bool DoesNothing => MissingNeeds.Count > 0;
}

/// <summary>Finds what works together and what doesn't. It knows effects, and the pairs that somebody wrote down.</summary>
public sealed class SynergyEngine
{
    public const int WeaponSlots = 4;

    private readonly Knowledge _knowledge;
    private readonly Dictionary<string, double> _tagWeight;
    private readonly Dictionary<(string, string), Evidence> _evidence;
    private readonly Dictionary<(string, string), WrittenPair> _pairs;
    private readonly ConcurrentDictionary<(Thing From, Thing To), IReadOnlyList<Link>> _links = new();

    public SynergyEngine(Knowledge knowledge)
    {
        _knowledge = knowledge;
        _evidence = knowledge.Evidence.SelectMany(e => new[] { ((e.A, e.B), e), ((e.B, e.A), e) }).DistinctBy(e => e.Item1).ToDictionary();
        _pairs = knowledge.Pairs.SelectMany(p => new[] { ((p.A, p.B), p), ((p.B, p.A), p) }).ToDictionary();
        // An effect that few things give makes a more surprising combo than one that is everywhere.
        _tagWeight = knowledge.Tags.Keys.ToDictionary(t => t, t =>
        {
            var sources = Math.Max(1, knowledge.All.Count(x => x.Kind != ThingKind.Character && (x.Gives.ContainsKey(t) || x.MaybeGives.ContainsKey(t))));
            return Math.Clamp(Math.Log(60.0 / sources) / Math.Log(60), 0.15, 1);
        });
    }

    /// <summary>What the first thing gives that the second one wants.</summary>
    public IReadOnlyList<Link> Links(Thing from, Thing to)
    {
        // Cards and the player's stats are made new on every read, so only items and weapons are remembered.
        if (from.Kind is ThingKind.Card or ThingKind.Player || to.Kind is ThingKind.Card or ThingKind.Player) return FindLinks(from, to).ToList();
        return _links.GetOrAdd((from, to), pair => _pairs.TryGetValue((from.EvidenceName, to.EvidenceName), out var written)
            ? WrittenLink(pair.From, pair.To, written)
            : FindLinks(pair.From, pair.To).ToList());
    }

    /// <summary>A written reason replaces the computed ones. The pair is one link, from the item or weapon to the ability.</summary>
    private IReadOnlyList<Link> WrittenLink(Thing from, Thing to, WrittenPair pair)
    {
        var checkedPair = _evidence.GetValueOrDefault((from.EvidenceName, to.EvidenceName));
        if (!pair.Works || to.Kind != ThingKind.Character || checkedPair is { Refuted: true }) return [];
        var computed = FindLinks(from, to).Concat(FindLinks(to, from)).FirstOrDefault();
        return [new Link(from, to, computed?.Tag ?? _knowledge.Tags[Knowledge.PairTag], LinkKind.Uses,
            checkedPair switch { { Supported: true } => true, { Against: true } => false, _ => pair.Sure }, null, pair.Text, checkedPair, pair)];
    }

    private IEnumerable<Link> FindLinks(Thing from, Thing to)
    {
        if (from == to) yield break;
        var checkedLink = _evidence.GetValueOrDefault((from.EvidenceName, to.EvidenceName));
        if (checkedLink is { Refuted: true }) yield break;
        foreach (var (gives, said) in new[] { (from.Gives, true), (from.MaybeGives, false) })
            foreach (var (tag, source) in gives)
            {
                if (!to.Wants(tag) || (!said && from.Gives.ContainsKey(tag))) continue;
                var guessedUse = to.OnlyMaybeUses(tag);
                var sure = checkedLink switch { { Supported: true } => true, { Against: true } => false, _ => said && !guessedUse };
                var kind = to.Needs.ContainsKey(tag) ? LinkKind.Needs : to.Spreads.Contains(tag) ? LinkKind.Spreads : LinkKind.Uses;
                var what = _knowledge.Tags[tag];
                var via = source == tag ? null : _knowledge.Tags[source];
                var verb = kind switch { LinkKind.Needs => "needs", LinkKind.Spreads => "builds on", _ => guessedUse ? "probably uses" : "uses" };
                var verbGives = (from.Kind == ThingKind.Player, said) switch { (true, _) => "give", (_, true) => "gives", _ => "probably gives" };
                if (tag.StartsWith(Knowledge.WeaponTag, StringComparison.Ordinal))
                {
                    yield return new Link(from, to, what, kind, sure, null, $"{EffectLine.Capital(to.Name)} works through {from.Name}.", checkedLink);
                    continue;
                }
                yield return new Link(from, to, what, kind, sure, via,
                    $"{EffectLine.Capital(from.Name)} {verbGives} {what.Name}{(via is null ? "" : $" (through {via.Name})")}, which {to.Name} {verb}.", checkedLink);
            }
    }

    public IReadOnlyList<Link> LinksWithin(IReadOnlyCollection<Thing> things) =>
        things.SelectMany(a => things.SelectMany(b => Links(a, b))).ToList();

    public IReadOnlyList<Conflict> ConflictsWithin(IReadOnlyCollection<Thing> things)
    {
        var list = things.ToList();
        return list.SelectMany((a, i) => list.Skip(i + 1).Select(b => FindConflict(a, b))).OfType<Conflict>().ToList();
    }

    public Conflict? FindConflict(Thing a, Thing b)
    {
        if (_pairs.TryGetValue((a.EvidenceName, b.EvidenceName), out var pair))
            // Someone looked at exactly these two, so that decides.
            return pair.Works ? null : new Conflict(a, b, null, pair.Text);
        foreach (var (x, y) in new[] { (a, b), (b, a) })
            foreach (var tag in x.WorksAgainst)
                if (y.Wants(tag) || y.Gives.ContainsKey(tag) || y.MaybeGives.ContainsKey(tag))
                {
                    var name = _knowledge.Tags[tag].Name;
                    return new Conflict(x, y, _knowledge.Tags[tag], $"{x.Name} does not go with {name}, which {y.Name} {(y.Wants(tag) ? "relies on" : y.Gives.ContainsKey(tag) ? "brings" : "probably brings")}.");
                }
        return null;
    }

    /// <summary>
    /// Effects this thing can't work without and that nothing else in the build starts.
    /// Things that only pass an effect on don't count as a source, or two of them could feed each other from nothing.
    /// </summary>
    public IReadOnlyList<string> MissingNeeds(Thing thing, IEnumerable<Thing> build)
    {
        var sources = Started(build.Where(b => b != thing).ToList());
        return Missing(thing, sources).Select(m => m.Count == 1 ? m.Name : $"{m.Count} sources of {m.Name}").ToList();
    }

    /// <summary>
    /// The things that work. Each one that needs an effect waits until something that already works gives
    /// it, so a circle of needs never starts itself.
    /// </summary>
    private List<Thing> Started(List<Thing> things)
    {
        var started = things.Where(t => t.Needs.Count == 0 && t.Spreads.Count == 0).ToList();
        while (true)
        {
            var next = things.Except(started).Where(t => !Missing(t, started).Any()).ToList();
            if (next.Count == 0) return started;
            started.AddRange(next);
        }
    }

    private IEnumerable<(string Name, int Count)> Missing(Thing thing, List<Thing> sources)
    {
        int Count(string tag) => sources.Count(o => o.Gives.ContainsKey(tag) || o.MaybeGives.ContainsKey(tag));
        foreach (var (tag, count) in thing.Needs)
            if (Count(tag) < count) yield return (_knowledge.Tags[tag].Name, count);
        // One of several spreadable effects is enough: Double It works with poison or with burn.
        if (thing.Spreads.Count > 0 && thing.Spreads.All(t => Count(t) == 0))
            yield return (string.Join(" or ", thing.Spreads.Select(t => _knowledge.Tags[t].Name)), 1);
    }

    /// <param name="enough">An effect that the build has enough of, so the thing gets nothing for giving more of it.</param>
    public Fit FitFor(Thing thing, IReadOnlyCollection<Thing> build, string? enough = null)
    {
        var others = build.Where(b => b != thing).ToList();
        var links = others.SelectMany(o => Links(o, thing).Concat(Links(thing, o).Where(l => l.Tag.Id != enough))).OrderByDescending(Strength).ToList();
        var conflicts = others.Select(o => FindConflict(thing, o)).OfType<Conflict>().ToList();
        var missing = MissingNeeds(thing, others);

        // A second partner for the same effect adds a little, not the same again.
        var value = links.GroupBy(l => (l.Tag.Id, Gives: l.From == thing)).Sum(g => Strength(g.First()) * (1 + 0.15 * Math.Min(4, g.Count() - 1)));
        // An item that was useless until now is worth more than one that gets slightly better.
        value += others.Count(o => MissingNeeds(o, others).Count > 0 && MissingNeeds(o, others.Append(thing)).Count == 0) * 0.75;
        value -= conflicts.Count * 0.8;
        return new Fit(thing, missing.Count > 0 ? Math.Min(0, value) : value, links, conflicts, missing);
    }

    /// <summary>Items, or weapons, that aren't held yet, best fit first.</summary>
    public IReadOnlyList<Fit> OneAway(IReadOnlyCollection<Thing> build, int count, bool weapons = false) =>
        build.Count == 0 ? [] : (weapons ? _knowledge.Weapons : _knowledge.Items).Values.Where(i => !build.Contains(i)).Select(i => FitFor(i, build))
            .Where(f => !f.DoesNothing && f.Value > 0.5).OrderByDescending(f => f.Value).Take(count).ToList();

    /// <summary>How much a link is worth. Rare effects and hand-written pairs count most.</summary>
    internal double Strength(Link link) => (link.Written is null ? _tagWeight[link.Tag.Id] : Math.Max(1, _tagWeight.GetValueOrDefault(link.Tag.Id)))
        * link.Kind switch { LinkKind.Needs => 1.5, LinkKind.Spreads => 1.2, _ => 1 }
        * (link.Sure ? 1 : 0.6);

    /// <summary>The shortest circle in which each thing feeds the next, such as kills, XP, level-up, kills.</summary>
    internal static IReadOnlyList<Thing> FindLoop(IReadOnlyList<Thing> things, IReadOnlyList<Link> links)
    {
        IReadOnlyList<Thing> best = [];
        foreach (var start in things)
        {
            var cameFrom = new Dictionary<Thing, Thing>();
            var queue = new Queue<Thing>([start]);
            while (queue.TryDequeue(out var at))
                foreach (var next in links.Where(l => l.From == at).Select(l => l.To).Distinct())
                {
                    if (next == start)
                    {
                        var path = new List<Thing> { at };
                        while (path[^1] != start) path.Add(cameFrom[path[^1]]);
                        path.Reverse();
                        if (best.Count == 0 || path.Count < best.Count) best = path;
                        queue.Clear();
                        break;
                    }
                    if (cameFrom.TryAdd(next, at)) queue.Enqueue(next);
                }
        }
        return best;
    }
}
