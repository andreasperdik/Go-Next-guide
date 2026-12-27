using System.Globalization;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>A character and one of their written builds that suit a challenge.</summary>
public sealed record ChallengePlay(string Character, string Build, string Why);
public sealed record ChallengePart(string Name, string Why);

/// <summary>How to do one challenge. The goals are the game's, the way is our idea from its texts and rules.</summary>
/// <param name="Name">The character it opens, or the achievement's name on Steam.</param>
/// <param name="Run">Where to do it: "Any run", "Chapter 1" to "Chapter 3", "Score Attack", "Ranked", "Co-op", "Versus", "Menu" or "Its own run".</param>
/// <param name="Minutes">How long it takes from nothing. Our estimate, only used for the order.</param>
/// <param name="Needs">Weapons, items or characters without which it can't be done.</param>
/// <param name="Alongside">It can be done during a run for something else.</param>
/// <param name="Luck">Chance decides, so it can't be planned.</param>
/// <param name="Follows">The character whose challenge does this one too.</param>
/// <param name="Id">Steam's name for the achievement, which stays when the title changes.</param>
/// <param name="Text">The goal, for an achievement whose text Steam hides.</param>
/// <param name="Against">Achievements that can't be worked on in the same run.</param>
/// <param name="GoesWith">Characters whose challenge lies on the way of the same run.</param>
/// <param name="Count">What the progress file says about it: "maps", "characters", "weapons" or "bossmaps", or "kills:" or "meals:" with the goal.</param>
public sealed record ChallengeGuide(string Name, string Run, double Minutes, IReadOnlyList<string> Steps, IReadOnlyList<ChallengePlay>? Play = null, IReadOnlyList<ChallengePart>? Parts = null,
    IReadOnlyList<string>? Needs = null, bool Alongside = false, bool Luck = false, string? Follows = null,
    string? Id = null, string? Text = null, IReadOnlyList<string>? Against = null, string? Count = null, IReadOnlyList<string>? GoesWith = null);

public sealed record ChallengeGuides(IReadOnlyList<ChallengeGuide> Characters, IReadOnlyList<ChallengeGuide> Achievements);

public enum ChallengeKind { Character, Weapon, Achievement }

/// <param name="Usable">The player has unlocked it and it is switched on, so it can turn up in a run.</param>
public sealed record PartTip(Thing Thing, string Why, bool Usable, string Note);

/// <summary>A challenge that is still open, with the recommended way to do it.</summary>
/// <param name="Goal">What the game asks for.</param>
/// <param name="Where">The place in the game.</param>
/// <param name="Before">What has to happen first, or empty.</param>
/// <param name="With">Who to play it with, or empty.</param>
/// <param name="Known">False if there is no written way, so only the goal can be shown.</param>
public sealed record ChallengeTip(ChallengeKind Kind, string Name, string Goal, string Where, string Run, string Before, IReadOnlyList<string> Steps, string With, IReadOnlyList<PartTip> Parts,
    double Progress, string Count, double Score, bool Luck, bool Alongside, bool Known = true)
{
    /// <summary>The character or weapon that it opens.</summary>
    public string Opens { get; init; } = "";
    /// <summary>Steam's names of the achievements that don't go with it.</summary>
    public IReadOnlyList<string> Against { get; init; } = [];
    /// <summary>Characters whose challenge lies on the way of the same run.</summary>
    public IReadOnlyList<string> GoesWith { get; init; } = [];
    /// <summary>It names a character of its own, so <see cref="With"/> isn't just someone who can do anything.</summary>
    public bool OwnPlay { get; init; }
}

/// <param name="Next">The one to do now, or null if nothing is left.</param>
/// <param name="Reason">Why that one comes first.</param>
/// <param name="Together">Others that fit into the same run.</param>
public sealed record ChallengePlan(ChallengeTip? Next, string Reason, IReadOnlyList<ChallengeTip> Together, IReadOnlyList<ChallengeTip> Open, int Characters, int AllCharacters, int Achievements, int AllAchievements);

