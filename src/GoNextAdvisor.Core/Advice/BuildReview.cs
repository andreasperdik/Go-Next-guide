using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <param name="Worth">What one Common blessing of it does, for example "+10% crit chance: about 9% more damage."</param>
/// <param name="Why">Who in the build wants this stat, or empty.</param>
public sealed record StatTip(Stat Stat, string Worth, string Why);

/// <summary>A held part that does nothing yet.</summary>
/// <param name="Fix">The thing to get that switches it on, or null if no single one does.</param>
public sealed record IdlePart(Thing Thing, IReadOnlyList<string> Needs, Thing? Fix);

/// <summary>Something that a whole build normally has and this one doesn't.</summary>
public sealed record Gap(string Title, string Text, Thing? Fix);

/// <summary>What to do about weapons: level a held one, or get a new one.</summary>
public sealed record WeaponTip(string Name, bool IsNew, string Why);

/// <param name="Target">The build that the player chose, or null.</param>
/// <param name="TargetParts">Its parts, with locked ones swapped out.</param>
public sealed record BuildReview(IReadOnlyList<StatTip> Raise, IReadOnlyList<string> LeaveStats, IReadOnlyList<RankedPick> Items, WeaponTip? Weapon,
    IReadOnlyList<IdlePart> Idle, IReadOnlyList<Conflict> Conflicts, IReadOnlyList<Gap> Gaps, WrittenBuild? Target, IReadOnlyList<Thing> TargetParts, Progress Progress)
{
    /// <summary>The run holds as many weapons as it can, so a missing weapon can't come any more.</summary>
    public bool SlotsFull { get; init; }
}

/// <summary>
/// Looks at a whole build: what is missing, what does nothing, and what to raise. Stats, items and new weapons are put
/// in order by the same <see cref="Advisor"/> that advises on live choices, so the page and the picks agree.
/// </summary>
public sealed class BuildReviewer(Knowledge knowledge, SynergyEngine engine, BuildPlanner planner, Advisor advisor)
{
    public const int StatTips = 5, ItemTips = 5;
    // Long runs with 2 or 3 weapons were strong more often than those with 4, so one more is no way to fix a small thing.
    private const int EnoughWeapons = 3;
    private const int LastCommonTier = 3; // Legendary
    // The first stat changes only when another one is clearly better, or a short boost would turn the advice around.
    private const double Steady = 0.85;

    /// <summary>
    /// What a Common totem blessing gives of each stat, rounded, to compare the stats by. The amounts are from the game's
    /// code, build 27672196: a base amount for each stat, times 0.91.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, double> OrdinaryBonus = new Dictionary<string, double>
    {
        ["damage"] = 0.11, ["attackspeed"] = 0.08, ["critchance"] = 0.09, ["critdamage"] = 0.09, ["lifesteal"] = 0.07, ["elitedamage"] = 0.11,
        ["projectiles"] = 0.9, ["projsize"] = 0.07, ["projspeed"] = 0.07, ["knockback"] = 0.11, ["range"] = 0.08, ["maxhp"] = 23,
        ["armor"] = 0.08, ["evasion"] = 0.1, ["regen"] = 0.8, ["thorns"] = 14, ["movespeed"] = 0.07, ["dashdistance"] = 0.09,
        ["jumps"] = 0.9, ["pickup"] = 0.09, ["xp"] = 0.07, ["gold"] = 0.09, ["chestdrop"] = 0.11, ["luck"] = 0.11,
        ["powerupchance"] = 0.11, ["poweruppower"] = 0.09,
    };

    /// <summary>The game stops these at a fixed value, by its own guide.</summary>
    private static readonly Dictionary<string, double> Caps = new() { ["movespeed"] = 4, ["dashdistance"] = 4 };

    /// <summary>A plan as if a run had just started with it, so it can be reviewed like a run.</summary>
    public static Snapshot AsRun(IReadOnlyCollection<Thing> plan) => new(0, 1, 0, plan.FirstOrDefault(t => t.Character is not null)?.Character, 1, 0, 100, 100,
        Stats.All.ToDictionary(s => s.Key, s => s.Field.EndsWith("Mult", StringComparison.Ordinal) || s.Key == "pickup" ? 1.0 : 0.0),
        plan.Where(t => t.Kind == ThingKind.Weapon).Select((w, i) => new HeldWeapon(i + 1, w.Key, w.Name, 1, 50, 10, 0.05, 0, 1, 0)).ToList(),
        plan.Where(t => t.Kind == ThingKind.Item).Select(i => new HeldItem(i.Name, i.Tier, 1)).ToList(), null, null);

