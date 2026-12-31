using System.Text.RegularExpressions;

namespace GoNextAdvisor.Core.Advice;

public sealed partial class Advisor
{
    // A missing part comes before anything else, unless health is low. More copies of a part only get a small lead.
    private const double MissingPart = 2.5, AnotherCopy = 0.15, PartWhenHurt = 0.05, Avoided = -0.3;
    // What a stat is worth on top when the build is made for it.
    private const double WantedStat = 0.5;
    private const double BuildLink = 0.03;
    // In a copy of a run: what the run held besides its core, what is still short of the run's copies, and what is past them.
    private const double AlsoHeld = 0.5, ShortOfCopies = 0.4, PastCopies = 0.02;
    // A part that the copied run only got on a later map than this one.
    private const double LaterMap = 0.4;
    private const double LowHealth = 1.5;

    private (WrittenBuild? Build, IReadOnlyList<Thing> Parts) _chosen;

    /// <summary>The chosen build's weapons, items and rare items, with what its character can do.</summary>
    internal IReadOnlyList<Thing> ChosenParts()
    {
        if (Target is not { } build) return [];
        if (_chosen.Build == build) return _chosen.Parts;
        List<Thing> parts = [.. build.Weapons.Select(n => knowledge.Weapons.Values.FirstOrDefault(w => w.Name == n)).OfType<Thing>(),
            .. build.Items.Concat(build.Rare).Concat(build.Also ?? []).Select(n => knowledge.Items.GetValueOrDefault(n)).OfType<Thing>()];
        if (knowledge.Characters.GetValueOrDefault(build.Character) is { } character)
            parts.AddRange([knowledge.Abilities[character.PassiveKey], knowledge.Abilities[character.ActiveKey]]);
        _chosen = (build, parts);
        return parts;
    }

    private bool Wanted(string stat) => Target?.Stats.Contains(stat) == true;

    /// <summary>What a gain is worth, with more weight if the chosen build wants the stat.</summary>
    private Gain ForBuild(string stat, Gain gain, DamageModel model) => gain * (1 + WantedStat * Weight(stat, gain, model));

    /// <summary>How much the chosen build wants the stat, 0 to 1. Crit chance above 100% is crit damage, so it counts as that.</summary>
    private double Weight(string stat, Gain gain, DamageModel model)
    {
        double Of(string key) => Wanted(key) ? 1 : 0;
        if (stat != CritChance || gain.Attack < 0) return Of(stat);
        var room = model.CritRoom();
        return room * Of(CritChance) + (1 - room) * Of("critdamage");
    }

    private const string CritChance = "critchance";

    /// <summary>An effect the build has enough of: with 100% crit chance, more crits can't come.</summary>
    private static string? Enough(DamageModel model) => model.CritFull ? StatTags[CritChance] : null;

    /// <summary>What to say about crit chance that mostly lands above 100%, or null.</summary>
    private static string? CritNote(double amount, DamageModel model) => amount <= 0 || model.CritRoom(amount) >= 0.5 ? null
        : "Your hits already crit nearly every time, so more crit chance only counts as the same amount of crit damage.";

    /// <summary>The written reason without the sentences on what other players hold, because that is no reason to pick something.</summary>
    internal static string ForPick(string? why) => string.Join(" ", Sentence().Split(why ?? "").Where(s => !OtherPlayers().IsMatch(s)));

    [GeneratedRegex(@"(?<=[.!?])\s+(?=[A-Z+])")]
    private static partial Regex Sentence();
    [GeneratedRegex("strong run|top run|top player|leaderboard", RegexOptions.IgnoreCase)]
    private static partial Regex OtherPlayers();

