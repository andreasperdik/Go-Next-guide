using System.Text.RegularExpressions;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

public enum Certainty { Tested, Confirmed, Likely, WildIdea, Failed }

/// <summary>A whole build: a character, the weapons, the items that make it work and the ones that carry it through a run.</summary>
/// <param name="Weapons">The starting weapon, or the first held one, comes first.</param>
/// <param name="Core">The items that feed each other. Legendary or lower, so a normal run can find them.</param>
/// <param name="Support">Items that keep you alive or make the run grow.</param>
/// <param name="Rare">Items above Legendary. The build works without them.</param>
/// <param name="Stats">Stat keys, most useful first.</param>
/// <param name="Steps">How the parts feed each other, strongest first.</param>
/// <param name="Loop">Parts that feed each other in a circle, or empty.</param>
public sealed record InventedBuild(string Name, Character Character, IReadOnlyList<Thing> Weapons, IReadOnlyList<Thing> Core, IReadOnlyList<Thing> Support, IReadOnlyList<Thing> Rare,
    IReadOnlyList<string> Stats, IReadOnlyList<EffectLine> Steps, IReadOnlyList<Thing> Loop, string Weak, IReadOnlyList<Conflict> Avoid, double Score, Certainty Certainty)
{
    public IReadOnlyList<Thing> Items { get; } = [.. Core, .. Support];
    public string Key => KeyOf([Character.Name, .. Weapons.Select(t => t.Key), .. Items.Select(t => t.Key)]);
    /// <summary>The same build in the form of a written one, so that a player can choose it too.</summary>
    public WrittenBuild Written() => new(Character.Name, Name, [.. Weapons.Select(w => w.Name)], [.. Items.Select(i => i.Name)], [.. Rare.Select(r => r.Name)],
        "Made by the advisor from the item texts.", Stats, [.. Steps.Select(s => s.EvidenceLabel == "" ? s.Text : $"{s.Text} ({s.EvidenceLabel})")], "", Weak,
        [.. Avoid.Select(c => c.A.Kind == ThingKind.Item ? c.A.Name : c.B.Name).Distinct()], "Invented");
    /// <summary>Same parts, same key, whatever the order.</summary>
    public static string KeyOf(IEnumerable<string> keys) => string.Join("|", keys.Order(StringComparer.Ordinal));
}

/// <summary>How much of a build is already held.</summary>
public sealed record Progress(IReadOnlyList<Thing> Have, IReadOnlyList<Thing> Need)
{
    public double Share => Have.Count + Need.Count == 0 ? 0 : (double)Have.Count / (Have.Count + Need.Count);
}

/// <summary>Invents whole builds, and compares builds with what the player holds.</summary>
/// <param name="Instead">What takes its place, or null if nothing the player has fits.</param>
/// <param name="Idle">It isn't locked, but it does nothing without a part that is.</param>
public sealed record Swap(Thing Locked, Thing? Instead, string Why, bool Idle = false);
public sealed record AdaptedBuild(IReadOnlyList<Thing> Parts, IReadOnlyList<Swap> Swaps);

public sealed class BuildPlanner(Knowledge knowledge, SynergyEngine engine)
{
    // On the leaderboard, runs with 2 or 3 weapons are strong more often than runs with 4, so a build does not fill every slot.
    private const int WeaponGoal = 3;
    public const int CoreItems = 6;
    private const int LastCommonTier = 3; // Legendary
    private static readonly string[] Survival = ["heal", "shield", "unhurt", "evasion", "armor", "maxhp", "death"];
    private static readonly string[] Growth = ["xp", "levelup", "luck", "chests", "gold", "weaponlevel"];

    /// <summary>What the player has unlocked, or null to build from everything in the game.</summary>
    public Collection? Collection { get; set; }

