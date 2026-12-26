using System.Globalization;
using GoNextAdvisor.Core.Advice;

namespace GoNextAdvisor.Core.Evidence;

public enum Outcome { Supported, Against, Untested }
public enum Strength { None, Weak, Medium, Strong }

/// <summary>What the runs say about one claim.</summary>
/// <param name="A">The giving side of a pair, or null for a finding that isn't about a pair.</param>
public sealed record Finding(string Test, string? A, string? B, Outcome Outcome, Strength Strength, int Runs, string Note);

/// <summary>
/// Tests synergies against finished runs. Only the first three kinds can say much from a few runs:
/// exact checks (the log holds both sides of a formula), needs (an item worked although its need wasn't met)
/// and before/after (a jump right after a pickup). With/without compares runs and needs many of them.
/// </summary>
public static class SynergyTests
{
    /// <summary>Runs needed on each side before runs are compared at all.</summary>
    public const int MinimumRuns = 6;
    /// <summary>What level-up cards can raise too, so a build without another source of it still has it.</summary>
    internal static readonly HashSet<string> OnCards = ["crit", "critdmg", "speed", "armor", "thorns", "evasion", "maxhp", "projectiles", "xp", "luck"];
    private const double ShortestRun = 180;
    private const int Shuffles = 10_000;

    /// <param name="characterPairs">Guesses such as Zeus passive with Holy Nova.</param>
    public static IReadOnlyList<Finding> Run(Knowledge knowledge, IReadOnlyList<RunLog> logs, IReadOnlyList<CharacterPair>? characterPairs = null)
    {
        var runs = logs.Where(r => r.IsNormal && r.Seconds >= ShortestRun).ToList();
        return [.. ExactChecks(runs), .. BeforeAfter(runs), .. Needs(knowledge, runs), .. WithWithout(knowledge, runs, characterPairs ?? [])];
    }

    // ---- Exact checks ----

    private static IEnumerable<Finding> ExactChecks(List<RunLog> runs)
    {
        // An item picked up in the last seconds may not be counted yet.
        yield return Exact("Gluttony counts different items and multiplies by its own copies", null, null, runs.Where(r => r.Items.ContainsKey("Gluttony")), r =>
        {
            var late = r.ItemEvents.Where(e => e.Seconds > r.Seconds - 5).Select(e => e.Item).Distinct().Count(i => r.Items.GetValueOrDefault(i) == 1);
            var perItem = 0.06 * r.Items["Gluttony"];
            return (r.Stat("s.gluttonyItemDamageBonus"), perItem * (r.Items.Count - late), perItem * r.Items.Count);
        });

        yield return Exact("Hand Warmer and Boss Music add to attack speed, they don't multiply it", null, null,
            runs.Where(r => r.Stat("s.closeRangeFireRateBonus") > 0), r =>
        {
            // Each bonus only counts while its condition holds: a monster close by, or a boss alive.
            var (fire, close, boss) = (r.Stat("s.fireRateMult"), r.Stat("s.closeRangeFireRateBonus"), r.Stat("s.bossMusicBonus") ?? 0);
            var seen = r.Stat("w0.PlayerAttackRateFactor");
            var best = new[] { fire + close, fire + close + boss, fire, fire + boss }.OrderBy(x => Math.Abs((x - seen) ?? 0)).First();
            return (seen, best, best);
        }, more: "Runs that ended with no monster close show no Hand Warmer bonus, as its text says.");

        yield return Exact("Judgment Arrow turns extra projectiles into a damage factor of 1 + extra projectiles", "Extra Hand", "Judgment Arrow",
            runs.Where(r => r.Weapons.ContainsKey("JudgmentArrow") && r.Stat("s.extraProjectiles") >= 1), r =>
        {
            var slot = Enumerable.Range(0, 4).First(i => r.Stats.GetValueOrDefault($"w{i}") == "JudgmentArrow");
            var factor = 1 + r.Stat("s.extraProjectiles") + r.Stat($"w{slot}.ExtraProjectiles");
            return (r.Stat($"w{slot}.UnusedStatDamageMult"), factor, factor);
        }, Strength.Medium, "It doesn't matter where the projectiles come from. That the damage uses the factor was read from the game's code.");

        yield return Exact("Max HP from Participation Trophy counts for Resting Bitch Face", "Participation Trophy", "Resting Bitch Face",
            runs.Where(r => r.Items.ContainsKey("Resting Bitch Face") && r.Stat("s.participationTrophyHp") > 0), r =>
        {
            // Trophy HP is part of the granted HP, and granted HP is part of the maximum that Thorns use.
            var hp = 100 * r.Stat("s.maxHealthMult") + r.Stat("s.maxHealthBonus") + r.Stat("hpGranted");
            return (r.Stat("hpMax"), hp, hp);
        }, Strength.Medium, "The log shows that Trophy HP is in max HP, and that Resting Bitch Face takes a share of max HP. The Thorns damage itself wasn't isolated.");

        yield return Exact("Verdicta's execution line starts at 15% HP and rises 0.15% per level, up to 30%", null, null, runs.Where(r => r.Character == "Verdicta"), r =>
        {
            var line = Math.Min(0.30, 0.15 + 0.0015 * (r.Stat("lv") - 1) ?? 0);
            return (r.Stat("s.executeBelowFraction"), line, line);
        });

        yield return KillCounter("Snowball", 100, r => r.Stat("s.snowballProcs"), runs);
        yield return KillCounter("Bootleg Excalibur", 400, r => r.Stat("cred.Bootleg Excalibur.critDamageMult") / 0.04, runs);
    }

