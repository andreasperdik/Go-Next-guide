using System.Globalization;
using System.Text.RegularExpressions;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <param name="Reasons">At most three, most important first.</param>
/// <param name="Basis">What the advice rests on, for example "Based on the item text, not tested".</param>
public sealed record RankedPick(string Name, string Description, int Tier, double Score, IReadOnlyList<string> Reasons, string Basis);

/// <param name="Headline">The whole advice in one line.</param>
public sealed record PickAdvice(string Headline, IReadOnlyList<RankedPick> Picks, bool SuggestReroll);

/// <summary>Puts picks in order for a build and says why.</summary>
public sealed partial class Advisor(Knowledge knowledge, SynergyEngine engine)
{
    // Below this, the first two picks are called equal.
    private const double Close = 0.03;
    private const double Weak = 0.025;
    private const string Gluttony = "Gluttony";
    private const double GluttonyPerItem = 0.06;

    public Goal Goal { get; set; } = Goal.Balanced;
    public bool Creative { get; set; } = true;
    /// <summary>The whole build this run is heading for. Picks that belong to it count a little more, so advice doesn't change direction every level.</summary>
    public WrittenBuild? Target { get; set; }

    /// <summary>
    /// The build as things with effects. High stats count as a source too: 30% crit chance from cards
    /// feeds Hot Take as well as an item does.
    /// </summary>
    public IReadOnlyList<Thing> BuildOf(Snapshot run)
    {
        var things = run.Items.Select(i => knowledge.Items.GetValueOrDefault(i.Name)).OfType<Thing>()
            .Concat(run.Weapons.Select(w => knowledge.HeldWeapon(w.Name, w.Type)).OfType<Thing>()).ToList();
        if (run.Character is { } name && knowledge.Characters.GetValueOrDefault(name) is { } character)
            things.AddRange([knowledge.Abilities[character.PassiveKey], knowledge.Abilities[character.ActiveKey]]);
        var player = new Thing { Key = "@stats", Name = "your current stats", Kind = ThingKind.Player };
        foreach (var (stat, from, tag) in StatSources)
            if (run.Stats.TryGetValue(stat, out var value) && value >= from) knowledge.AddGives(player.Gives, tag);
        if (player.Gives.Count > 0) things.Add(player);
        return things;
    }

    private static readonly (string Stat, double From, string Tag)[] StatSources =
    [
        ("critchance", 0.2, "crit"), ("critdamage", 1.5, "critdmg"), ("armor", 0.15, "armor"), ("evasion", 0.15, "evasion"),
        ("thorns", 1, "thorns"), ("movespeed", 1.2, "speed"), ("lifesteal", 0.1, "heal"), ("luck", 0.5, "luck"),
    ];

    /// <summary>What a stat card gives, so that a Thorns card can feed Personal Space.</summary>
    private static readonly Dictionary<string, string> StatTags = new()
    {
        ["damage"] = "bighit", ["attackspeed"] = "hits", ["projectiles"] = "projectiles", ["critchance"] = "crit", ["critdamage"] = "critdmg",
        ["projsize"] = "size", ["range"] = "range", ["knockback"] = "knockback", ["maxhp"] = "maxhp", ["regen"] = "heal", ["armor"] = "armor",
        ["evasion"] = "evasion", ["lifesteal"] = "heal", ["thorns"] = "thorns", ["movespeed"] = "speed", ["jumps"] = "airtime",
        ["xp"] = "xp", ["gold"] = "gold", ["luck"] = "luck", ["chestdrop"] = "chests", ["poweruppower"] = "powerups", ["powerupchance"] = "powerups",
    };

    /// <summary>The stat to take for an effect, or null if no stat card gives it.</summary>
    internal static string? StatFor(string tag) => StatTags.FirstOrDefault(s => s.Value == tag).Key;

    public PickAdvice AdviseCards(Offer offer, Snapshot run)
    {
        var build = BuildOf(run);
        var model = new DamageModel(run);
        return Conclude(offer.Cards.Select(c => ScoreCard(c, run, build, model)), offer.Rerolls);
    }

    /// <summary>Puts items in order for a build, for example for "what if" questions.</summary>
    public PickAdvice AdviseItems(IEnumerable<Thing> items, IReadOnlyCollection<Thing> build, Snapshot? run)
    {
        var model = new DamageModel(run);
        return Conclude(items.Select(i => ScoreItem(i, build, model, run?.Items.FirstOrDefault(h => h.Name == i.Name)?.Count ?? 0, run)), 0);
    }

