using System.Globalization;
using System.Text.RegularExpressions;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <param name="Reasons">At most three, most important first.</param>
/// <param name="Basis">What the advice rests on, for example "Based on the item text, not tested".</param>
public sealed record RankedPick(string Name, string Description, int Tier, double Score, IReadOnlyList<string> Reasons, string Basis)
{
    public CardKind Kind { get; init; }
    /// <summary>Its place on the game's screen, from 1. 0 if it isn't on one.</summary>
    public int Position { get; init; }
    public int? Price { get; init; }
    public bool TooExpensive { get; init; }
    /// <summary>True if its score rests on little: no numbers, or an effect that the texts only hint at.</summary>
    public bool Guess { get; init; }
    /// <summary>How it stands to the build that the player chose.</summary>
    public BuildRole InBuild { get; init; }
    /// <summary>The advice is to take this one too, where the player can take several.</summary>
    public bool Take { get; init; }
}

/// <summary>How a choice stands to the build that the player chose before the run.</summary>
public enum BuildRole
{
    /// <summary>No build is chosen.</summary>
    None,
    Part,
    /// <summary>Not a part, but it gives the build's weapons, items or stats something they use.</summary>
    Feeds,
    Outside,
}

/// <param name="Headline">What to do, in one line. It always names one choice.</param>
/// <param name="Picks">Best first.</param>
/// <param name="SuggestReroll">The headline says to reroll. The first pick is what to take after that, or without it.</param>
public sealed record PickAdvice(string Headline, IReadOnlyList<RankedPick> Picks, bool SuggestReroll)
{
    /// <summary>How sure the advice is, in one line.</summary>
    public string Confidence { get; init; } = "";
    public bool IsGuess { get; init; }
    /// <summary>The game gives the player every choice, one after the other.</summary>
    public bool TakeAll { get; init; }
    /// <summary>The card to banish before anything else. The player still gets a card after that.</summary>
    public RankedPick? Banish { get; init; }
    /// <summary>False if the advice is to leave all of them.</summary>
    public bool TakeOne { get; init; } = true;
}

/// <summary>Puts picks in order for a build and says why.</summary>
public sealed partial class Advisor(Knowledge knowledge, SynergyEngine engine)
{
    // With a smaller lead than this, the first pick is a guess. With a larger one than Clear, it is a clear choice.
    private const double Close = 0.02;
    private const double Clear = 0.08;
    private const double Weak = 0.025;
    private const string NothingYet = "Nothing in your build works with it yet.";
    private const string Gluttony = "Gluttony";
    private const string Terms = "Terms and Conditions", SickCombo = "Sick Combo";
    // From the game's code: each of the first six copies doubles all damage, and each one after that adds as much as the first hit did.
    private const int TermsDoublings = 6;
    private static double TermsDamage(int copies) => Math.Pow(2, Math.Min(copies, TermsDoublings)) + Math.Max(0, copies - TermsDoublings);
    private const double GluttonyPerItem = 0.06;

