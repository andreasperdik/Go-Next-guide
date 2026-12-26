using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>One of <paramref name="Superboss"/>, <paramref name="Stat"/> with <paramref name="Goal"/>, or <paramref name="Key"/> opens the character.</summary>
public sealed record CharacterGate(string Name, string How, string? Superboss = null, string? Stat = null, double Goal = 0, string? Key = null);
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

    /// <summary>How to get something that is still locked, in one or two sentences.</summary>
    public string HowTo(Thing thing)
    {
        if (thing.Kind == ThingKind.Weapon && thing.VariantOf is { } key)
        {
            var original = knowledge.Weapons[key];
            var starts = StartsWith(original);
            return $"Buy it as a variant of {original.Name}, then equip it. It replaces {original.Name} in your runs." + (Has(original) ? ""
                : starts is null ? $" You need {original.Name} first: {HowTo(original)}" : $" {starts} starts with {original.Name}. For other characters you also need {original.Name} itself: {HowTo(original)}");
        }
        if (knowledge.Unlocks.WeaponsWithCharacter.GetValueOrDefault(thing.Name) is { } owner) return $"It comes with {owner}. {GateOf(owner)?.How}";
        if (save.Tree.GetValueOrDefault((thing.Kind == ThingKind.Weapon ? "w|" : "i|") + thing.Name) is not { } map) return "Buy it in the upgrade tree.";
        return save.Maps.Contains(map) ? $"Buy it in the upgrade tree, branch {map}." : $"It is in the {map} branch of the upgrade tree. Reach that map first.";
    }

    public string HowTo(CharacterGate gate) => gate.Goal > 1 ? $"{gate.How} You are at {save.Stat(gate.Stat!):N0} of {gate.Goal:N0}." : gate.How;
}

public enum UnlockKind { Weapon, Variant, Item, Character, Astronomy }

/// <param name="Score">From 0 to about 1, comparable between kinds. It is our estimate.</param>
public sealed record UnlockTip(UnlockKind Kind, string Name, string Text, double Score, IReadOnlyList<string> Why, string How, Thing? Thing = null);

/// <summary>Ranks what is still locked by how much it would do for the characters the player has.</summary>
public sealed class UnlockAdvisor(Knowledge knowledge)
{
    // A build that names a part counts, but less than runs that held it.
    private const double WrittenShare = 0.15;

