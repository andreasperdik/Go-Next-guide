using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>
/// Banish and skip on the level-up screen. The rules are from the game's code, build 27707576:
/// a banish removes a weapon card for the rest of the run and leaves the other cards to choose from, so it costs only its charge.
/// Armor can't be banished. Every map starts with 5 banishes, 3 skips and 3 rerolls, and what is left over is lost.
/// A skip gives up the level's card for +100% Luck on the next one.
/// </summary>
public sealed partial class Advisor
{
    // The game draws a weapon with weight 70 and each of the four armor pieces with weight 45.
    private const double WeaponWeight = 70, ArmorWeight = 45, ArmorPieces = 4;
    // An ordinary upgrade makes a weapon about this much stronger. An ordinary armor card gives two stats.
    private const double OrdinaryUpgrade = 0.12, OrdinaryArmor = 2 * RandomStat;
    // +100% Luck makes the next cards about 4% stronger by the game's rarity table, and an ordinary card is worth about 0.05.
    private const double SkipWorth = 0.002;

    private PickAdvice WithCharges(PickAdvice advice, Offer offer, Snapshot run, DamageModel model)
    {
        if (advice.TakeAll || advice.Picks.Count == 0) return advice;
        var best = advice.Picks[0];
        var nothing = !advice.SuggestReroll && best.Score < SkipWorth;
        if (nothing && offer.HasMysteryCard)
            advice = new("Take the face-down card", advice.Picks, false) { TakeOne = false, IsGuess = true, Confidence = "None of the open cards helps your build, and an ordinary card is worth more than that." };
        else if (nothing && offer.Skips > 0)
            advice = new("Skip", advice.Picks, false) { TakeOne = false, Confidence = $"None of these helps your build. Skipping gives you +100% Luck for the next cards. {Left(offer.Skips, "skip")}" };

        // Without any card left, the level would be over without a pick.
        if (offer.Banishes is not > 0 || advice.Picks.Count < 2) return advice;
        var kept = advice.TakeOne && !advice.SuggestReroll ? best : null;
        var banish = advice.Picks.Where(p => p != kept && p.Kind == CardKind.Weapon).Select(p => (Pick: p, Why: WhyBanish(p, run))).Where(p => p.Why is not null).OrderBy(p => p.Pick.Score).FirstOrDefault();
        if (banish.Why is null) return advice;
        var then = kept is not null ? $"take {(kept.Position > 0 ? $"{kept.Position}: " : "")}{kept.Name}" : char.ToLowerInvariant(advice.Headline[0]) + advice.Headline[1..];
        var number = banish.Pick.Position > 0 ? $"{banish.Pick.Position}: " : "";
        return advice with { Banish = banish.Pick, Headline = $"Banish {number}{banish.Pick.Name}, then {then}", Confidence = $"{banish.Why} {Left(offer.Banishes.Value, "banish")} {advice.Confidence}".Trim() };
    }

    private static string Left(int count, string what) => $"You have {count} {(count == 1 ? what : what == "banish" ? "banishes" : what + "s")} left on this map, and unused ones are lost.";

    /// <summary>Why the run is better off without this weapon card, or null if it isn't.</summary>
    private string? WhyBanish(RankedPick pick, Snapshot run)
    {
        if (pick.InBuild == BuildRole.Part) return null;
        var held = run.Weapons.FirstOrDefault(w => w.Name.Equals(pick.Name, StringComparison.OrdinalIgnoreCase)) ?? run.Weapons.FirstOrDefault(w => w.Type.Equals(pick.Name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
        // A new weapon can stay as long as the build has a slot to spare and the weapon serves it.
        if (held is null)
            return Target is { } build && (pick.InBuild == BuildRole.Outside || build.Weapons.Count >= SlotsOf(run))
                ? $"{pick.Name} isn't part of {build.Name}. It won't be offered again in this run, so the weapons you want come sooner." : null;

        // Its ordinary upgrade against the ordinary card that would come instead.
        double Worth(HeldWeapon w) => Math.Log(1 + ShareOf(w, run).Expected * OrdinaryUpgrade) * (Target is null || IsPart(w) ? 1 : OutsideWeapon);
        var others = run.Weapons.Where(w => w != held).ToList();
        var instead = (others.Sum(Worth) * WeaponWeight + ArmorPieces * ArmorWeight * OrdinaryArmor) / (others.Count * WeaponWeight + ArmorPieces * ArmorWeight);
        return Worth(held) >= instead ? null
            : $"{(Target is { } chosen ? $"{pick.Name} isn't part of {chosen.Name}" : $"{pick.Name} does little of your damage")}. You keep the weapon, but its upgrades stop coming in this run, so better cards come more often.";
    }

    private bool IsPart(HeldWeapon weapon) => knowledge.HeldWeapon(weapon.Name, weapon.Type) is { } thing && ChosenParts().Any(thing.SameSlotAs);
}