    /// <summary>
    /// The same build from what the player has: each locked part makes way for the unlocked one that does the most for the rest.
    /// </summary>
    /// <param name="avoid">Names that the build is better off without, so they take nobody's place.</param>
    public AdaptedBuild Adapt(Character character, IReadOnlyList<Thing> parts, IReadOnlyCollection<string>? avoid = null)
    {
        if (Collection is not { } mine) return new AdaptedBuild(parts, []);
        var result = parts.ToList();
        var swaps = new List<Swap>();
        var abilities = knowledge.StartOf(character).Where(t => t.Kind == ThingKind.Character).ToList();
        foreach (var locked in parts.Where(p => !mine.Has(p, character))) Replace(locked, false);
        // A part that worked through a locked one may do nothing now.
        var worked = parts.Where(p => engine.MissingNeeds(p, parts.Concat(abilities)).Count == 0).ToHashSet();
        foreach (var part in parts.Where(p => p.Kind == ThingKind.Item && worked.Contains(p)))
            if (result.Contains(part) && engine.MissingNeeds(part, result.Concat(abilities)).Count > 0) Replace(part, true);
        return new AdaptedBuild(result, swaps);

        void Replace(Thing locked, bool idle)
        {
            var rest = result.Where(p => p != locked).Concat(abilities).ToList();
            var original = locked.VariantOf is { } key && mine.Has(knowledge.Weapons[key], character) && !rest.Any(locked.SameSlotAs) ? knowledge.Weapons[key] : null;
            var instead = original ?? Closest(locked, rest, character, mine, avoid ?? []);
            var at = result.IndexOf(locked);
            if (instead is null) result.RemoveAt(at);
            else result[at] = instead;
            swaps.Add(new Swap(locked, instead, instead is null ? "" : Links(instead, rest, true).OrderByDescending(engine.Strength).FirstOrDefault()?.Explanation ?? "", idle));
        }
    }

    /// <summary>The most copied items of a run that make the core of its copy.</summary>
    public const int CoreOfRun = 10;

    /// <summary>
    /// One finished run as a build the player can choose. It only says how the run ended, so the most copied items up to
    /// Legendary are taken as its core. Rarer items are wanted when they come, and the rest counts after the core.
    /// </summary>
    public WrittenBuild FromRun(Character character, TopRun run)
    {
        List<Thing> weapons = [.. run.Weapons.OrderByDescending(w => w.Value).Select(w => knowledge.Weapons.Values.FirstOrDefault(k => k.Name == w.Key)).OfType<Thing>()];
        var held = (run.Items ?? new Dictionary<string, int>()).Where(i => knowledge.Items.ContainsKey(i.Key))
            .Select(i => (Item: knowledge.Items[i.Key], Copies: i.Value))
            .OrderByDescending(i => i.Copies).ThenByDescending(i => i.Item.Tier).ThenBy(i => i.Item.Name, StringComparer.Ordinal).ToList();
        // With the maps known, the core is what the run stacked while it still went through them, not what piled up in the Void.
        var mapped = run.Maps is { Count: > 0 } maps ? maps[^1].Items : null;
        List<Thing> core = [.. held.Where(i => i.Item.Tier <= LastCommonTier)
            .OrderByDescending(i => mapped?.GetValueOrDefault(i.Item.Name) ?? 0).ThenByDescending(i => i.Copies).Take(CoreOfRun).Select(i => i.Item)];
        List<Thing> rare = [.. held.Where(i => i.Item.Tier > LastCommonTier).Select(i => i.Item)];
        var copies = held.ToDictionary(i => i.Item.Name, i => i.Copies);
        List<Thing> parts = [.. knowledge.StartOf(character).Where(t => t.Kind == ThingKind.Character), .. weapons, .. core];
        return new WrittenBuild(character.Name, $"The {run.Kills:N0}-kill run", [.. weapons.Select(w => w.Name)], [.. core.Select(i => i.Name)], [.. rare.Select(i => i.Name)],
            $"A copy of one run that lasted {run.Minutes} minutes. Its most copied items are the core, and the rest of what it held comes after them.",
            StatsFor(character, parts), [.. core.Select(i => $"{i.Name}: it had {copies[i.Name]}.")], "Get the weapons first, then stack the core items as far as you can.", "",
            [], "Copy", Why: core.Concat(rare).ToDictionary(i => i.Name, i => $"The run had {copies[i.Name]}."), Key: [.. weapons.Select(w => w.Name)])
        {
            Copies = copies,
            Also = [.. held.Select(i => i.Item).Except(core).Except(rare).Select(i => i.Name)],
            Astronomy = run.Astronomy ?? [],
            Maps = run.Maps ?? [],
        };
    }