    private static Finding Exact(string claim, string? a, string? b, IEnumerable<RunLog> runs, Func<RunLog, (double? Seen, double? Low, double? High)> values,
        Strength best = Strength.Strong, string more = "")
    {
        var checkedRuns = runs.Select(values).Where(v => v.Seen is not null && v.Low is not null && v.High is not null).ToList();
        if (checkedRuns.Count == 0) return new(claim, a, b, Outcome.Untested, Strength.None, 0, "No run has the needed values.");
        // The two ends are alternatives, such as with and without a boss alive.
        var right = checkedRuns.Count(v => Close(v.Seen!.Value, v.Low!.Value) || Close(v.Seen.Value, v.High!.Value));
        var note = $"The log's numbers match this in {right} of {checkedRuns.Count} runs ({string.Join("; ", checkedRuns.Select(v => $"seen {N(v.Seen!.Value)}, expected {N(v.Low!.Value)}{(Close(v.Low.Value, v.High!.Value) ? "" : $" or {N(v.High.Value)}")}"))}). {more}".Trim();
        return right == checkedRuns.Count ? new(claim, a, b, Outcome.Supported, best, right, note) : new(claim, a, b, Outcome.Against, Strength.Medium, checkedRuns.Count, note);
    }

    private static bool Close(double a, double b) => Math.Abs(a - b) <= 0.005 * Math.Max(1, Math.Abs(b));

    // If only some kills counted, the counter would be behind the run's kills.
    private static Finding KillCounter(string item, int every, Func<RunLog, double?> steps, List<RunLog> runs)
    {
        var claim = $"{item} counts every kill, whatever caused it";
        var seen = new List<(double Steps, double Low, double High)>();
        foreach (var run in runs.Where(r => r.Items.GetValueOrDefault(item) == 1))
        {
            if (run.PickedUpAt(item) is not { } at || steps(run) is not { } count) continue;
            var low = run.Minutes.Where(m => m.Start >= at).Sum(m => m.Kills);
            var high = run.Minutes.Where(m => m.End > at).Sum(m => m.Kills);
            seen.Add((Math.Round(count), Math.Floor(low / every), Math.Floor(high / every)));
        }
        if (seen.Count == 0) return new(claim, null, null, Outcome.Untested, Strength.None, 0, "No run has one copy and a pickup time.");
        var right = seen.Count(s => s.Steps >= s.Low && s.Steps <= s.High);
        var note = $"Steps counted: {string.Join("; ", seen.Select(s => $"{s.Steps:0}, all kills since the pickup give {s.Low:0} to {s.High:0}"))}.";
        return new(claim, null, null, right == seen.Count ? Outcome.Supported : Outcome.Against, right == seen.Count ? Strength.Strong : Strength.Medium, seen.Count, note);
    }

    // ---- Before and after a pickup ----