    /// <summary>What the chosen build makes of a choice.</summary>
    /// <param name="stats">The stats that it raises.</param>
    /// <param name="held">How many the player already holds.</param>
    private (BuildRole Place, double Bonus, string? Reason) PlaceOf(Thing thing, IEnumerable<string> stats, int held, DamageModel model)
    {
        if (Target is not { } build) return (BuildRole.None, 0, null);
        var why = ForPick(build.Why?.GetValueOrDefault(thing.Name));
        if (build.Avoid.Contains(thing.Name)) return (BuildRole.Outside, Avoided, $"{build.Name}, the build you chose, avoids it. {why}".Trim());
        var parts = ChosenParts();
        if (parts.Any(thing.SameSlotAs) && held == 0 && model.CritFull && thing.Kind == ThingKind.Item && thing.Conditional.Count == 0 && thing.Stats.Count == 1 && thing.Stats.ContainsKey(CritChance))
            return (BuildRole.Part, 0, $"It is part of {build.Name}, but your hits already crit nearly every time, so it can wait.");
        if (parts.Any(thing.SameSlotAs))
        {
            var also = build.Also?.Contains(thing.Name) == true;
            var total = build.Copies?.GetValueOrDefault(thing.Name) ?? 0;
            // Where the run's maps are known, what it had by the end of this map comes first.
            var stage = total > 0 && build.Maps is { } maps && model.Map <= maps.Count ? maps[model.Map - 1] : null;
            var now = stage?.Items.GetValueOrDefault(thing.Name) ?? 0;
            var goal = now > held ? now : total;
            var bonusForPart = held == 0 ? also ? AlsoHeld : MissingPart
                : total == 0 ? AnotherCopy
                : held < goal ? AnotherCopy + ShortOfCopies * (also ? 0.25 : 1) * (goal - held) / goal : PastCopies;
            if (stage is not null && now == 0) bonusForPart *= LaterMap;
            if (stage is not null && now > 0) why = $"By the end of map {model.Map} the run had {now} of it.";
            else if (stage is not null) why = $"The run didn't have it yet by the end of map {model.Map}. It ended with {total}.";
            else if (also) why = $"The run had {total}.";
            return (BuildRole.Part, model.Urgency >= LowHealth ? PartWhenHurt : bonusForPart, $"It is part of {build.Name}, the build you chose. {why}".Trim());
        }

        // Worth many copies here without being a part, so it counts as a further copy does.
        if (build.Stack?.Contains(thing.Name) == true && !(model.CritFull && thing.Stats.Count == 1 && thing.Stats.ContainsKey(CritChance)))
            return (BuildRole.Feeds, AnotherCopy, $"{build.Name}, the build you chose, stacks it: more copies keep paying off.");

        var fit = engine.FitFor(thing, parts, Enough(model));
        var bonus = fit.DoesNothing ? 0 : BuildLink * Math.Clamp(fit.Value, -2, 3);
        if (stats.FirstOrDefault(s => Wanted(s) && !(s == CritChance && model.CritFull)) is { } stat) return (BuildRole.Feeds, bonus, $"{build.Name}, the build you chose, wants {Game.Stats.ByKey[stat].Name.ToLowerInvariant()}.");
        // Only what the choice gives to the build counts. That it would profit from the build doesn't make it serve the build.
        if (fit.Links.FirstOrDefault(l => l.From == thing && l.Sure) is { } link) return (BuildRole.Feeds, bonus, link.Explanation);
        return (BuildRole.Outside, bonus, null);
    }

    /// <summary>Says so when even the best choice doesn't serve the chosen build.</summary>
    private PickAdvice WithBuildNote(PickAdvice advice)
    {
        if (Target is not { } build || advice.TakeAll || advice.SuggestReroll || advice.Picks.Count == 0 || !advice.TakeOne && !advice.Picks[0].TooExpensive || advice.Picks[0].InBuild != BuildRole.Outside) return advice;
        var note = advice.Picks.All(p => p.InBuild is BuildRole.Outside) && advice.Picks.Count > 1 ? $"Nothing here belongs to {build.Name} or feeds it." : $"It is outside {build.Name}, the build you chose.";
        return advice with { Confidence = $"{advice.Confidence} {note}".Trim() };
    }
}