    /// <summary>Best first. The characters someone plays most count most.</summary>
    public IReadOnlyList<UnlockTip> Rank(Collection mine)
    {
        var weights = Weights(mine);
        var tips = new List<UnlockTip>();
        foreach (var weapon in knowledge.Weapons.Values.Where(w => !mine.Has(w)))
        {
            var (score, why) = WeaponValue(weapon, weights);
            // The original is also the way to its variant, unless a character brings it.
            if (weapon.VariantOf is null && mine.StartsWith(weapon) is null && knowledge.Weapons.Values.FirstOrDefault(v => v.VariantOf == weapon.Key) is { } variant && WeaponValue(variant, weights) is var (better, _) && better * 0.9 > score)
                (score, why) = (better * 0.9, [$"You need it for its variant {variant.Name}. {string.Join(" ", RunsOf(variant.Name))}".Trim(), .. why.Skip(RunsOf(weapon.Name).Count)]);
            tips.Add(new UnlockTip(weapon.VariantOf is null ? UnlockKind.Weapon : UnlockKind.Variant, weapon.Name, weapon.Description, score, why, mine.HowTo(weapon), weapon));
        }
        foreach (var item in knowledge.Items.Values.Where(i => !mine.Has(i)))
        {
            var (score, why) = ItemValue(item, weights);
            tips.Add(new UnlockTip(UnlockKind.Item, item.Name, item.Description, score, why, mine.HowTo(item), item));
        }
        foreach (var gate in knowledge.Unlocks.Characters.Where(g => !mine.CanPlay(g.Name)))
        {
            var runs = knowledge.Top?.Characters.GetValueOrDefault(gate.Name)?.Runs ?? 0;
            var why = new List<string>();
            if (runs > 0) why.Add($"{runs} of {knowledge.Top!.Overall.Runs} strong runs were played with this character.");
            if (knowledge.Plans.GetValueOrDefault(gate.Name)?.Idea is { Length: > 0 } idea) why.Add(idea);
            var progress = mine.Progress(gate.Name);
            tips.Add(new UnlockTip(UnlockKind.Character, gate.Name, knowledge.Characters[gate.Name].Passive.Text,
                (knowledge.Top is { } top ? (double)runs / top.Overall.Runs : 0) + 0.25 * progress, why, mine.HowTo(gate)));
        }
        for (var bit = 0; bit < knowledge.Unlocks.Astronomy.Count; bit++)
        {
            if (mine.HasAstronomy(bit)) continue;
            var (name, text) = knowledge.Unlocks.Astronomy[bit];
            var on = knowledge.Top?.Overall.Astronomy?.FirstOrDefault(a => a.Name == name);
            tips.Add(new UnlockTip(UnlockKind.Astronomy, name, text, on is null ? 0 : 0.8 * on.Runs / on.Of, on is null ? [] : [$"It was on in {on.Runs} of {on.Of} strong runs."],
                "Buy it once in the Astronomy tab, which opens after you clear all 3 chapters."));
        }
        return tips.OrderByDescending(t => t.Score).ThenBy(t => t.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>What the player owns but doesn't use, although strong runs do.</summary>
    public IReadOnlyList<UnlockTip> Unused(Collection mine)
    {
        var weights = Weights(mine);
        var tips = new List<UnlockTip>();
        foreach (var thing in knowledge.Weapons.Values.Concat(knowledge.Items.Values).Where(t => mine.Has(t) && mine.IsOff(t)))
        {
            var (score, why) = thing.Kind == ThingKind.Weapon ? WeaponValue(thing, weights) : ItemValue(thing, weights);
            if (score >= 0.1) tips.Add(new UnlockTip(thing.Kind == ThingKind.Item ? UnlockKind.Item : UnlockKind.Weapon, $"{thing.Name} is switched off", thing.Description, score, why, "Click its tile under Unlocks in the game to let it appear in runs again.", thing));
        }
        if (knowledge.Top is not { } top) return tips;
        foreach (var name in knowledge.Characters.Keys.Where(c => mine.CanPlay(c) && mine.Save.RunsWith.GetValueOrDefault(c) == 0))
        {
            if (top.Characters.GetValueOrDefault(name) is { EnoughRuns: true } own)
                tips.Add(new UnlockTip(UnlockKind.Character, $"You haven't finished a run with {name}", "", (double)own.Runs / top.Overall.Runs, [$"{own.Runs} of {top.Overall.Runs} strong runs were played with this character.", knowledge.Plans.GetValueOrDefault(name)?.Idea ?? ""], "See the build on the Characters page."));
        }
        var fewer = top.Overall.WeaponsHeld.Where(h => int.Parse(h.Key) < mine.Save.WeaponSlots).Sum(h => h.Value);
        if (fewer * 3 >= top.Overall.Runs)
            tips.Add(new UnlockTip(UnlockKind.Weapon, $"You carry up to {mine.Save.WeaponSlots} weapons", "", (double)fewer / top.Overall.Runs,
                [$"{fewer} of {top.Overall.Runs} strong runs ended with fewer. Then each weapon gets more of your level-ups."], "The game lets you choose under Unlocks, Weapons per run. Try 3 with a build you know."));
        return tips.OrderByDescending(t => t.Score).ToList();
    }

    private Dictionary<string, double> Weights(Collection mine)
    {
        var playable = knowledge.Characters.Keys.Where(mine.CanPlay).ToList();
        var total = Math.Max(1, playable.Sum(c => mine.Save.RunsWith.GetValueOrDefault(c)));
        var weights = playable.ToDictionary(c => c, c => 1.0 / playable.Count + (double)mine.Save.RunsWith.GetValueOrDefault(c) / total);
        var sum = weights.Values.Sum();
        return weights.ToDictionary(w => w.Key, w => w.Value / sum);
    }

    private (double Score, List<string> Why) WeaponValue(Thing weapon, Dictionary<string, double> weights)
    {
        var why = RunsOf(weapon.Name);
        var best = weights.Select(w => (Name: w.Key, Weight: w.Value, Top: knowledge.Top?.Characters.GetValueOrDefault(w.Key))).Where(c => c.Top is { EnoughRuns: true })
            .Select(c => (c.Name, c.Weight, c.Top!.Runs, Held: c.Top.Weapons.FirstOrDefault(t => t.Name == weapon.Name)?.Runs ?? 0)).Where(c => c.Held > 0)
            .OrderByDescending(c => c.Weight * c.Held / c.Runs).FirstOrDefault();
        if (best.Name is not null) why.Add($"{best.Held} of {best.Runs} top {best.Name} runs held it.");
        var builds = Written(weapon.Name, weights);
        AddBuilds(why, builds, weapon.Name);
        return (weights.Sum(w => w.Value * (knowledge.Top?.WeaponShare(w.Key, weapon.Name) ?? 0)) + WrittenShare * builds.Sum(b => weights[b.Character]), why);
    }

    private (double Score, List<string> Why) ItemValue(Thing item, Dictionary<string, double> weights)
    {
        var why = new List<string>();
        var score = 0.0;
        if (knowledge.Top?.Overall.ItemsThatSetThemApart?.FirstOrDefault(i => i.Name == item.Name) is { } mark)
        {
            score += 0.4 * (mark.Strong - mark.Others);
            why.Add($"{mark.Strong:0%} of strong runs held it, against {mark.Others:0%} of other long runs.");
        }
        var builds = Written(item.Name, weights);
        score += builds.Sum(b => weights[b.Character] * (WrittenShare + (b.Board is { StrongRuns: > 0 } board ? 0.4 * board.Held.GetValueOrDefault(item.Name) / board.StrongRuns : 0)));
        AddBuilds(why, builds, item.Name);
        return (score, why);
    }

    private List<string> RunsOf(string weapon) =>
        knowledge.Top?.Overall.Weapons.FirstOrDefault(w => w.Name == weapon) is { } all ? [$"{all.Runs} of {all.Of} strong runs held it."] : [];

    private List<WrittenBuild> Written(string part, Dictionary<string, double> weights) => knowledge.CharacterBuilds
        .Where(b => weights.ContainsKey(b.Character) && (b.Weapons.Contains(part) || b.Items.Contains(part) || b.Rare.Contains(part))).OrderByDescending(b => weights[b.Character]).ToList();

    private static void AddBuilds(List<string> why, List<WrittenBuild> builds, string part)
    {
        if (builds.Count == 0) return;
        var names = string.Join(", ", builds.Take(3).Select(b => b.Character));
        why.Add(builds.Count == 1 ? $"It is part of the {names} build." : $"It is part of {builds.Count} builds for characters you have, such as {names}.");
        if (builds[0].Why?.GetValueOrDefault(part) is { } reason) why.Add($"{builds[0].Character}: {reason}");
    }
}