    /// <summary>
    /// A written build as this player can play it: locked parts are swapped, and no text still talks about them. What other
    /// players hold is left out too, because it is no reason to play something.
    /// </summary>
    public WrittenBuild ForPlayer(WrittenBuild build)
    {
        var character = knowledge.Characters[build.Character];
        // A copy of a run holds plenty of items, so a locked one is left out instead of replaced by something the run didn't have.
        bool Has(string item) => Collection?.Has(knowledge.Items[item]) != false;
        var (parts, swaps) = Adapt(character, [.. build.Weapons.Select(n => knowledge.Weapons.Values.First(w => w.Name == n)),
            .. build.Items.Where(n => build.Copies is null || Has(n)).Select(n => knowledge.Items[n])], build.Avoid);
        var rare = build.Rare.Where(n => Collection?.Has(knowledge.Items[n]) != false).ToList();
        var gone = swaps.Select(s => s.Locked.Name).Concat(build.Rare.Except(rare)).Concat(build.Items.Where(n => build.Copies is not null && !Has(n))).ToList();
        // Whole names only, so that a locked Curse doesn't take "cursed" with it.
        var words = gone.Select(g => $@"(?<!\w){Regex.Escape(g)}s?(?!\w)").Concat(gone.SelectMany(g => build.Words?.GetValueOrDefault(g) ?? []).Select(w => $@"\b{Regex.Escape(w)}")).ToList();
        bool Talks(string text) => words.Any(w => Regex.IsMatch(text, w, RegexOptions.IgnoreCase));
        string Without(string text) => string.Join(" ", Regex.Split(Advisor.ForPick(text), @"(?<=[.!?])\s+(?=[A-Z+\d])").Where(s => !Talks(s)));
        // Texts about a locked key part are gone, and somebody may still choose the build.
        var keyless = LockedKeys(build).Count > 0;
        RunMap Mine(RunMap m) => m with
        {
            Items = m.Items.Where(i => knowledge.Items.ContainsKey(i.Key) && Has(i.Key)).ToDictionary(),
            Weapons = m.Weapons.Select(w => (Name: swaps.FirstOrDefault(s => s.Locked.Name == w.Key) is { } swap ? swap.Instead?.Name : w.Key, w.Value))
                .Where(w => w.Name is not null).DistinctBy(w => w.Name).ToDictionary(w => w.Name!, w => w.Value),
        };
        string Or(string text, string instead) => text == "" && keyless ? instead : text;
        return build with
        {
            Weapons = [.. parts.Where(p => p.Kind == ThingKind.Weapon).Select(p => p.Name)], Items = [.. parts.Where(p => p.Kind == ThingKind.Item).Select(p => p.Name)], Rare = rare,
            Also = build.Also is null ? null : [.. build.Also.Where(Has)],
            // The maps hold the same things as the build, so a locked item goes and a swapped weapon takes the old one's level.
            Maps = build.Maps?.Select(Mine).ToList(),
            Goals = build.Goals?.Select(Mine).ToList(),
            Stack = build.Stack is null ? null : [.. build.Stack.Where(n => knowledge.Items.ContainsKey(n) && Has(n))],
            Plan = build.Plan is { } plan ? new PlayPlan(Without(plan.Early), Without(plan.Map1), Without(plan.Map2), Without(plan.Map3)) : null,
            Avoid = [.. build.Avoid.Where(a => parts.All(p => p.Name != a))],
            Idea = Or(Without(build.Idea), "What is left of the build until you unlock its main part."), Steps = [.. build.Steps.Select(Without).Where(s => s != "")], Play = Or(Without(build.Play), keyless && Meanwhile(build) is { } other ? $"Play it like {other.Name} until you unlock its main part. {ForPlayer(other).Play}" : ""),
            Weak = Or(Without(build.Weak), "It misses the part that it is about."), Check = Without(build.Check),
            Why = build.Why?.Where(w => !gone.Contains(w.Key)).Select(w => KeyValuePair.Create(w.Key, Without(w.Value)))
                // A part that was put in has no written reason, so it brings the one it was picked for.
                .Concat(swaps.Where(s => s.Instead is not null && s.Why != "").Select(s => KeyValuePair.Create(s.Instead!.Name, s.Why)))
                .Where(w => w.Value != "").DistinctBy(w => w.Key).ToDictionary(),
        };
    }

    /// <summary>The parts that the build is about and that the player still has to unlock. Without them it plays like another build.</summary>
    public IReadOnlyList<Thing> LockedKeys(WrittenBuild build) => Collection is not { } mine ? [] :
        [.. (build.Key ?? []).Select(PartNamed).Where(p => !mine.Has(p, knowledge.Characters[build.Character]))];