    private RankedPick ScoreItem(Thing item, IReadOnlyCollection<Thing> build, DamageModel model, int held, Snapshot? run)
    {
        if (item.MaxUseful is { } max && held >= max)
            return new(item.Name, item.Description, item.Tier, -1, [$"You already hold {held}. More copies do nothing."], "Based on the item text");

        var fit = engine.FitFor(item, build);
        if (fit.DoesNothing)
            return new(item.Name, item.Description, item.Tier, -0.5, [$"Does nothing yet: it needs {string.Join(" and ", fit.MissingNeeds)}."], "Based on the item text, not tested");

        var gain = item.Stats.Aggregate(new Gain(), (g, s) => g + model.Of(s.Key, s.Value));
        foreach (var bonus in item.Conditional) gain += model.Of(bonus.Stat, bonus.Amount) * Share(bonus.Tag, item, build);
        // Gluttony counts different items, so a new item beats a second copy.
        var feedsGluttony = held == 0 && build.Any(t => t.Key == Gluttony);
        if (feedsGluttony) gain += model.Of("damage", GluttonyPerItem * (run?.Items.FirstOrDefault(i => i.Name == Gluttony)?.Count ?? 1));
        // Finished runs show 6% x copies x different items, so a second copy counts every item again.
        if (item.Key == Gluttony) gain += model.Of("damage", GluttonyPerItem * ((run?.Items.Count ?? build.Count(t => t.Kind == ThingKind.Item)) + (held == 0 ? 1 : 0)));
        // A link whose effect is already in the gain must not count twice.
        var counted = item.Conditional.Select(c => c.Tag).ToHashSet();
        var extra = fit.Links.Where(l => !(l.To == item && counted.Contains(l.Tag.Id))).ToList();
        var linkShare = fit.Links.Count == 0 ? 1 : (double)extra.Count / fit.Links.Count;
        var score = gain.Total(Goal) + (Creative ? 0.10 : 0.05) * (fit.Value > 0 ? fit.Value * linkShare : fit.Value) + 0.01 * item.Tier;
        var reasons = Reasons(fit, gain, item.Stats);
        if (feedsGluttony) reasons.Insert(0, "Gluttony gives +6% damage for each different item, and this one is new.");
        return new(item.Name, item.Description, item.Tier, score, reasons.Take(3).ToList(), Basis(fit));
    }

    /// <summary>The share of hits, or of time, in which a conditional bonus works.</summary>
    private double Share(string tag, Thing item, IEnumerable<Thing> build)
    {
        var baseline = knowledge.AlwaysAvailable.GetValueOrDefault(tag);
        var things = build.Append(item).ToList();
        if (things.Any(t => t.Gives.ContainsKey(tag))) return Math.Max(0.6, baseline);
        return things.Any(t => t.MaybeGives.ContainsKey(tag)) ? Math.Max(0.4, baseline) : baseline;
    }

    private RankedPick ScoreCard(OfferedCard card, Snapshot run, IReadOnlyList<Thing> build, DamageModel model)
    {
        if (card.Kind == CardKind.Weapon) return ScoreWeaponCard(card, run, build);

        var amounts = new Dictionary<string, double>();
        foreach (var (stat, amount) in card.Amounts)
            if (Confirm(stat, amount, card.Description) is { } real) amounts[stat] = real;
        if (amounts.Count == 0)
            return new(card.Name, card.Description, card.Tier, 0.03 + 0.02 * card.Tier,
                ["The advisor can't put a value on this card yet, so read its text."], "Ranked by rarity only");

        var gain = amounts.Aggregate(new Gain(), (g, a) => g + model.Of(a.Key, a.Value));
        var thing = new Thing { Key = "@card", Name = "This card", Kind = ThingKind.Card, Tier = card.Tier };
        foreach (var stat in amounts.Where(a => a.Value > 0 && StatTags.ContainsKey(a.Key))) knowledge.AddGives(thing.Gives, StatTags[stat.Key]);
        var fit = engine.FitFor(thing, build);
        var score = gain.Total(Goal) + (Creative ? 0.04 : 0.02) * fit.Value;
        var reasons = Reasons(fit, gain, amounts);
        if (Target is { } target && amounts.FirstOrDefault(a => a.Value > 0 && target.Stats.Contains(a.Key)).Key is { } wanted)
        {
            // The first stat on the list matters most.
            score += 0.03 / (1 + target.Stats.ToList().IndexOf(wanted));
            reasons.Insert(0, $"{target.Name}, the build you are closest to, wants {Stats.ByKey[wanted].Name.ToLowerInvariant()}.");
        }
        var basis = amounts.Count < card.Amounts.Count ? "Part of this card could not be valued" : "Card numbers from the game, value estimated";
        return new(card.Name, card.Description, card.Tier, score, reasons.Take(3).ToList(), basis);
    }

