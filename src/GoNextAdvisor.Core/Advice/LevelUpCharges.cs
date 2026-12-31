using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>
/// Reroll, skip and banish on the level-up screen. The rules are from the game's code, build 27707576:
/// a banish removes a weapon card for the rest of the run and leaves the other cards to choose from, so it costs only its charge.
/// Armor can't be banished. Every map starts with 5 banishes, 3 skips and 3 rerolls, and what is left over is lost.
/// A skip gives up the level's card for +100% Luck on the next one. A reroll deals again with the same chances.
/// Once every weapon slot is full, the app knows what can be dealt, so it weighs the cards on the screen against a fresh deal.
/// </summary>
public sealed partial class Advisor
{
    // Reroll when four of five fresh deals would be better. With 3 rerolls a map, they are for the poor ones.
    private const double PoorDeal = 0.2;
    // With a free weapon slot the next deal isn't known well enough, so this is our estimate of what a skip is worth.
    private const double SkipWorth = 0.002;
    // Below this, a banish changes the next deals too little to talk about.
    private const double BanishGain = 0.0005;

    private sealed record DealValues(IReadOnlyList<(HeldWeapon Weapon, List<(int Rarity, double Value, double Chance)> Cards)> Weapons,
        List<(int Rarity, double Value, double Chance)> Armor);

    private DealValues ValuesOfDeals(Snapshot run, IReadOnlyList<Thing> build, DamageModel model)
    {
        var weapons = run.Weapons.Where(w => w.MaxLevel <= 0 || w.Level < w.MaxLevel).Select(w => (w,
            Enumerable.Range(0, CardRules.Rarities).SelectMany(r => CardRules.WeaponCards(w, r)
                .Select(c => (r, UpgradeValue(w, ShareOf(w, run).Expected, c.Lines, model), c.Chance))).ToList())).ToList();
        var armor = Enumerable.Range(0, CardRules.Rarities).SelectMany(r => CardRules.ArmorCards(r)
            .Select(c => (r, ScoreCard(new OfferedCard("Armor", c.Text, r, CardKind.Stat, new Dictionary<string, double>()), build, model).Score, c.Chance))).ToList();
        return new(weapons, armor);
    }

    private static CardOdds OddsOf(DealValues values, double luck, int cards, HeldWeapon? without = null, int weaponStep = 0)
    {
        var chances = CardRules.Chances(luck);
        IEnumerable<(double, double)> At(List<(int Rarity, double Value, double Chance)> list, int step) =>
            list.Select(c => (c.Value, c.Chance * Enumerable.Range(0, CardRules.Rarities).Where(r => Math.Min(r + step, CardRules.Rarities - 1) == c.Rarity).Sum(r => chances[r])));
        return new(values.Weapons.Where(w => w.Weapon != without).Select(w => (CardRules.WeaponWeight, At(w.Cards, weaponStep)))
            .Concat(Enumerable.Repeat((CardRules.ArmorWeight, At(values.Armor, 0).ToList().AsEnumerable()), CardRules.ArmorPieces)), cards);
    }

