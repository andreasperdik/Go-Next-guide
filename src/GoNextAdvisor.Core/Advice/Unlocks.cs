using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>One of <paramref name="Superboss"/>, <paramref name="Stat"/> with <paramref name="Goal"/>, or <paramref name="Key"/> opens the character.</summary>
public sealed record CharacterGate(string Name, string How, string? Superboss = null, string? Stat = null, double Goal = 0, string? Key = null)
{
    /// <summary>The map or menu, where it is a certain one.</summary>
    public string? Where { get; init; }
    /// <summary>The goal must be reached within one run, so the game's number is the best run so far and the next run starts at 0.</summary>
    public bool OneRun { get; init; }
}
public sealed record AstronomyText(string Name, string Text);

/// <summary>The game's own rules, read from its code. Characters without a gate are free from the start.</summary>
/// <param name="WeaponsWithCharacter">Weapons that come with a character instead of the upgrade tree.</param>
/// <param name="Astronomy">In the order of the bits in the progress file.</param>
public sealed record UnlockRules(IReadOnlyList<string> StarterWeapons, IReadOnlyList<string> StarterItems, IReadOnlyDictionary<string, string> WeaponsWithCharacter,
    IReadOnlyList<CharacterGate> Characters, IReadOnlyList<AstronomyText> Astronomy);

/// <summary>What the player can use.</summary>
public sealed class Collection(Knowledge knowledge, SaveData save)
{
    private readonly Dictionary<string, CharacterGate> _gates = knowledge.Unlocks.Characters.ToDictionary(c => c.Name);

    public SaveData Save => save;
    public CharacterGate? GateOf(string character) => _gates.GetValueOrDefault(character);
    public bool CanPlay(string character) => Progress(character) >= 1;

    /// <summary>How far the player is towards a character, from 0 to 1.</summary>
    public double Progress(string character)
    {
        if (GateOf(character) is not { } gate) return 1;
        if (gate.Superboss is { } map) return save.Superbosses.Contains(map) ? 1 : 0;
        if (gate.Stat is { } stat) return Math.Clamp(save.Stat(stat) / gate.Goal, 0, 1);
        return save.IsSet(gate.Key!) ? 1 : 0;
    }

    public bool Has(Thing thing) => thing.Kind switch
    {
        ThingKind.Item => save.Items.Contains(thing.Name) || knowledge.Unlocks.StarterItems.Contains(thing.Name),
        ThingKind.Weapon when thing.VariantOf is { } original => save.Variants.Contains(thing.Key) && Has(knowledge.Weapons[original]),
        ThingKind.Weapon => save.Weapons.Contains(thing.Name) || knowledge.Unlocks.StarterWeapons.Contains(thing.Name)
            || (knowledge.Unlocks.WeaponsWithCharacter.GetValueOrDefault(thing.Name) is { } owner && CanPlay(owner)),
        ThingKind.Character => CanPlay(thing.Character!),
        _ => true,
    };

    /// <summary>The game's own list of unlocked weapons has it. One that a character brings along may be missing there.</summary>
    public bool Listed(Thing weapon) => save.Weapons.Contains(weapon.Name) || knowledge.Unlocks.StarterWeapons.Contains(weapon.Name);

    /// <summary>A character always has the weapon they start with, also in a variant of it that is owned.</summary>
    public bool Has(Thing thing, Character character) => Has(thing) || (thing.Kind == ThingKind.Weapon
        && (thing.Key == character.StartWeaponType || (thing.VariantOf == character.StartWeaponType && save.Variants.Contains(thing.Key))));

    /// <summary>The player switched it off, so it doesn't come up in their runs.</summary>
    public bool IsOff(Thing thing) => thing.Kind switch
    {
        ThingKind.Item => save.ItemsOff.Contains(thing.Name),
        ThingKind.Weapon => save.WeaponsOff.Contains(thing.VariantOf is { } original ? knowledge.Weapons[original].Name : thing.Name),
        _ => false,
    };