    /// <summary>What to play until a build's key part is unlocked: the build of the same character with the fewest locked parts.</summary>
    public WrittenBuild? Meanwhile(WrittenBuild build) => knowledge.CharacterBuilds
        .Where(b => b.Character == build.Character && b.Name != build.Name && LockedKeys(b).Count == 0)
        .MinBy(b => Adapt(knowledge.Characters[b.Character], [.. b.Weapons.Concat(b.Items).Select(PartNamed)]).Swaps.Count);

    private Thing PartNamed(string name) => knowledge.Items.GetValueOrDefault(name) ?? knowledge.Weapons.Values.First(w => w.Name == name);

    private Thing? Closest(Thing locked, IReadOnlyList<Thing> rest, Character character, Collection mine, IReadOnlyCollection<string> avoid) =>
        (locked.Kind == ThingKind.Weapon ? knowledge.Weapons.Values : knowledge.Items.Values.Where(i => i.Tier <= Math.Max(locked.Tier, LastCommonTier)))
            .Where(c => c != locked && !avoid.Contains(c.Name) && mine.Has(c, character) && !rest.Any(c.SameSlotAs) && Allowed(c, rest) && engine.MissingNeeds(c, rest).Count == 0)
            .Select(c => (Thing: c, Links: Links(c, rest, true).ToList())).Where(c => c.Links.Count > 0)
            .Select(c => (c.Thing, Value: (c.Links.DistinctBy(l => (l.Tag.Id, l.From == c.Thing)).Sum(engine.Strength) + 0.5 * c.Thing.Gives.Keys.Intersect(locked.Gives.Keys).Count())))
            // What keeps the other parts working comes first.
            .OrderBy(c => rest.Count(r => engine.MissingNeeds(r, rest.Append(c.Thing)).Count > 0)).ThenByDescending(c => c.Value).ThenBy(c => c.Thing.Name, StringComparer.Ordinal).FirstOrDefault().Thing;

    /// <summary>What a build has and still needs. A weapon and its variant are two different weapons here.</summary>
    public Progress ProgressOf(IEnumerable<Thing> parts, IReadOnlyCollection<Thing> held)
    {
        var split = parts.Distinct().ToLookup(held.Contains);
        return new Progress(split[true].ToList(), split[false].ToList());
    }

    /// <summary>
    /// Whole builds, best first. A held character, held weapons and the held items that fit are kept, so a build is
    /// something this run can still become. Creative mode also uses links that the texts only hint at.
    /// </summary>
    public IReadOnlyList<InventedBuild> Invent(IReadOnlyCollection<Thing> held, int count, bool creative, Random random, Func<string, Certainty?>? verdict = null)
    {
        if (knowledge.Characters.Count == 0) return [];
        var found = new Dictionary<string, InventedBuild>();
        var fixedCharacter = held.FirstOrDefault(h => h.Character is not null)?.Character;
        // Different characters first, so that a page without a run doesn't show one character five times.
        var characters = knowledge.Characters.Values.Where(c => Collection?.CanPlay(c.Name) != false).OrderBy(_ => random.Next()).ToList();
        for (var attempt = 0; attempt < 6 * count; attempt++)
        {
            var character = fixedCharacter is null ? characters[attempt % Math.Min(characters.Count, 3 * count)] : knowledge.Characters[fixedCharacter];
            if (Make(character, held, creative, random, verdict) is { } plan) found.TryAdd(plan.Key, plan);
        }

        // Take the best one, then the best that isn't mostly the same, and so on.
        var chosen = new List<InventedBuild>();
        foreach (var plan in found.Values.OrderByDescending(p => p.Score))
        {
            if (chosen.Count == count) break;
            var fresh = plan.Items.Except(held).ToList();
            if (chosen.All(c => c.Name != plan.Name && (fixedCharacter is not null || c.Character != plan.Character)
                    && c.Items.Intersect(fresh).Count() * 5 <= fresh.Count * 3)) chosen.Add(plan);
        }
        return chosen;
    }