    private PickAdvice WithCharges(PickAdvice advice, Offer offer, Snapshot run, DamageModel model)
    {
        if (advice.TakeAll || advice.Picks.Count == 0) return advice;
        var best = advice.Picks[0];
        var luck = Math.Max(0, run.Stats.GetValueOrDefault("luck"));
        var shown = offer.Cards.Count;
        var deals = run.Weapons.Count > 0 && run.Weapons.Count >= SlotsOf(run) && shown >= 2 ? ValuesOfDeals(run, BuildOf(run), model) : null;
        var fresh = deals is null ? null : OddsOf(deals, luck, shown);
        var number = best.Position > 0 ? $"{best.Position}: " : "";

        if (fresh is not null && offer.Rerolls > 0)
        {
            var poor = best.InBuild != BuildRole.Part && best.Score < fresh.Below(PoorDeal);
            if (poor)
                advice = advice with { Headline = "Reroll", SuggestReroll = true, IsGuess = false, Confidence = $"At least four of five new deals would be better for you than these. If you keep them, take {number}{best.Name}. {Left(offer.Rerolls, "reroll")}" };
            else if (advice.SuggestReroll)
                advice = advice with { Headline = $"Take {number}{best.Name}", SuggestReroll = false, Confidence = "Not a great deal, but a new one is unlikely to be much better." };
        }

        // A face-down card is one random card, and a weapon card there is a rarity higher.
        var hidden = offer.HasMysteryCard ? deals is null ? SkipWorth : OddsOf(deals, luck, 1, weaponStep: 1).Expected : 0;
        var skipGain = deals is null ? SkipWorth : OddsOf(deals, luck + 1, shown).Expected - fresh!.Expected;
        if (!advice.SuggestReroll && offer.HasMysteryCard && best.Score < hidden)
            advice = new("Take the face-down card", advice.Picks, false) { TakeOne = false, IsGuess = true, Confidence = "On average it is worth more to you than any of the open cards." };
        else if (!advice.SuggestReroll && best.Score < skipGain && offer.Skips > 0)
            advice = new("Skip", advice.Picks, false) { TakeOne = false, Confidence = $"None of these helps your build much. Skipping gives you +100% Luck for the next cards, which is worth more. {Left(offer.Skips, "skip")}" };

        // Without any card left, the level would be over without a pick.
        if (offer.Banishes is not > 0 || advice.Picks.Count < 2) return advice;
        var kept = advice.TakeOne && !advice.SuggestReroll ? best : null;
        var banish = advice.Picks.Where(p => p != kept && p.Kind == CardKind.Weapon).Select(p => (Pick: p, Why: WhyBanish(p, run, deals, fresh, luck, shown))).Where(p => p.Why is not null).OrderBy(p => p.Pick.Score).FirstOrDefault();
        if (banish.Why is null) return advice;
        var then = kept is not null ? $"take {number}{kept.Name}" : char.ToLowerInvariant(advice.Headline[0]) + advice.Headline[1..];
        var banished = banish.Pick.Position > 0 ? $"{banish.Pick.Position}: " : "";
        return advice with { Banish = banish.Pick, Headline = $"Banish {banished}{banish.Pick.Name}, then {then}", Confidence = $"{banish.Why} {Left(offer.Banishes.Value, "banish")} {advice.Confidence}".Trim() };
    }

    private static string Left(int count, string what) => $"You have {count} {(count == 1 ? what : what == "banish" ? "banishes" : what + "s")} left on this map, and unused ones are lost.";

    /// <summary>Why the run is better off without this weapon card, or null if it isn't.</summary>
    private string? WhyBanish(RankedPick pick, Snapshot run, DealValues? deals, CardOdds? fresh, double luck, int shown)
    {
        if (pick.InBuild == BuildRole.Part) return null;
        var held = run.Weapons.FirstOrDefault(w => w.Name.Equals(pick.Name, StringComparison.OrdinalIgnoreCase)) ?? run.Weapons.FirstOrDefault(w => w.Type.Equals(pick.Name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
        // A new weapon can stay as long as the build has a slot to spare and the weapon serves it.
        if (held is null)
            return Target is { } build && (pick.InBuild == BuildRole.Outside || build.Weapons.Count >= SlotsOf(run))
                ? $"{pick.Name} isn't part of {build.Name}. It won't be offered again in this run, so the weapons you want come sooner." : null;

        // The average best card of a deal, with and without this weapon's upgrades in it. The main source of damage stays.
        if (deals is null || fresh is null || held == run.Weapons.MaxBy(w => ShareOf(w, run).Expected)) return null;
        if (OddsOf(deals, luck, shown, held).Expected - fresh.Expected < BanishGain) return null;
        return $"{(Target is { } chosen ? $"{pick.Name} isn't part of {chosen.Name}" : $"{pick.Name} does little of your damage")}. You keep the weapon, but its upgrades stop coming in this run, and the cards that come instead are worth more on average.";
    }
}