/// <summary>
/// Recommends how to do the challenges that open characters and weapons, and the achievements the player still misses.
/// What opens something comes before what doesn't, and what needs the least time comes first. Our estimates decide the order.
/// </summary>
public sealed class ChallengeAdvisor(Knowledge knowledge)
{
    // How much more a new character or weapon is worth than an achievement, which changes no run.
    private const double CharacterWorth = 4, WeaponWorth = 1.5, AchievementWorth = 1;
    // Every challenge needs a run to be started, so tiny ones don't win by minutes alone.
    private const double Start = 15;
    private const double LuckFactor = 0.4, LockedFactor = 0.25, UnknownMinutes = 90;
    // Below this, a goal still needs dozens of hours, and one run doesn't bring it closer in a way that matters.
    private const double WorthMentioning = 0.0015;
    private const int WeaponTips = 6, TogetherTips = 4;
    private const double MinutesForThousand = 12;

    // Every player has him and all parts of this build from the start.
    private static readonly ChallengePlay Always = new("Agent Bald", "Cold Contract", "It keeps monsters slow and far away, his crits are strong against bosses, and every part is free from the start.");

    private static readonly Dictionary<string, string[]> Chapters = new()
    {
        ["Chapter 1"] = ["Medieval Fortress", "Coliseum Ruins", "Pyramid Necropolis"],
        ["Chapter 2"] = ["Pirate Archipelago", "Mystic Hollow", "Synthcity"],
        ["Chapter 3"] = ["Nuclear Test Site", "Hanging Gardens", "Extraterrestrial Base", "Tesseract"],
    };

    /// <param name="chosen">The builds that the player chose, by character.</param>
    /// <param name="achievements">Null if Steam's file can't be read.</param>
    /// <param name="weapons">What the unlock advisor says about locked weapons, best first.</param>
    public ChallengePlan Advise(Collection mine, IReadOnlyDictionary<string, WrittenBuild> chosen, IReadOnlyList<Achievement>? achievements, IReadOnlyList<UnlockTip> weapons)
    {
        var guides = knowledge.Challenges;
        var open = new List<ChallengeTip>();
        foreach (var gate in knowledge.Unlocks.Characters.Where(g => !mine.CanPlay(g.Name)))
        {
            var guide = guides.Characters.FirstOrDefault(g => g.Name == gate.Name);
            var count = gate.Goal > 1 ? $"{(gate.OneRun ? "best run " : "")}{mine.Save.Stat(gate.Stat!):N0} of {gate.Goal:N0}" : "";
            var opens = knowledge.Unlocks.WeaponsWithCharacter.FirstOrDefault(w => w.Value == gate.Name).Key is { } weapon ? $"{gate.Name} and the weapon {weapon}" : gate.Name;
            open.Add(Tip(ChallengeKind.Character, gate.Name, gate.How, mine.Where(gate), guide, gate.OneRun ? 0 : mine.Progress(gate.Name), count, CharacterWorth, mine, chosen) with { Opens = opens });
        }
        open.AddRange(weapons.Where(t => t.Kind == UnlockKind.Weapon && !knowledge.Unlocks.WeaponsWithCharacter.ContainsKey(t.Name)).Take(WeaponTips).Select(t => WeaponTip(t, mine)));
        foreach (var a in achievements?.Where(a => !a.Done) ?? [])
        {
            var guide = guides.Achievements.FirstOrDefault(g => g.Id == a.Id) ?? guides.Achievements.FirstOrDefault(g => Same(g.Name, a.Name));
            // The same task opens a character, so its guide is the full one.
            if (guide?.Follows is { } name && guides.Characters.FirstOrDefault(g => g.Name == name) is { } full) guide = full with { Steps = [.. guide.Steps, .. full.Steps], Alongside = guide.Alongside, Against = guide.Against };
            var (now, goal, left) = a.Goal > 1 ? (a.Now, a.Goal, "") : CountOf(guide?.Count, mine);
            open.Add(Tip(ChallengeKind.Achievement, a.Name, a.Text != "" ? a.Text : guide?.Text ?? "Steam hides what this one asks for.", "", guide, goal > 0 ? Math.Clamp(now / goal, 0, 1) : 0,
                goal > 0 ? $"{Math.Min(now, goal):N0} of {goal:N0}{left}" : "", AchievementWorth, mine, chosen) with { Against = guide?.Against ?? [] });
        }
        open = open.OrderByDescending(t => t.Score).ThenBy(t => t.Name, StringComparer.Ordinal).ToList();

        // What to buy is the Unlocks page's answer, so a weapon is never named here as the one thing to do.
        // What happens by itself in any run comes along with it, and is only named when nothing else is left.
        var ready = open.Where(t => t.Known && t.Before == "" && t.Kind != ChallengeKind.Weapon).ToList();
        var next = ready.FirstOrDefault(t => !t.Alongside) ?? ready.FirstOrDefault();
        var together = next is null ? [] : ready.Where(t => t != next && (t.Alongside || (t.Kind == ChallengeKind.Character && next.GoesWith.Contains(t.Name))) && !t.Luck && Fits(t.Run, next.Run) && t.Score >= WorthMentioning && !Blocked(t)).Take(TogetherTips).ToList();
        bool Blocked(ChallengeTip tip) => next!.Against.Any(id => guides.Achievements.Any(g => g.Id == id && g.Name == tip.Name));
        // Where anyone can do the challenge, the player takes whoever helps the most with what goes along with it.
        if (next is { With: not "" } && chosen.Count == 0 && !next.OwnPlay && together.FirstOrDefault(t => t.OwnPlay) is { } side)
        {
            var one = next with { With = $"{side.With} That is for {side.Name}, and {next.Name} can be done with anyone." };
            open[open.IndexOf(next)] = one;
            next = one;
        }
        return new ChallengePlan(next, next is null ? "" : ReasonFor(next), together, open,
            knowledge.Characters.Keys.Count(mine.CanPlay), knowledge.Characters.Count, achievements?.Count(a => a.Done) ?? 0, achievements?.Count ?? 0);
    }