    private InventedBuild? Make(Character character, IReadOnlyCollection<Thing> held, bool creative, Random random, Func<string, Certainty?>? verdict)
    {
        var stats = held.Where(h => h.Kind == ThingKind.Player).ToList();
        var start = knowledge.StartOf(character);
        var parts = start.Where(t => t.Kind == ThingKind.Character).ToList();
        var weapons = held.Where(h => h.Kind == ThingKind.Weapon).Take(SynergyEngine.WeaponSlots).ToList();
        if (weapons.Count == 0) weapons.Add(knowledge.StartWeapon(character.Name));
        parts.AddRange(weapons);

        // Held items that work with this character stay in. The rest can't be dropped either, but the build isn't about them.
        var heldItems = held.Where(h => h.Kind == ThingKind.Item && h.Tier <= LastCommonTier).Select(h => engine.FitFor(h, held))
            .Where(f => !f.DoesNothing && f.Conflicts.Count == 0 && f.Value > 0).OrderByDescending(f => f.Value * Noise(random)).Take(CoreItems - 2).Select(f => f.Thing);
        var core = heldItems.Where(h => parts.All(p => engine.FindConflict(p, h) is null)).ToList();
        parts.AddRange(core);

        bool Usable(Thing thing) => Collection?.CanAppear(thing, character) != false;
        var common = knowledge.Items.Values.Where(i => i.Tier <= LastCommonTier && Usable(i)).ToList();
        // One item picked at random among those that fit gives each build its own direction.
        var themes = common.Where(i => !parts.Contains(i) && Allowed(i, parts) && Links(i, parts, creative).Any()).ToList();
        if (core.Count < CoreItems - 1 && themes.Count > 0) Add(core, themes[random.Next(themes.Count)]);
        while (core.Count < 3 && Best(common, parts, stats, creative, random) is { } item) Add(core, item);
        while (weapons.Count < WeaponGoal && Best(knowledge.Weapons.Values.Where(Usable), parts, stats, creative, random) is { } weapon) Add(weapons, weapon);
        while (core.Count < CoreItems && Best(common, parts, stats, creative, random) is { } item) Add(core, item);

        var support = new List<Thing>();
        foreach (var role in new[] { Survival, Growth })
            for (var i = 0; i < 2; i++)
                if (Best(common.Where(c => role.Any(c.Gives.ContainsKey)), parts, stats, creative, random, needsLink: false) is { } item) Add(support, item);

        // Parts whose need never got met, and items that ended up alone, don't belong in a build.
        while (core.Concat(support).FirstOrDefault(t => engine.MissingNeeds(t, parts.Concat(stats)).Count > 0
            || (core.Contains(t) && !Links(t, parts, creative).Any())) is { } useless)
        {
            core.Remove(useless);
            support.Remove(useless);
            parts.Remove(useless);
        }
        if (weapons.Count < WeaponGoal || core.Count < 4) return null;

        var rare = new List<Thing>();
        while (rare.Count < 3 && Best(knowledge.Items.Values.Where(i => i.Tier > LastCommonTier && !rare.Contains(i) && Usable(i)), [.. parts, .. rare], stats, creative, random) is { } item) rare.Add(item);

        var links = engine.LinksWithin(parts).Where(l => creative || l.Sure).ToList();
        var strongest = links.OrderByDescending(engine.Strength).ToList();
        var steps = EffectLine.Group(strongest).OrderByDescending(l => links.Where(k => k.Tag == l.Tag).Max(engine.Strength) * Math.Sqrt(Math.Min(6, l.To.Count))).Take(7).ToList();
        var loop = SynergyEngine.FindLoop(parts, links.Where(l => l.Sure || creative).ToList());
        var tags = strongest.Select(l => l.Tag).Distinct().Where(t => t.Id != Knowledge.PairTag && !t.Id.StartsWith(Knowledge.WeaponTag, StringComparison.Ordinal)).ToList();
        if (tags.Count < 2) return null;

        // Every part counts through its best link, so one strong pair can't carry eight strangers.
        var score = parts.Average(p => links.Where(l => l.From == p || l.To == p).Select(engine.Strength).DefaultIfEmpty(0).Max())
            + 0.04 * Math.Min(12, tags.Count) + (loop.Count > 2 ? 0.2 : loop.Count > 0 ? 0.1 : 0) + 0.05 * core.Count(held.Contains);
        var key = InventedBuild.KeyOf([character.Name, .. weapons.Select(t => t.Key), .. core.Concat(support).Select(t => t.Key)]);
        // The label is about the steps shown, because those are what the build rests on.
        var certainty = verdict?.Invoke(key) ?? (steps.All(l => l.Sure) ? Certainty.Likely : Certainty.WildIdea);
        var avoid = knowledge.Items.Values.Except(parts).Select(i => parts.Where(p => p.Kind != ThingKind.Item).Select(p => engine.FindConflict(p, i)).FirstOrDefault(c => c is not null))
            .OfType<Conflict>().Take(5).ToList();
        return new InventedBuild($"{tags[0].FirstWord} {tags[1].LastWord}", character, weapons, core, support, rare, StatsFor(character, parts), steps, loop, WeakPoint(parts, links), avoid, score, certainty);

        void Add(List<Thing> to, Thing thing)
        {
            to.Add(thing);
            parts.Add(thing);
        }
    }