    private static IEnumerable<Finding> BeforeAfter(List<RunLog> runs)
    {
        const string yoyo = "Cursed Yo-Yo", trophy = "Participation Trophy";
        const string claim = "Cursed Yo-Yo's rebounds count as hits taken";
        // The same jump is measured around every other pickup too. A real effect has to stand out from those.
        var jumps = (from run in runs
                     from e in run.ItemEvents.Where(e => !e.IsLoss).DistinctBy(e => e.Item)
                     let rates = HitsAround(run, e.Seconds)
                     where rates is not null
                     select (run, e.Item, e.Seconds, rates.Value.Before, rates.Value.After, Jump: (rates.Value.After + 1) / (rates.Value.Before + 1))).ToList();
        var own = jumps.Where(j => j.Item == yoyo).ToList();
        if (own.Count == 0)
        {
            yield return new(claim, null, null, Outcome.Untested, Strength.None, 0, "No run has a pickup time with 3 minutes on both sides.");
            yield break;
        }
        // Pickups near a Yo-Yo see the same jump, so they are not a fair comparison.
        var others = jumps.Where(j => !j.run.ItemEvents.Any(e => e.Item == yoyo && Math.Abs(e.Seconds - j.Seconds) < 360)).ToList();
        var smallest = own.Min(o => o.Jump);
        var higher = others.Count(o => o.Jump >= smallest);
        var rate = $"Hits taken per minute went {string.Join("; ", own.Select(o => $"from {N(o.Before)} to {N(o.After)}"))}. {higher} of {others.Count} other pickups show a jump as big as the smallest of these.";
        var supported = smallest >= 3 && others.Count >= 20 && higher <= others.Count / 20;
        yield return new(claim, null, null, supported ? Outcome.Supported : smallest < 1.5 ? Outcome.Against : Outcome.Untested,
            supported ? Strength.Strong : smallest < 1.5 ? Strength.Weak : Strength.None, own.Count, rate);

        var fed = own.Where(o => o.run.Items.ContainsKey(trophy) && o.run.PickedUpAt(trophy) is { } at && at > o.Seconds).Select(o =>
        {
            // Each trophy can pay at most once every 5 s: 0.5% of the starting HP per copy.
            var most = o.run.ItemEvents.Where(e => e.Item == trophy).Sum(e => (e.IsLoss ? -1 : 1) * (o.run.Seconds - e.Seconds) / 5) * 0.5 * (o.run.Stat("s.maxHealthMult") ?? 1);
            return (Gained: o.run.Stat("s.participationTrophyHp") ?? 0, Most: most, Without: most * Math.Min(1, o.Before / 12));
        }).ToList();
        if (fed.Count == 0) yield break;
        var works = supported && fed.All(f => f.Gained > 2 * f.Without);
        yield return new("Cursed Yo-Yo feeds Participation Trophy", yoyo, trophy, works ? Outcome.Supported : Outcome.Untested, works ? Strength.Strong : Strength.None, fed.Count,
            $"Yo-Yo rebounds count as hits taken. {string.Join(" ", fed.Select(f => $"The trophies gave {N(f.Gained)} max HP, about {f.Gained / f.Most:0%} of the most they can give, against at most {N(f.Without)} at the hit rate from before the Yo-Yo."))} Runs: {fed.Count}.");
    }

    private static (double Before, double After)? HitsAround(RunLog run, double at)
    {
        var before = run.Minutes.Where(m => m.End <= at && m.Length >= 30).TakeLast(3).ToList();
        var after = run.Minutes.Where(m => m.Start >= at && m.Length >= 30).Take(3).ToList();
        return before.Count < 3 || after.Count < 3 ? null : (PerMinute(before), PerMinute(after));
        static double PerMinute(List<RunMinute> minutes) => 60 * minutes.Sum(m => m.HitsTaken) / minutes.Sum(m => m.Length);
    }

    // ---- Items that "do nothing without" something ----

    private static IEnumerable<Finding> Needs(Knowledge knowledge, List<RunLog> runs)
    {
        foreach (var item in knowledge.Items.Values.Where(i => i.Needs.Count > 0))
            foreach (var (tag, count) in item.Needs)
            {
                // The game lists damage only for some items, so only damage that is there proves anything.
                var worked = runs.Where(r => r.ItemDamage.GetValueOrDefault(item.Name) > 0).ToList();
                if (worked.Count == 0) continue;
                var name = knowledge.Tags[tag].Name;
                var sources = worked.Select(r => (Run: r, Things: Held(knowledge, r).Where(t => t != item && (t.Gives.ContainsKey(tag) || t.MaybeGives.ContainsKey(tag))).ToList())).ToList();
                foreach (var (run, _) in sources.Where(s => s.Things.Count < count).Take(1))
                    yield return new($"{item.Name} does nothing without {name}", null, null, Outcome.Against, Strength.Strong, sources.Count(s => s.Things.Count < count),
                        $"It dealt {Big(run.ItemDamage[item.Name])} damage with too few of the {name} sources that the effects map knows. So the map misses a source, or the need is wrong.");
                foreach (var group in sources.Where(s => count == 1 && s.Things.Count == 1).GroupBy(s => s.Things[0]))
                    yield return new($"{group.Key.Name} gives the {name} that {item.Name} needs", group.Key.Name, item.Name, Outcome.Supported, Strength.Medium, group.Count(),
                        $"{item.Name} dealt {Big(group.Sum(s => s.Run.ItemDamage[item.Name]))} damage, and {group.Key.Name} was the only {name} source held. Runs: {group.Count()}. This shows that the pair works, not how much it adds.");
            }
    }

    private static IEnumerable<Thing> Held(Knowledge knowledge, RunLog run) =>
        run.Items.Keys.Select(i => knowledge.Items.GetValueOrDefault(i)).Concat(run.Weapons.Keys.Select(w => knowledge.Weapons.GetValueOrDefault(w))).OfType<Thing>();