    /// <summary>Steam has no counter for these, but the game's progress file does.</summary>
    private (double Now, double Goal, string Left) CountOf(string? what, Collection mine)
    {
        var maps = Chapters.Values.SelectMany(m => m).ToList();
        var missing = maps.Where(m => !mine.Save.Maps.Contains(m)).ToList();
        var weapons = knowledge.Weapons.Values.Where(w => w.VariantOf is null).ToList();
        double Goal() => double.Parse(what![(what.IndexOf(':') + 1)..], CultureInfo.InvariantCulture);
        return what switch
        {
            "maps" => (maps.Count - missing.Count, maps.Count, missing.Count is > 0 and < 5 ? $". Still missing: {string.Join(", ", missing)}" : ""),
            "characters" => (knowledge.Characters.Keys.Count(mine.CanPlay), knowledge.Characters.Count, ""),
            "weapons" => (weapons.Count(mine.Has), weapons.Count, ""),
            "bossmaps" => (mine.Save.Counters.BossMaps, 9, ""),
            { } kills when kills.StartsWith("kills:", StringComparison.Ordinal) => (mine.Save.Counters.Kills, Goal(), ""),
            { } meals when meals.StartsWith("meals:", StringComparison.Ordinal) => (mine.Save.Counters.Meals, Goal(), ""),
            _ => (0, 0, ""),
        };
    }

    private static bool Same(string a, string b) => Letters(a) == Letters(b);
    // Titles change their dashes and quotes between updates.
    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static bool Fits(string run, string into) => run == into || (run == "Any run" && into is not ("Menu" or "Co-op" or "Versus" or "Its own run"));

    private static string ReasonFor(ChallengeTip tip) => tip.Kind switch
    {
        _ when tip.Progress >= 0.5 => $"You are already {tip.Progress * 100:0}% there{(tip.Opens != "" ? $", and it opens {tip.Opens}" : "")}.",
        ChallengeKind.Achievement => "It should take the least time of what is left, and nothing has to be unlocked before it.",
        _ => $"It opens {tip.Opens}, and should need the least time for that. Nothing has to be unlocked before it.",
    };