    private bool Allowed(Thing thing, IEnumerable<Thing> parts) => parts.All(p => engine.FindConflict(p, thing) is null);
    private IEnumerable<Link> Links(Thing thing, IEnumerable<Thing> parts, bool creative) =>
        parts.Where(p => p != thing).SelectMany(p => engine.Links(p, thing).Concat(engine.Links(thing, p))).Where(l => creative || l.Sure);
    private static double Noise(Random random) => 0.6 + 0.8 * random.NextDouble();

    private Thing? Best(IEnumerable<Thing> candidates, IReadOnlyList<Thing> parts, IReadOnlyList<Thing> stats, bool creative, Random random, bool needsLink = true)
    {
        Thing? best = null;
        var bestScore = 0.0;
        var used = engine.LinksWithin(parts).GroupBy(l => l.Tag.Id).ToDictionary(g => g.Key, g => g.Count());
        foreach (var candidate in candidates)
        {
            if (parts.Any(candidate.SameSlotAs)) continue;
            var links = Links(candidate, parts, creative).ToList();
            if (needsLink && links.Count == 0) continue;
            if (!Allowed(candidate, parts) || engine.MissingNeeds(candidate, parts.Concat(stats)).Count > 0) continue;
            // New effects make a chain. More of the same effect only makes a pile.
            var score = 0.1 + links.DistinctBy(l => (l.Tag.Id, l.From == candidate)).Sum(l => engine.Strength(l) / (1 + 0.5 * Math.Min(4, used.GetValueOrDefault(l.Tag.Id))));
            if (links.Any(l => l.From == candidate) && links.Any(l => l.To == candidate)) score += 0.3;
            // Something in the build may have been waiting for this.
            score += parts.Count(p => engine.MissingNeeds(p, parts.Concat(stats)).Count > 0 && engine.MissingNeeds(p, parts.Concat(stats).Append(candidate)).Count == 0);
            score *= Noise(random);
            if (score > bestScore) (best, bestScore) = (candidate, score);
        }
        return best;
    }

    private IReadOnlyList<string> StatsFor(Character character, IReadOnlyList<Thing> parts)
    {
        var wanted = parts.SelectMany(t => t.Uses.Concat(t.Needs.Keys)).Select(Advisor.StatFor).OfType<string>().GroupBy(s => s).OrderByDescending(g => g.Count()).Select(g => g.Key);
        // The character's own order first: it was thought through, the rest is counted.
        return (knowledge.Plans.GetValueOrDefault(character.Name)?.Stats.Take(2) ?? []).Concat(wanted).Distinct().Take(5).ToList();
    }

    private static string WeakPoint(IReadOnlyList<Thing> parts, IReadOnlyList<Link> links)
    {
        int Uses(string tag) => links.Where(l => l.Tag.Id == tag).Select(l => l.To).Distinct().Count();
        // From the game's own guide: bosses are immune to slow, stun, nausea and knockback, and from 7:00 on monsters resist them more and more.
        if (Uses("slow") + Uses("knockback") + Uses("launched") >= 2) return "Bosses ignore slow and knockback, and other monsters resist them more from 7:00 on, until they are immune at 20:00 (15:00 in the Void).";
        if (!parts.Any(p => p.Kind == ThingKind.Item && Survival.Any(p.Gives.ContainsKey))) return "Little here keeps you alive. Take survival cards when you get low.";
        if (Uses("kills") >= 3) return "It feeds on kills, so it slows down against a lone boss.";
        if (Uses("unhurt") >= 1) return "One hit switches part of it off.";
        return Uses("group") >= 3 ? "It wants enemies close together. Against scattered ones it loses damage." : "It needs most of its parts before it takes off.";
    }
}