    /// <summary>
    /// A plan in the middle of an ordinary run, with what cards and totems have brought by then. Measured on public solo
    /// runs: halfway between the middle run of 12 to 19 minutes and the middle run of 25 to 35 minutes.
    /// </summary>
    public static Snapshot MidRun(IReadOnlyCollection<Thing> plan)
    {
        var start = AsRun(plan);
        return start with
        {
            Level = 53, Health = 200, MaxHealth = 200,
            Stats = new Dictionary<string, double>(start.Stats)
            {
                ["damage"] = 2.4, ["attackspeed"] = 1.4, ["critchance"] = 0.7, ["critdamage"] = 2, ["xp"] = 1.65, ["luck"] = 1.8, ["gold"] = 1.6, ["elitedamage"] = 1.4, ["chestdrop"] = 0.24, ["pickup"] = 1.3,
                ["regen"] = 3.3, ["lifesteal"] = 0.35, ["armor"] = 0.28, ["evasion"] = 0.3, ["projectiles"] = 1.9, ["movespeed"] = 1.25,
            },
        };
    }

    /// <param name="firstStat">The stat that came first last time, or null.</param>
    /// <param name="live">False before a run, when switched off things can still be switched on.</param>
    public BuildReview Review(Snapshot run, string? firstStat = null, bool live = true)
    {
        var build = advisor.BuildOf(run);
        var character = run.Character is { } name ? knowledge.Characters.GetValueOrDefault(name) : null;
        bool Usable(Thing thing) => planner.Collection is not { } mine || (character is null ? mine.Has(thing) && !(live && mine.IsOff(thing)) : live ? mine.CanAppear(thing, character) : mine.Has(thing, character));

        var slots = live ? advisor.SlotsOf(run) : SynergyEngine.WeaponSlots;
        var stats = RankStats(run, firstStat);
        var items = knowledge.Items.Values.Where(i => i.Tier <= LastCommonTier && Usable(i)).ToList();
        var ranked = advisor.Advise(new Offer(items.Select((item, n) => new OfferedCard(item.Name, item.Description, item.Tier, CardKind.Item, NoAmounts) { Position = n + 1 }).ToList(), 0, 0) { Kind = ChoiceKind.Vault }, run)
            .Picks.Where(p => p.Score > 0).ToList();
        var parts = advisor.Target is { } target ? planner.Adapt(knowledge.Characters[target.Character], PartsOf(target), target.Avoid).Parts : [];

        var idle = build.Select(t => (Thing: t, Needs: engine.MissingNeeds(t, build))).Where(t => t.Needs.Count > 0).Select(t => new IdlePart(t.Thing, t.Needs,
            items.Concat(knowledge.Weapons.Values.Where(w => run.Weapons.Count < Math.Min(EnoughWeapons, slots) && Usable(w) && (parts.Count == 0 || parts.Any(w.SameSlotAs)))).Where(c => !build.Any(c.SameSlotAs))
                .Where(c => engine.MissingNeeds(t.Thing, build.Append(c)).Count == 0).Select(c => engine.FitFor(c, build)).Where(f => !f.DoesNothing && f.Conflicts.Count == 0 && !Avoided(f.Thing))
                // A part of the chosen build is wanted anyway. After that, an item is easier to find than a weapon is to level.
                .OrderByDescending(f => parts.Any(f.Thing.SameSlotAs)).ThenBy(f => f.Thing.Kind == ThingKind.Weapon).ThenByDescending(f => f.Value).FirstOrDefault()?.Thing)).ToList();

        return new BuildReview(stats.Take(StatTips).Select(s => TipFor(s, build)).ToList(), stats.Count > 12 ? stats.Where(s => advisor.Target?.Stats.Contains(s.Stat.Key) != true).TakeLast(4).Select(s => s.Stat.Name).ToList() : [],
            ranked.Take(ItemTips).Select(Tidy).ToList(), WeaponFor(run, build, Usable), idle, engine.ConflictsWithin(build), live ? GapsOf(run, build, ranked) : [],
            advisor.Target, parts, planner.ProgressOf(parts, build)) { SlotsFull = live && run.Weapons.Count >= slots };
    }

    private bool Avoided(Thing thing) => advisor.Target?.Avoid.Contains(thing.Name) == true;

    private static readonly IReadOnlyDictionary<string, double> NoAmounts = new Dictionary<string, double>();

    private IReadOnlyList<Thing> PartsOf(WrittenBuild build) =>
        [.. build.Weapons.Select(n => knowledge.Weapons.Values.First(w => w.Name == n)), .. build.Items.Select(n => knowledge.Items[n])];

    /// <summary>Next to a real reason, "nothing works with it yet" only confuses.</summary>
    private static RankedPick Tidy(RankedPick pick) =>
        pick.Reasons.Count > 1 ? pick with { Reasons = pick.Reasons.Where(r => !r.StartsWith("Nothing in your build", StringComparison.Ordinal)).ToList() } : pick;