    private ChallengeTip Tip(ChallengeKind kind, string name, string goal, string where, ChallengeGuide? guide, double progress, string count, double worth, Collection mine, IReadOnlyDictionary<string, WrittenBuild> chosen)
    {
        if (guide is null) return new(kind, name, goal, where, "Any run", "", [], "", [], progress, count, Score(worth, UnknownMinutes, progress), false, false, false);
        var before = BeforeIt(guide, mine);
        var score = Score(worth, guide.Minutes, progress) * (guide.Luck ? LuckFactor : 1) * (before == "" ? 1 : LockedFactor);
        return new(kind, name, goal, where, guide.Run, before, guide.Steps, PlayedWith(guide, mine, chosen), Parts(guide, mine), progress, count, score, guide.Luck, guide.Alongside) { GoesWith = guide.GoesWith ?? [], OwnPlay = (guide.Play ?? []).Any(p => mine.CanPlay(p.Character)) };
    }

    private static double Score(double worth, double minutes, double progress) => worth / (Start + minutes * (1 - progress));

    private ChallengeTip WeaponTip(UnlockTip tip, Collection mine)
    {
        var branch = mine.Save.Branches.FirstOrDefault(b => b.Entries.Contains("w|" + tip.Name));
        if (branch is null) return new(ChallengeKind.Weapon, tip.Name, tip.Text, tip.Where, "Menu", "", [tip.How], "", [], 0, "", Score(WeaponWorth * tip.Score, UnknownMinutes, 0), false, false) { Opens = tip.Name };
        var chapter = Chapters.FirstOrDefault(c => c.Value.Contains(branch.Map)).Key ?? "Any run";
        var path = DarkMatterAdvisor.PathTo(branch, branch.Entries.ToList().IndexOf("w|" + tip.Name), e => DarkMatterAdvisor.Owns(mine, e));
        var price = path.Sum(at => DarkMatterAdvisor.TreePrice(at, branch.Entries.Count));
        var costs = path.SelectMany(at => DarkMatterAdvisor.Materials(branch, at)).GroupBy(c => c.Resource).Select(g => (Have: mine.Save.Bank.ElementAtOrDefault(g.Key), Need: g.Sum(c => c.Amount))).ToList();
        // The scarcest material decides, because all of them are needed.
        var materials = costs.Count == 0 ? 0 : Math.Clamp(costs.Min(c => (double)c.Have / c.Need), 0, 1);
        var dark = Math.Clamp((double)mine.Save.Bank.ElementAtOrDefault(DarkMatterAdvisor.DarkMatter) / Math.Max(1, price), 0, 1);
        var progress = Math.Max(materials, dark);
        var before = mine.Save.Maps.Contains(branch.Map) ? "" : $"Reach {branch.Map} once, because that opens its branch.{(ChapterGate(chapter, mine) is { Length: > 0 } gate ? " " + gate : "")}";
        var steps = new List<string> { tip.How };
        if (before == "" && materials >= 1) steps.Insert(0, "You have the materials for it. Buy it before your next run, because that costs no dark matter.");
        else if (before == "" && dark >= 1) steps.Insert(0, "You have the dark matter for it. Look at the best buy on the Unlocks page first, or pay with materials and save the dark matter.");
        if (before != "" || materials < 1)
        {
            var place = chapter == "Any run" ? $"play {branch.Map}" : $"play {chapter} up to {branch.Map}, or a Score Attack run that has it";
            steps.Add($"For the materials, {place}. Run through the resource nodes there: each one also refills a dash. {(materials > 0 ? $"You have {materials * 100:0}% of the scarcest one." : "")}".Trim());
            steps.Add("Every resource of a run is banked at its end, also what you spend at the forge, so don't save there.");
        }
        return new(ChallengeKind.Weapon, tip.Name, tip.Text, tip.Where, progress >= 1 ? "Menu" : chapter, before, steps, "", [], progress, "",
            Score(WeaponWorth * Math.Min(1, 0.4 + tip.Score), price / 1000.0 * MinutesForThousand, progress) * (before == "" ? 1 : LockedFactor), false, false) { Opens = tip.Name };
    }

    // ---- What has to happen first