    public Goal Goal { get; set; } = Goal.Balanced;
    public bool Creative { get; set; } = true;
    /// <summary>How long the player's own finished runs took, in minutes. Empty if there are no logs.</summary>
    public IReadOnlyList<double> RunMinutes { get; set; } = [];
    /// <summary>The build that the player chose before the run, or null. Every pick serves it.</summary>
    public WrittenBuild? Target { get; set; }
    /// <summary>How many weapons this player's runs can hold.</summary>
    public int WeaponSlots { get; set; } = SynergyEngine.WeaponSlots;
    /// <summary>How many weapons this run can hold. The player sets it with "Weapons per run".</summary>
    public int SlotsOf(Snapshot run) => run.WeaponSlots ?? WeaponSlots;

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
        // Weapon upgrades bring crit chance too, which the player's own stat doesn't show.
        if (run.Weapons.Count > 0 && new DamageModel(run).CritChance >= WeaponCrit) knowledge.AddGives(player.Gives, StatTags[CritChance]);
        if (player.Gives.Count > 0) things.Add(player);
        return things;
    }

    // An ordinary weapon has a few percent after its first upgrades, and that is too little to call it a source.
    private const double WeaponCrit = 0.15;

    private static readonly (string Stat, double From, string Tag)[] StatSources =
    [
        ("critchance", 0.2, "crit"), ("critdamage", 1.5, "critdmg"), ("armor", 0.15, "armor"), ("evasion", 0.15, "evasion"),
        ("thorns", 1, "thorns"), ("movespeed", 1.2, "speed"), ("lifesteal", 0.1, "heal"), ("luck", 0.5, "luck"),
    ];

    /// <summary>What a stat card gives, so that a Thorns card can feed Personal Space.</summary>
    internal static readonly Dictionary<string, string> StatTags = new()
    {
        ["damage"] = "bighit", ["attackspeed"] = "hits", ["projectiles"] = "projectiles", ["critchance"] = "crit", ["critdamage"] = "critdmg",
        ["projsize"] = "size", ["range"] = "range", ["knockback"] = "knockback", ["maxhp"] = "maxhp", ["regen"] = "heal", ["armor"] = "armor",
        ["evasion"] = "evasion", ["lifesteal"] = "heal", ["thorns"] = "thorns", ["movespeed"] = "speed", ["jumps"] = "airtime",
        ["xp"] = "xp", ["gold"] = "gold", ["luck"] = "luck", ["chestdrop"] = "chests", ["poweruppower"] = "powerups", ["powerupchance"] = "powerups",
    };

    /// <summary>The stat to take for an effect, or null if no stat card gives it.</summary>
    internal static string? StatFor(string tag) => StatTags.FirstOrDefault(s => s.Value == tag).Key;

    /// <summary>Puts items in order for a build, for example for "what if" questions.</summary>
    public PickAdvice AdviseItems(IEnumerable<Thing> items, IReadOnlyCollection<Thing> build, Snapshot? run)
    {
        var model = new DamageModel(run);
        return Conclude(items.Select(i => ScoreItem(i, build, model, run?.Items.FirstOrDefault(h => h.Name == i.Name)?.Count ?? 0, run, Creative ? 0.10 : 0.05)), new Offer([], 0, 0));
    }

    private RankedPick ScoreItem(Thing item, IReadOnlyCollection<Thing> build, DamageModel model, int held, Snapshot? run, double linkWeight)
    {
        if (item.MaxUseful is { } max && held >= max)
            return new(item.Name, item.Description, item.Tier, -1, [$"You already hold {held}. More copies do nothing."], "Based on the item text");

        var fit = engine.FitFor(item, build, Enough(model));
        if (fit.DoesNothing)
            return new(item.Name, item.Description, item.Tier, -0.5, [$"Does nothing yet: it needs {string.Join(" and ", fit.MissingNeeds)}."], "Based on the item text, not tested");

        var adds = !(item.StatsOnce && held > 0);
        var gain = adds ? item.Stats.Aggregate(new Gain(), (g, s) => g + model.Of(s.Key, s.Value)) : new Gain();
        foreach (var bonus in adds ? item.Conditional : []) gain += model.Of(bonus.Stat, bonus.Amount) * Share(bonus.Tag, item, build);
        // These two multiply all damage, so their numbers don't add to the other damage bonuses.
        if (item.Key == Terms) gain = new Gain(Math.Log(TermsDamage(held + 1) / TermsDamage(held)), 0, 0);
        if (item.Key == SickCombo)
        {
            var combo = item.Conditional.Sum(c => c.Amount * Share(c.Tag, item, build));
            gain = new Gain(Math.Log((1 + combo * (held + 1)) / (1 + combo * held)), 0, 0);
        }
        // Gluttony counts different items, so a new item beats a second copy.
        var feedsGluttony = held == 0 && build.Any(t => t.Key == Gluttony);
        if (feedsGluttony) gain += model.Of("damage", GluttonyPerItem * (run?.Items.FirstOrDefault(i => i.Name == Gluttony)?.Count ?? 1));
        // Finished runs show 6% x copies x different items, so a second copy counts every item again.
        if (item.Key == Gluttony) gain += model.Of("damage", GluttonyPerItem * ((run?.Items.Count ?? build.Count(t => t.Kind == ThingKind.Item)) + (held == 0 ? 1 : 0)));
        // A link whose effect is already in the gain must not count twice.
        var counted = item.Conditional.Select(c => c.Tag).ToHashSet();
        var extra = fit.Links.Where(l => !(l.To == item && counted.Contains(l.Tag.Id))).ToList();
        var linkShare = fit.Links.Count == 0 ? 1 : (double)extra.Count / fit.Links.Count;
        var score = model.Worth(gain, Goal) + linkWeight * (fit.Value > 0 ? fit.Value * linkShare : fit.Value) + 0.01 * item.Tier;
        var reasons = Reasons(fit, gain, item.Stats);
        if (feedsGluttony) reasons.Insert(0, "Gluttony gives +6% damage for each different item, and this one is new.");
        return new(item.Name, item.Description, item.Tier, score, reasons.Take(3).ToList(), Basis(fit)) { Guess = item.Stats.Count == 0 && item.Conditional.Count == 0 };
    }

    /// <summary>The share of hits, or of time, in which a conditional bonus works.</summary>
    private double Share(string tag, Thing item, IEnumerable<Thing> build)
    {
        var baseline = knowledge.AlwaysAvailable.GetValueOrDefault(tag);
        var things = build.Append(item).ToList();
        if (things.Any(t => t.Gives.ContainsKey(tag))) return Math.Max(0.6, baseline);
        return things.Any(t => t.MaybeGives.ContainsKey(tag)) ? Math.Max(0.4, baseline) : baseline;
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
        if (reasons.Count == 0) reasons.Add(NothingYet);
        return reasons.Take(3).ToList();
    }

    private static string Basis(Fit fit) => fit.Links.Any(l => !l.Sure) ? "Partly a wild idea: the text doesn't say all of it" : "Based on the item text, not tested";

    [GeneratedRegex(@"[+-]?\d+(?:[.,]\d+)?")]
    private static partial Regex Numbers();
}