    private List<(Stat Stat, string Worth)> RankStats(Snapshot run, string? firstStat)
    {
        var open = Stats.All.Where(s => !Caps.TryGetValue(s.Key, out var cap) || run.Stats.GetValueOrDefault(s.Key) < cap).Where(s => s.Key != "critchance" || !new DamageModel(run).CritFull).ToList();
        var picks = advisor.Advise(new Offer(open.Select((s, i) => new OfferedCard(s.Name, $"+{s.Format(OrdinaryBonus[s.Key])} {s.Name}", 0, CardKind.Stat,
            new Dictionary<string, double> { [s.Key] = OrdinaryBonus[s.Key] }) { Position = i + 1 }).ToList(), 0, 0), run).Picks.ToList();
        var ranked = picks.Select(p => (Stat: open[p.Position - 1], p.Score, Worth: p.Reasons[0].Replace(" hp", " HP").Replace("xp gain", "XP gain"))).ToList();
        var last = ranked.FindIndex(r => r.Stat.Key == firstStat);
        if (last > 0 && ranked[last].Score >= Steady * ranked[0].Score)
        {
            var keep = ranked[last];
            ranked.RemoveAt(last);
            ranked.Insert(0, keep);
        }
        return ranked.Select(r => (r.Stat, r.Worth)).ToList();
    }

    private StatTip TipFor((Stat Stat, string Worth) ranked, IReadOnlyList<Thing> build)
    {
        var why = new List<string>();
        if (Advisor.StatTags.GetValueOrDefault(ranked.Stat.Key) is { } tag && build.Where(t => t.Wants(tag)).Select(t => t.Name).ToList() is { Count: > 0 } users)
            why.Add($"{(users.Count > 3 ? $"{users[0]}, {users[1]} and {users.Count - 2} more" : Names(users))} {(users.Count == 1 ? "uses" : "use")} it.");
        if (advisor.Target is { } target && target.Stats.Contains(ranked.Stat.Key)) why.Add($"{target.Name} wants it.");
        return new StatTip(ranked.Stat, ranked.Worth, string.Join(" ", why.Select(w => char.ToUpperInvariant(w[0]) + w[1..])));
    }

    private static string Names(List<string> names) => names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";

    private WeaponTip? WeaponFor(Snapshot run, IReadOnlyList<Thing> build, Func<Thing, bool> usable)
    {
        if (advisor.Target is { } target)
        {
            var wanted = target.Weapons.Select(n => knowledge.Weapons.Values.First(w => w.Name == n)).ToList();
            if (run.Weapons.Count < advisor.SlotsOf(run) && wanted.FirstOrDefault(w => !build.Any(w.SameSlotAs)) is { } missing)
                return new WeaponTip(missing.Name, true, target.Why?.GetValueOrDefault(missing.Name) is { Length: > 0 } why ? why : $"It is a weapon of {target.Name}, the build you chose.");
            // Without the main weapon, the next weapon of the build comes before one from outside it.
            var best = wanted.Select((w, place) => (Held: run.Weapons.FirstOrDefault(h => knowledge.HeldWeapon(h.Name, h.Type) is { } held && held.SameSlotAs(w)), Place: place)).FirstOrDefault(w => w.Held is not null);
            if (best.Held is { } main)
                return new WeaponTip(main.Name, false, best.Place == 0 ? $"It is the main weapon of {target.Name}, so its levels help most." : $"It is a weapon of {target.Name}, the build you chose.");
        }
        // From two weapons on, levels come first.
        if (run.Weapons.Count >= 2)
        {
            var all = run.Weapons.Sum(w => w.Damage);
            if (all <= 0) return null;
            var most = run.Weapons.MaxBy(w => w.Damage)!;
            return new WeaponTip(most.Name, false, $"It did {most.Damage / all * 100:0}% of your weapon damage, so its upgrades help most.");
        }
        var free = knowledge.Weapons.Values.Where(w => usable(w) && !build.Any(w.SameSlotAs)).ToList();
        var picks = advisor.Advise(new Offer(free.Select((w, i) => new OfferedCard(w.Name, w.Description, 0, CardKind.Weapon, NoAmounts) { Position = i + 1 }).ToList(), 0, 0), run).Picks;
        return picks.Count == 0 ? null : new WeaponTip(picks[0].Name, true, picks[0].Reasons[0]);
    }

    private IReadOnlyList<Gap> GapsOf(Snapshot run, IReadOnlyList<Thing> build, IReadOnlyList<RankedPick> ranked)
    {
        double Now(string stat) => run.Stats.GetValueOrDefault(stat);
        bool Gives(params string[] tags) => build.Any(t => t.Kind != ThingKind.Player && tags.Any(t.Gives.ContainsKey));
        Thing? Best(params string[] tags) => ranked.Select(p => knowledge.Items[p.Name]).Where(i => !build.Contains(i) && !Avoided(i) && tags.Any(i.Gives.ContainsKey)).OrderBy(i => engine.FitFor(i, build).Conflicts.Count > 0).FirstOrDefault();
        var gaps = new List<Gap>();
        if (Now("lifesteal") <= 0 && !Gives("heal")) gaps.Add(new("No healing", "Only your slow HP regen brings health back.", Best("heal")));
        if (Now("armor") < 0.15 && Now("evasion") < 0.15 && !Gives("shield", "armor", "evasion")) gaps.Add(new("Little defence", "You have almost no armor or evasion, and no shield.", Best("armor", "evasion", "shield")));
        if (Now("xp") <= 1 && !Gives("xp")) gaps.Add(new("Slow levels", "Nothing raises your XP, and early XP pays back over the whole run.", Best("xp")));
        return gaps;
    }
}