    private string BeforeIt(ChallengeGuide guide, Collection mine)
    {
        var missing = new List<string>();
        if (ChapterGate(guide.Run, mine) is { Length: > 0 } gate) missing.Add(gate);
        foreach (var need in guide.Needs ?? [])
        {
            if (knowledge.Characters.ContainsKey(need)) { if (!mine.CanPlay(need)) missing.Add($"You need {need} first. {mine.GateOf(need)?.How}"); }
            else if (ThingNamed(need) is { } thing && !mine.Has(thing) && (thing.Kind != ThingKind.Weapon || mine.StartsWith(thing) is null)) missing.Add($"You need {need} first. {mine.HowTo(thing)}");
        }
        return string.Join(" ", missing);
    }

    /// <summary>Empty if the player can start it. A map they have been on counts, whatever the list of superbosses says.</summary>
    private static string ChapterGate(string run, Collection mine)
    {
        bool Cleared(string chapter) => mine.Save.Superbosses.Contains(Chapters[chapter][^1]);
        bool Been(string chapter) => Chapters[chapter].Any(mine.Save.Maps.Contains);
        return run switch
        {
            "Chapter 2" when !Cleared("Chapter 1") && !Been("Chapter 2") => "Clear chapter 1 first, by beating the superboss of Pyramid Necropolis.",
            "Chapter 3" when !Cleared("Chapter 2") && !Been("Chapter 3") => "Clear chapter 2 first, by beating the superboss of Synthcity.",
            "Score Attack" or "Ranked" or "Versus" when !Cleared("Chapter 1") => $"Clear chapter 1 first, by beating the superboss of Pyramid Necropolis. That opens {run.ToUpperInvariant()}.",
            _ => "",
        };
    }

    // ---- Who and what to take

    private Thing? ThingNamed(string name) => knowledge.Items.GetValueOrDefault(name) ?? knowledge.Weapons.Values.FirstOrDefault(w => w.Name == name);

    private string PlayedWith(ChallengeGuide guide, Collection mine, IReadOnlyDictionary<string, WrittenBuild> chosen)
    {
        if (guide.Run == "Menu") return "";
        // The first one the player can play in full. Otherwise the first one they can play at all.
        var able = (guide.Play ?? []).Where(p => mine.CanPlay(p.Character)).ToList();
        bool Complete(string character, WrittenBuild build) => build.Weapons.All(w => ThingNamed(w) is { } thing && mine.CanAppear(thing, knowledge.Characters[character]));
        WrittenBuild? Written(ChallengePlay play) => knowledge.CharacterBuilds.FirstOrDefault(b => b.Character == play.Character && b.Name == play.Build);
        if ((able.FirstOrDefault(p => Written(p) is { } b && Complete(p.Character, b)) ?? able.FirstOrDefault()) is { } best)
        {
            var build = Written(best) is { } written && Complete(best.Character, written) ? written.Name : knowledge.CharacterBuilds.FirstOrDefault(b => b.Character == best.Character && b.Starter)?.Name ?? best.Build;
            return $"Play {best.Character} with {build}. {best.Why}";
        }
        if ((guide.Needs ?? []).FirstOrDefault(n => knowledge.Characters.ContainsKey(n)) is { } only && guide.Play?.FirstOrDefault(p => p.Character == only) is { } fixedPlay)
            return $"Play {only} with {fixedPlay.Build}. {fixedPlay.Why}";
        if (chosen.Values.Where(b => mine.CanPlay(b.Character)).OrderByDescending(b => Complete(b.Character, b)).ThenBy(b => b.Character, StringComparer.Ordinal).FirstOrDefault() is { } own)
            return $"Play {own.Character} with {own.Name}, the build you chose. Nothing here needs another one.";
        return $"Play {Always.Character} with {Always.Build}. {Always.Why}";
    }

    private List<PartTip> Parts(ChallengeGuide guide, Collection mine)
    {
        var tips = new List<PartTip>();
        foreach (var part in guide.Parts ?? [])
        {
            if (ThingNamed(part.Name) is not { } thing) continue;
            var has = mine.Has(thing);
            var off = has && mine.IsOff(thing);
            tips.Add(new PartTip(thing, part.Why, has && !off, !has ? "still locked" : off ? "switched off, turn it on in UNLOCKS" : ""));
        }
        return tips.OrderByDescending(t => t.Usable).ToList();
    }
}