    private RankedPick ScoreWeaponCard(OfferedCard card, Snapshot run, IReadOnlyList<Thing> build)
    {
        var held = run.Weapons.FirstOrDefault(w => w.Name.Equals(card.Name, StringComparison.OrdinalIgnoreCase) || w.Type.Equals(card.Name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
        var count = Math.Max(1, run.Weapons.Count);
        const string basis = "Weapon upgrades are not measured yet, so this is a rough estimate from rarity";
        if (held is not null)
        {
            // Without measured damage, every weapon is assumed to do an equal share.
            var score = Math.Log(1 + 0.12 * (1 + 0.6 * card.Tier) / count);
            return new(card.Name, card.Description, card.Tier, score, [$"Levels up {held.Name}, now level {held.Level}."], basis);
        }
        var weapon = knowledge.Weapons.Values.FirstOrDefault(w => w.Name.Equals(card.Name, StringComparison.OrdinalIgnoreCase));
        var fit = weapon is null ? null : engine.FitFor(weapon, build);
        var reasons = new List<string> { run.Weapons.Count < 2 ? "A new weapon for a free slot." : run.Weapons.Count < 4 ? "A new weapon, though many strong runs stop at 2 or 3." : "A new weapon, but your slots look full." };
        // Top runs count only when there are enough of them for this character.
        var top = run.Character is { } name && weapon is not null ? knowledge.Top?.Characters.GetValueOrDefault(name) : null;
        var enough = top is { EnoughRuns: true };
        var share = enough ? knowledge.Top!.WeaponShare(run.Character!, weapon!.Name) : 0;
        var holders = enough ? top!.Weapons.FirstOrDefault(w => w.Name == weapon!.Name)?.Runs ?? 0 : 0;
        var unpopular = enough && share < 0.03;
        // The written builds are guesses, so a weapon that top runs leave out gets nothing for being in one.
        var inTarget = weapon is not null && !unpopular && Target is not null && Target.Weapons.Contains(weapon.Name);
        if (holders > 0) reasons.Add($"{holders} of {top!.Runs} top {run.Character} runs held it.");
        else if (unpopular) reasons.Add($"It isn't among the {top!.Weapons.Count} weapons that the {top.Runs} top {run.Character} runs held most.");
        if (inTarget) reasons.Add($"It is part of {Target!.Name}, the build you are closest to.");
        if (fit is not null) reasons.AddRange(fit.Links.Take(2).Select(l => l.Explanation));
        return new(card.Name, card.Description, card.Tier,
            (run.Weapons.Count < 4 ? (unpopular || count > 1 ? 0.3 : 0.6) * Math.Log((count + 1.0) / count) + 0.15 * share : 0.02) + (Creative ? 0.04 : 0.02) * (fit?.Value ?? 0) + (inTarget ? 0.05 : 0), reasons.Take(3).ToList(), basis);
    }

    /// <summary>
    /// The game's amount in our unit, or null if the card's text doesn't show the same number.
    /// We haven't seen whether the game stores +12% as 0.12 or as 12, so the text decides.
    /// </summary>
    internal static double? Confirm(string stat, double amount, string description)
    {
        var numbers = Numbers().Matches(description).Select(m => double.Parse(m.Value.Replace(',', '.').Replace("+", ""), CultureInfo.InvariantCulture)).ToList();
        bool Shown(double value) => numbers.Any(n => Math.Abs(n - value) <= 0.051 * Math.Max(1, Math.Abs(value) * 0.1));
        if (Stats.ByKey[stat].Unit == StatUnit.Number) return Shown(amount) ? amount : null;
        if (Shown(amount * 100)) return amount;
        return Shown(amount) ? amount / 100 : null;
    }

    private static List<string> Reasons(Fit fit, Gain gain, IReadOnlyDictionary<string, double> stats)
    {
        var reasons = new List<string>();
        reasons.AddRange(fit.Conflicts.Take(1).Select(c => c.Explanation));
        reasons.AddRange(fit.Links.DistinctBy(l => (l.Tag.Id, l.From == fit.Thing)).Take(2).Select(l => l.Explanation));
        if (stats.Count > 0)
        {
            var main = gain.Attack >= gain.Defence && gain.Attack >= gain.Growth ? "damage" : gain.Defence >= gain.Growth ? "survival" : "growth over the run";
            var plain = string.Join(", ", stats.Select(s => $"{(s.Value >= 0 ? "+" : "")}{Stats.ByKey[s.Key].Format(s.Value)} {Stats.ByKey[s.Key].Name.ToLowerInvariant()}"));
            reasons.Add($"{plain}: mostly {main}.");
        }
        if (reasons.Count == 0) reasons.Add("Nothing in your build works with it yet.");
        return reasons.Take(3).ToList();
    }

    private static string Basis(Fit fit) => fit.Links.Any(l => !l.Sure) ? "Partly a wild idea: the text doesn't say all of it" : "Based on the item text, not tested";

    private static PickAdvice Conclude(IEnumerable<RankedPick> picks, int rerolls)
    {
        var ranked = picks.OrderByDescending(p => p.Score).ToList();
        if (ranked.Count == 0) return new("Nothing to compare", ranked, false);
        var weak = ranked[0].Score < Weak;
        var headline = weak && rerolls > 0 ? "All weak: reroll"
            : ranked.Count > 1 && ranked[0].Score - ranked[1].Score < Close ? $"About equal: {ranked[0].Name} or {ranked[1].Name}"
            : weak ? $"All weak, {ranked[0].Name} is the least bad"
            : $"Pick {ranked[0].Name}";
        return new(headline, ranked, weak && rerolls > 0);
    }

    [GeneratedRegex(@"[+-]?\d+(?:[.,]\d+)?")]
    private static partial Regex Numbers();
}