    // ---- Runs with a pair against runs without it ----

    private static IEnumerable<Finding> WithWithout(Knowledge knowledge, List<RunLog> runs, IReadOnlyList<CharacterPair> characterPairs)
    {
        var engine = new SynergyEngine(knowledge);
        var tested = new List<(string From, Thing To, int With, int Without, double Ratio, double P)>();
        foreach (var to in knowledge.All)
        {
            // Compared as a share of the run's weapon damage, because total damage mostly shows how long the run was.
            var shares = runs.Select(r => (Run: r, Share: LogShare(to, r))).Where(s => s.Share is not null).Select(s => (s.Run, Share: s.Share!.Value)).ToList();
            if (shares.Count == 0) continue;
            var partners = knowledge.All.Where(f => engine.Links(f, to).Count > 0).Select(f => (f.Name, Has: (Func<RunLog, bool>)(r => Holds(r, f))))
                .Concat(characterPairs.Where(p => p.B == to.Name).Select(p => (p.A, Has: (Func<RunLog, bool>)(r => IsCharacter(r, p.A)))));
            foreach (var (from, has) in partners)
            {
                var with = shares.Where(s => has(s.Run)).Select(s => s.Share).ToList();
                var without = shares.Where(s => !has(s.Run)).Select(s => s.Share).ToList();
                if (with.Count == 0) continue;
                if (with.Count < MinimumRuns || without.Count < MinimumRuns)
                {
                    yield return new($"{to.Name} deals a bigger share with {from}", from, to.Name, Outcome.Untested, Strength.None, with.Count,
                        $"{with.Count} runs with and {without.Count} without. At least {MinimumRuns} of each are needed.");
                    continue;
                }
                tested.Add((from, to, with.Count, without.Count, Math.Exp(with.Average() - without.Average()), PermutationP(with, without)));
            }
        }

        // With hundreds of pairs, some look good by luck. Benjamini-Hochberg keeps false hits to about 1 in 10.
        var order = tested.OrderBy(t => t.P).ToList();
        var passed = order.FindLastIndex(t => t.P <= 0.10 * (order.IndexOf(t) + 1) / order.Count);
        for (var i = 0; i < order.Count; i++)
        {
            var t = order[i];
            var clear = i <= passed;
            yield return new($"{t.To.Name} deals a bigger share with {t.From}", t.From, t.To.Name,
                !clear ? Outcome.Untested : t.Ratio > 1 ? Outcome.Supported : Outcome.Against, clear ? Strength.Weak : Strength.None, t.With + t.Without,
                $"{N(t.Ratio)}x the share of damage in {t.With} runs with it, against {t.Without} without (p = {t.P:0.###}). {(clear ? "Runs differ in other ways too, so this is a hint and not proof." : "Too close to chance.")}");
        }
    }

    private static bool Holds(RunLog run, Thing thing) => thing.Kind == ThingKind.Weapon ? run.Weapons.ContainsKey(thing.Key) : run.Items.ContainsKey(thing.Key);

    // Every run with a character has both the passive and the active, so runs can't tell those two apart.
    private static bool IsCharacter(RunLog run, string ability) => ability == $"{run.Character} passive" || ability == $"{run.Character} active";

    private static double? LogShare(Thing thing, RunLog run)
    {
        var weapons = run.WeaponDamage.Values.Sum();
        var (damage, size) = thing.Kind == ThingKind.Weapon
            ? (run.WeaponDamage.GetValueOrDefault(thing.Key), run.Weapons.GetValueOrDefault(thing.Key))
            : (run.ItemDamage.GetValueOrDefault(thing.Key), run.Items.GetValueOrDefault(thing.Key));
        return damage > 0 && size > 0 && weapons > 0 ? Math.Log(damage / weapons / size) : null;
    }

    /// <summary>How often a random split of the same runs differs at least this much.</summary>
    internal static double PermutationP(IReadOnlyList<double> with, IReadOnlyList<double> without)
    {
        var all = with.Concat(without).ToArray();
        var total = all.Sum();
        double Difference(double sum) => Math.Abs(sum / with.Count - (total - sum) / without.Count);
        var seen = Difference(with.Sum()) - 1e-12;
        var random = new Random(1);
        var asBig = 0;
        for (var i = 0; i < Shuffles; i++)
        {
            random.Shuffle(all);
            if (Difference(all.Take(with.Count).Sum()) >= seen) asBig++;
        }
        return (asBig + 1.0) / (Shuffles + 1);
    }

    private static string N(double value) => value.ToString(Math.Abs(value) < 100 ? "0.##" : "0", CultureInfo.InvariantCulture);
    private static string Big(double value) => value >= 1e9 ? $"{N(value / 1e9)} billion" : value >= 1e6 ? $"{N(value / 1e6)} million" : N(value);
}