    public bool CanAppear(Thing thing, Character character) => Has(thing, character) && (!IsOff(thing) || (thing.VariantOf ?? thing.Key) == character.StartWeaponType);

    public bool HasAstronomy(int bit) => (save.Astronomy >> bit & 1) == 1;

    /// <summary>A character the player has who starts with this weapon, so it needs no unlock for them.</summary>
    public string? StartsWith(Thing weapon) => knowledge.Characters.Values.FirstOrDefault(c => c.StartWeaponType == weapon.Key && CanPlay(c.Name))?.Name;

    private static string Entry(Thing thing) => (thing.Kind == ThingKind.Weapon ? "w|" : "i|") + thing.Name;

    /// <summary>Where in the game to find something that is still locked. Names in capitals are the ones on the game's screen.</summary>
    public string Where(Thing thing)
    {
        if (thing.Kind == ThingKind.Weapon && thing.VariantOf is { } key) return $"UNLOCKS > WEAPONS > {knowledge.Weapons[key].Name} > VARIANTS";
        if (knowledge.Unlocks.WeaponsWithCharacter.GetValueOrDefault(thing.Name) is { } owner) return $"With the character {owner}";
        return save.Tree.GetValueOrDefault(Entry(thing)) is { } map ? $"UPGRADE TREE > {map} branch" : "UPGRADE TREE. Your save doesn't say which branch, so type the name in SEARCH there";
    }

    public string Where(CharacterGate gate) => gate.Superboss is { } map ? $"{map}, the superboss" : gate.Where ?? "Any map, during a run";

    /// <summary>What to buy before it on its branch, and the price. Empty if the tree doesn't list it.</summary>
    private string PathTo(Thing thing)
    {
        if (save.Branches.FirstOrDefault(b => b.Entries.Contains(Entry(thing))) is not { } branch) return "";
        var path = DarkMatterAdvisor.PathTo(branch, branch.Entries.ToList().IndexOf(Entry(thing)), e => DarkMatterAdvisor.Owns(this, e));
        var price = path.Sum(at => DarkMatterAdvisor.TreePrice(at, branch.Entries.Count));
        var before = path.SkipLast(1).Select(at => branch.Entries[at][2..]).ToList();
        return $"{(save.Maps.Contains(branch.Map) ? "" : "Reach that map first, because that opens the branch. ")}{(before.Count > 0 ? (before.Count == 1 ? $"Buy {before[0]} before it. Together they" : $"Buy these before it, in this order: {string.Join(", ", before)}. Together they") : "You can buy it next on that branch. It")} "
            + $"cost{(before.Count > 0 ? "" : "s")} {price:N0} dark matter, or materials from that map.";
    }

    /// <summary>What to do once the player is at <see cref="Where(Thing)"/>.</summary>
    public string Steps(Thing thing) => thing.VariantOf is null && !knowledge.Unlocks.WeaponsWithCharacter.ContainsKey(thing.Name) ? PathTo(thing) : HowTo(thing);

    /// <summary>How to get something that is still locked, with the place in the text.</summary>
    /// <param name="character">Who it is for. They need no unlock for the weapon they start with.</param>
    public string HowTo(Thing thing, Character? character = null)
    {
        if (thing.Kind == ThingKind.Weapon && thing.VariantOf is { } key)
        {
            var original = knowledge.Weapons[key];
            var starts = StartsWith(original);
            return $"Buy it as a variant of {original.Name}, then equip it. It replaces {original.Name} in your runs." + (Has(original) || character?.StartWeaponType == key ? ""
                : starts is null ? $" You need {original.Name} first: {HowTo(original)}" : $" {starts} starts with {original.Name}. For other characters you also need {original.Name} itself: {HowTo(original)}");
        }
        if (knowledge.Unlocks.WeaponsWithCharacter.GetValueOrDefault(thing.Name) is { } owner) return $"It comes with {owner}. {GateOf(owner)?.How}";
        if (save.Tree.GetValueOrDefault(Entry(thing)) is not { } map) return "Buy it in the upgrade tree.";
        return $"Buy it in the upgrade tree, {map} branch. {PathTo(thing)}";
    }

    public string HowTo(CharacterGate gate) => gate.Goal > 1 ? $"{gate.How} {(gate.OneRun ? "Your best run has" : "You are at")} {save.Stat(gate.Stat!):N0} of {gate.Goal:N0}." : gate.How;
}

public enum UnlockKind { Weapon, Variant, Item, Character, Astronomy }

/// <param name="Score">From 0 to about 1, comparable between kinds. It is our estimate.</param>
public sealed record UnlockTip(UnlockKind Kind, string Name, string Text, double Score, IReadOnlyList<string> Why, string How, Thing? Thing = null)
{
    /// <summary>The place in the game.</summary>
    public required string Where { get; init; }
}

/// <summary>Ranks what is still locked by how much it would do for the builds of the characters the player has. What other players hold doesn't count.</summary>
public sealed class UnlockAdvisor(Knowledge knowledge)
{
    // A part of a build the player chose comes first, whatever other builds could use.
    private const double Chosen = 1, Written = 0.4, Modifier = 0.3;

    /// <summary>Best first. The characters someone plays most count most.</summary>
    /// <param name="chosen">The builds that the player chose, as written, by character.</param>
    public IReadOnlyList<UnlockTip> Rank(Collection mine, IReadOnlyDictionary<string, WrittenBuild>? chosen = null)
    {
        var weights = Weights(mine);
        var tips = new List<UnlockTip>();
        foreach (var weapon in knowledge.Weapons.Values.Where(w => !mine.Has(w)))
        {
            var (score, why) = ValueOf(weapon, weights, chosen);
            // The original is also the way to its variant, unless a character brings it.
            if (weapon.VariantOf is null && mine.StartsWith(weapon) is null && knowledge.Weapons.Values.FirstOrDefault(v => v.VariantOf == weapon.Key) is { } variant && ValueOf(variant, weights, chosen) is var (better, reasons) && better * 0.9 > score)
                (score, why) = (better * 0.9, [$"You need it for its variant {variant.Name}.", .. reasons]);
            tips.Add(new UnlockTip(weapon.VariantOf is null ? UnlockKind.Weapon : UnlockKind.Variant, weapon.Name, weapon.Description, score, why, mine.Steps(weapon), weapon) { Where = mine.Where(weapon) });
        }
        foreach (var item in knowledge.Items.Values.Where(i => !mine.Has(i)))
        {
            var (score, why) = ValueOf(item, weights, chosen);
            tips.Add(new UnlockTip(UnlockKind.Item, item.Name, item.Description, score, why, mine.Steps(item), item) { Where = mine.Where(item) });
        }
        foreach (var gate in knowledge.Unlocks.Characters.Where(g => !mine.CanPlay(g.Name)))
        {
            // A goal for one run starts at 0 in the next one, so the best run so far is no head start.
            var progress = gate.OneRun ? 0 : mine.Progress(gate.Name);
            var why = new List<string>();
            if (knowledge.Plans.GetValueOrDefault(gate.Name)?.Idea is { Length: > 0 } idea) why.Add(idea);
            if (progress > 0) why.Add($"You are {progress * 100:0}% of the way there.");
            tips.Add(new UnlockTip(UnlockKind.Character, gate.Name, knowledge.Characters[gate.Name].Passive.Text, 0.05 + 0.3 * progress, why, mine.HowTo(gate)) { Where = mine.Where(gate) });
        }
        for (var bit = 0; bit < knowledge.Unlocks.Astronomy.Count; bit++)
        {
            if (mine.HasAstronomy(bit)) continue;
            var (name, text) = knowledge.Unlocks.Astronomy[bit];
            // It helps every build in the same way: more cards.
            var cards = name == "Planetary Alignment";
            var (share, fits) = Suits(bit, mine, chosen);
            tips.Add(new UnlockTip(UnlockKind.Astronomy, name, text, cards ? Modifier : Modifier * share, cards ? ["Five levels give 7 cards instead of 5, whatever the build."] : share > 0 ? [fits] : [], "Costs 1,500 dark matter, once. The page opens when you clear chapter 1. The game's text says all 3 chapters, but its code checks only the first.") { Where = "UNLOCKS > ASTRONOMY" });
        }
        return tips.OrderByDescending(t => t.Score).ThenBy(t => t.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>How many of the chosen builds an Astronomy modifier suits, as a share, by the same judgment as the setup before a run.</summary>
    public (double Share, string Why) Suits(int bit, Collection mine, IReadOnlyDictionary<string, WrittenBuild>? chosen)
    {
        var builds = chosen?.Where(c => mine.CanPlay(c.Key)).Select(c => c.Value).ToList() ?? [];
        var fits = builds.Select(b => (Build: b, Fit: RunSetupAdvisor.Suits(knowledge, bit, b))).Where(f => f.Fit.On).ToList();
        return fits.Count == 0 ? (0, "") : ((double)fits.Count / builds.Count, $"For {fits[0].Build.Name}, the build you chose for {fits[0].Build.Character}: {fits[0].Fit.Why}");
    }

    /// <summary>The same score as in <see cref="Rank"/>, also for something the player already has.</summary>
    public (double Score, IReadOnlyList<string> Why) Worth(Thing part, Collection mine, IReadOnlyDictionary<string, WrittenBuild>? chosen) => ValueOf(part, Weights(mine), chosen);

    /// <summary>Every character that can be played counts the same. The builds the player chose count more, in <see cref="ValueOf"/>.</summary>
    private Dictionary<string, double> Weights(Collection mine)
    {
        var playable = knowledge.Characters.Keys.Where(mine.CanPlay).ToList();
        return playable.ToDictionary(c => c, _ => 1.0 / playable.Count);
    }

    private (double Score, List<string> Why) ValueOf(Thing part, Dictionary<string, double> weights, IReadOnlyDictionary<string, WrittenBuild>? chosen)
    {
        bool Uses(WrittenBuild b) => b.Weapons.Contains(part.Name) || b.Items.Contains(part.Name) || b.Rare.Contains(part.Name) || b.Also?.Contains(part.Name) == true;
        string? For(WrittenBuild b) => Advisor.ForPick(b.Why?.GetValueOrDefault(part.Name)) is { Length: > 0 } reason ? $"{b.Character}: {reason}" : null;
        // A rare part turns up in few runs.
        double Size(WrittenBuild b) => b.Also?.Contains(part.Name) == true ? 0.2 : b.Rare.Contains(part.Name) ? 0.4 : 1;
        var mine = chosen?.Where(c => weights.ContainsKey(c.Key) && Uses(c.Value)).Select(c => c.Value).OrderByDescending(b => weights[b.Character]).ToList() ?? [];
        var others = knowledge.CharacterBuilds.Where(b => weights.ContainsKey(b.Character) && Uses(b) && mine.All(m => m.Character != b.Character || m.Name != b.Name)).OrderByDescending(b => weights[b.Character]).ToList();
        var why = mine.Select(b => $"It is part of {b.Name}, the build you chose for {b.Character}.").ToList();
        if (others.Count > 0)
            why.Add(others.Count == 1 ? $"It is part of {others[0].Character}'s {others[0].Name}." : $"It is part of {others.Count} builds for characters you have, such as {others[0].Character}'s {others[0].Name}.");
        if (mine.Concat(others).Select(For).FirstOrDefault(r => r is not null) is { } text) why.Add(text);
        return (mine.Sum(b => (Chosen + weights[b.Character]) * Size(b)) + Written * others.Sum(b => weights[b.Character] * Size(b)), why);
    }
}
