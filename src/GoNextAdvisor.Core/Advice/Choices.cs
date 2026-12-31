using System.Globalization;
using System.Text.RegularExpressions;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>Advice for what the game offers right now: cards, shops, vaults, altars, statues, anvils and chests.</summary>
public sealed partial class Advisor
{
    // Links between texts are guesses, so for a live choice they only break near-ties.
    private double LiveLink => Creative ? 0.02 : 0.01;
    private const string Difficulty = "difficulty";
    // Below every real score: the game refuses to hand it over.
    private const double Refused = -2;
    // About the average worth of one stat on the Common armor cards of a live run.
    private const double RandomStat = 0.012;
    // From here on, a free item is good enough for any build.
    private const double WorthKeeping = 0.2;
    private const double SaveUpTo = 1.5;
    // Scores this close are equal, as far as our numbers go.
    private const double Tie = 0.005;
    // Below any item that works at once and belongs to the build, and above most that don't.
    private const double SleepingPart = 0.3;
    // A weapon can't be given back, so one that takes the slot of a missing part is worse than any other card and than no card.
    private const double TakesSlot = -0.02;
    // The game rounds these down, so a part of one waits for the next.
    private static readonly string[] Whole = ["projectiles", "jumps"];
    private static readonly string[] Protects = ["heal", "shield", "unhurt", "maxhp", "evasion", "armor"];

    /// <summary>Puts the choices in order and names one.</summary>
    public PickAdvice Advise(Offer offer, Snapshot run)
    {
        var build = BuildOf(run);
        var model = new DamageModel(run);
        if (offer.Kind == ChoiceKind.Mixer && offer.Cards.Count > 0) return AdviseMixer(offer, run, model);
        if (offer is { Kind: ChoiceKind.PhoneBooth, Booth: not null }) return AdviseBooth(offer, run, model);
        var advice = Conclude(offer.Cards.Select(card =>
        {
            var pick = card.Kind switch
            {
                CardKind.Weapon => ScoreWeaponCard(card, run, build, model),
                CardKind.Item => ScoreOfferedItem(card, run, build, model),
                CardKind.Pact => ScorePact(card, model),
                CardKind.HeldWeapon => ScoreAnvil(card, run),
                _ => ScoreCard(card, build, model),
            };
            if (card.Doubled) pick = pick with { Score = pick.Score * (pick.Score > 0 ? 1.8 : 1), Reasons = [.. pick.Reasons.Take(2), "Glitched Cartridge makes it count twice."] };
            return pick with { Position = card.Position, Price = card.Price, Kind = card.Kind, TooExpensive = card.Price > run.Gold };
        }), offer, run.Gold);
        if (offer.Kind == ChoiceKind.Anvil && run.Weapons.Count == 1 && advice.TakeOne)
            return advice with { Headline = "Don't forge yet", TakeOne = false, IsGuess = false, Confidence = $"{run.Weapons[0].Name} is your only weapon, and the anvil keeps it for a minute. Come back with a second weapon." };
        advice = WithBuildNote(advice);
        if (offer.Kind == ChoiceKind.LevelUp) advice = WithCharges(advice, offer, run, model);
        return model.Urgency < LowHealth || advice.TakeAll || !advice.TakeOne ? advice
            : advice with { Confidence = $"{advice.Confidence} Your health is low, so survival counts more.".Trim() };
    }

    private RankedPick ScoreCard(OfferedCard card, IReadOnlyList<Thing> build, DamageModel model)
    {
        if (card.Kind == CardKind.Passive && Passives.Of(card.Name, model) is { } passive) return ScorePassive(card, passive, model);
        var amounts = AmountsOf(card, out var unknown);
        var allKnown = unknown.Count == 0;
        var random = RandomStats().Match(card.Description) is { Success: true } r ? int.Parse(r.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        if (amounts.Count == 0 && card.Kind == CardKind.Stat && !allKnown)
            return new(card.Name, card.Description, card.Tier, 0.001 * card.Tier, [$"The advisor can't value {string.Join(" or ", unknown)}."], "No known value") { Guess = true };
        if (amounts.Count == 0)
            return random > 0
                ? new(card.Name, card.Description, card.Tier, RandomStat * random * (1 + 0.5 * card.Tier), [$"Gives {random} random {(random == 1 ? "stat" : "stats")}, so it may not fit your build."], "An average, because the stats are random") { Guess = true }
                : new(card.Name, card.Description, card.Tier, 0.03 + 0.02 * card.Tier, ["Its text has no number that the advisor can value."], "Ranked by rarity only") { Guess = true };

        var harder = amounts.Remove(Difficulty, out var d) ? d : 0;
        // Only for a passive that this version doesn't know: its bonus often has a condition that the advisor can't check, so it counts for half.
        var share = card.Kind == CardKind.Passive ? 0.5 : 1;
        var gain = amounts.Aggregate(new Gain(), (g, a) => g + model.Of(a.Key, Counting(a.Key, a.Value, model))) * share;
        var forBuild = amounts.Aggregate(new Gain(), (g, a) => g + ForBuild(a.Key, model.Of(a.Key, Counting(a.Key, a.Value, model)), model)) * share;
        var thing = new Thing { Key = "@card", Name = "This card", Kind = ThingKind.Card, Tier = card.Tier };
        foreach (var stat in amounts.Where(a => a.Value > 0 && StatTags.ContainsKey(a.Key))) knowledge.AddGives(thing.Gives, StatTags[stat.Key]);
        var fit = engine.FitFor(thing, build, Enough(model));
        var score = model.Worth(forBuild + model.Harder(harder), Goal) + LiveLink * Math.Min(2, fit.Value) + RandomStat * random;

        var reasons = new List<string>();
        if (WorthOf(amounts, gain) is { } worth) reasons.Add(worth);
        if (CritNote(amounts.GetValueOrDefault(CritChance), model) is { } full) reasons.Add(full);
        var (place, bonus, why) = PlaceOf(thing, amounts.Where(a => a.Value > 0).Select(a => a.Key), 0, model);
        score += bonus;
        if (why is not null) reasons.Add(why);
        foreach (var (stat, amount) in amounts.Where(a => Whole.Contains(a.Key) && WholeOnes(a.Key, a.Value, model) < 1 && a.Value > 0))
            reasons.Add($"+{amount:0.##} {Stats.ByKey[stat].Name.ToLowerInvariant()} does nothing until your total reaches the next whole number, so it counts for half.");
        if (!allKnown && card.Kind == CardKind.Stat) reasons.Add($"The advisor can't value {string.Join(" or ", unknown)}, so that part doesn't count.");
        if (harder > 0) reasons.Insert(Math.Min(1, reasons.Count), HarderNote(harder, model));
        reasons.AddRange(fit.Conflicts.Take(1).Select(c => c.Explanation));
        reasons.AddRange(fit.Links.DistinctBy(l => l.Tag.Id).Take(2).Select(l => l.Explanation));
        var basis = card.Kind == CardKind.Passive ? "Its bonus may have a condition, so it counts for half" : allKnown ? "Numbers from the card, their worth is our estimate" : "Part of this card has no known value";
        return new(card.Name, card.Description, card.Tier, score, reasons.Take(3).ToList(), basis) { Guess = card.Kind == CardKind.Passive || !allKnown, InBuild = place };
    }

    /// <summary>A level-up passive. Its numbers only hold under a condition, so they aren't read off the card.</summary>
    private RankedPick ScorePassive(OfferedCard card, PassiveWorth passive, DamageModel model)
    {
        var thing = new Thing { Key = "@card", Name = card.Name, Kind = ThingKind.Card, Tier = card.Tier };
        var (place, bonus, why) = PlaceOf(thing, [passive.Stat], 0, model);
        var worth = model.Worth(passive.Gain, Goal);
        var effect = worth < 0.005 ? "It does almost nothing for you now." : $"On average {EffectOf(passive.Gain)}.";
        return new(card.Name, card.Description, card.Tier, model.Worth(ForBuild(passive.Stat, passive.Gain, model), Goal) + bonus, why is null ? [effect] : [effect, why], "The effect is the game's text, how often it works is our estimate")
            { Guess = true, InBuild = place };
    }

    private static double WholeOnes(string stat, double amount, DamageModel model) => Math.Floor(model.Now(stat) + amount + 1e-6) - Math.Floor(model.Now(stat) + 1e-6);

    /// <summary>Half of what the player gets at once, and half of what it adds up to with later bonuses.</summary>
    private static double Counting(string stat, double amount, DamageModel model) => Whole.Contains(stat) ? (WholeOnes(stat, amount, model) + amount) / 2 : amount;

    /// <summary>
    /// What a card changes, by stat. The game's own amounts come first, where the text confirms them. The
    /// text adds what the game doesn't list, which is everything on a blessing.
    /// </summary>
    /// <param name="unknown">The names of bonuses that have no value here, such as "elite spawn".</param>
    internal static Dictionary<string, double> AmountsOf(OfferedCard card, out List<string> unknown)
    {
        var amounts = new Dictionary<string, double>();
        foreach (var (stat, amount) in card.Amounts)
            if (Confirm(stat, amount, card.Description) is { } real) amounts[stat] = real;
        var confirmed = amounts.Count;
        var written = BonusesIn(card.Description, out unknown);
        // The game's amounts already explain every number in the text, so an unusual name for a stat hides nothing.
        if (confirmed > 0 && confirmed >= Bonus().Count(card.Description)) unknown.Clear();
        foreach (var (stat, amount) in written) amounts.TryAdd(stat, amount);
        unknown.AddRange(card.Amounts.Keys.Where(k => !amounts.ContainsKey(k)).Select(k => Stats.ByKey[k].Name.ToLowerInvariant()).Except(unknown).ToList());
        return amounts;
    }

    private static readonly (string Name, string Key)[] BonusNames = Stats.All.Select(s => (s.Name, s.Key)).Concat(
    [
        ("Projectile Count", "projectiles"), ("Proj. Count", "projectiles"), ("Proj. Size", "projsize"), ("Proj. Speed", "projspeed"), ("Crit Dmg", "critdamage"), ("Max HP", "maxhp"),
        ("HP Regen", "regen"), ("Elite Damage", "elitedamage"), ("Powerup Multiplier", "poweruppower"), ("Jump", "jumps"), ("XP", "xp"), ("Gold", "gold"), ("Difficulty", Difficulty),
    ]).OrderByDescending(n => n.Item1.Length).ToArray();

    internal static Dictionary<string, double> BonusesIn(string text) => BonusesIn(text, out _);

    /// <summary>Bonuses written as "+7% Pickup Range", by stat.</summary>
    internal static Dictionary<string, double> BonusesIn(string text, out List<string> unknown)
    {
        unknown = [];
        var found = new Dictionary<string, double>();
        foreach (Match m in Bonus().Matches(text))
        {
            var rest = text[(m.Index + m.Length)..];
            // The longest name wins, so "Damage vs elites" isn't read as "Damage".
            if (BonusNames.FirstOrDefault(n => rest.StartsWith(n.Name, StringComparison.OrdinalIgnoreCase)) is not { Name: not null } name)
            {
                if (rest.Split('\n')[0].Trim() is { Length: > 0 } other && char.IsLetter(other[0])) unknown.Add(other.ToLowerInvariant());
                continue;
            }
            var number = double.Parse(m.Groups["n"].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * (m.Groups["sign"].Value == "+" ? 1 : -1);
            var percent = m.Groups["p"].Success;
            // "+10% Max HP" is a share of something we'd have to guess, so only matching units count.
            if (percent != (name.Key == Difficulty || Stats.ByKey[name.Key].Unit == StatUnit.Percent)) { unknown.Add(name.Name.ToLowerInvariant()); continue; }
            found.TryAdd(name.Key, percent ? number / 100 : number);
        }
        return found;
    }

    /// <summary>What the numbers do for this build, for example "+10% crit chance: about 9% more damage for your build."</summary>
    private static string? WorthOf(IReadOnlyDictionary<string, double> stats, Gain gain)
    {
        if (stats.Count == 0) return null;
        var plain = string.Join(", ", stats.Select(s => $"{(s.Value >= 0 ? "+" : "")}{Stats.ByKey[s.Key].Format(s.Value)} {Stats.ByKey[s.Key].Name.ToLowerInvariant()}"));
        return $"{plain}: {EffectOf(gain)}.";
    }

    /// <summary>What added difficulty does, in words.</summary>
    internal static string HarderNote(double harder, DamageModel model) =>
        $"It also adds {harder * 100:0.#}% difficulty for the rest of the run: monsters and bosses get more health, which feels like {EffectOf(model.Harder(harder) with { Growth = 0 })}.";

    /// <summary>A gain in words, largest part first, for example "about 9% more damage and 2% more survival".</summary>
    internal static string EffectOf(Gain gain)
    {
        var parts = new[] { (Size: gain.Attack, What: "damage"), (Size: gain.Defence, What: "survival"), (Size: gain.Growth, What: "growth") }
            .Select(g => (Percent: (Math.Exp(Math.Abs(g.Size)) - 1) * 100, Text: $"{(g.Size > 0 ? "more" : "less")} {g.What}")).Where(g => g.Percent >= 0.5)
            .OrderByDescending(g => g.Percent).Select(g => $"{g.Percent:0}% {g.Text}").ToList();
        return parts.Count == 0 ? "hardly any effect on your build" : "about " + (parts.Count == 3 ? $"{parts[0]}, {parts[1]} and {parts[2]}" : string.Join(" and ", parts));
    }

    private RankedPick ScoreWeaponCard(OfferedCard card, Snapshot run, IReadOnlyList<Thing> build, DamageModel model)
    {
        var held = run.Weapons.FirstOrDefault(w => w.Name.Equals(card.Name, StringComparison.OrdinalIgnoreCase))
            ?? run.Weapons.FirstOrDefault(w => w.Type.Equals(card.Name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
        return held is not null ? ScoreUpgrade(card, held, run, model) : ScoreNewWeapon(card, run, build, model);
    }

    // Levels in the build's main weapon last the whole run. Levels in a weapon from outside it only help until the parts are there.
    private const double MainWeapon = 1.25, OutsideWeapon = 0.5;

    private RankedPick ScoreUpgrade(OfferedCard card, HeldWeapon held, Snapshot run, DamageModel model)
    {
        var (measured, share) = ShareOf(held, run);
        var lines = WeaponCard.Read(card.Description);
        var better = lines.Count > 0 ? WeaponCard.Factor(lines, model, held) : 1 + 0.12 * (1 + 0.6 * card.Tier);
        var score = Math.Log(Math.Max(0.1, 1 + share * (better - 1)));
        var reasons = new List<string>();
        if (lines.Count > 0) reasons.Add($"{Capital(string.Join(", ", lines.Take(3).Select(WeaponCard.Describe)))}: about {(better - 1) * 100:0}% more damage from {held.Name}.");
        else reasons.Add($"Levels up {held.Name}, now level {held.Level}.");
        if (lines.FirstOrDefault(l => l.Label == "Crit Chance") is { } crit && crit.New / 100 + model.Now(CritChance) > 1)
            reasons.Add($"Its hits reach 100% crit chance with this. What is above that counts as crit damage.");
        if (measured > 0) reasons.Add($"{held.Name} did {measured * 100:0}% of your weapon damage so far.");
        var place = BuildRole.None;
        if (Target is { } target && knowledge.HeldWeapon(held.Name, held.Type) is { } weapon)
        {
            var part = target.Weapons.ToList().FindIndex(n => knowledge.Weapons.Values.First(w => w.Name == n).SameSlotAs(weapon));
            place = part >= 0 ? BuildRole.Part : BuildRole.Outside;
            if (score > 0) score *= part switch { 0 => MainWeapon, > 0 => 1, _ => OutsideWeapon };
            reasons.Insert(1, part switch { 0 => $"It is the main weapon of {target.Name}, the build you chose.", > 0 => $"It is a weapon of {target.Name}, the build you chose.", _ => $"It isn't part of {target.Name}, the build you chose, so it counts for half." });
        }
        return new(card.Name, card.Description, card.Tier, score, reasons, lines.Count > 0 ? "Numbers from the card, their worth is our estimate" : "Ranked by rarity only") { Guess = lines.Count == 0, InBuild = place };
    }

    /// <summary>What an upgrade of a held weapon scores, without the words.</summary>
    private double UpgradeValue(HeldWeapon held, double share, IEnumerable<UpgradeLine> lines, DamageModel model)
    {
        var score = Math.Log(Math.Max(0.1, 1 + share * (WeaponCard.Factor(lines, model, held) - 1)));
        if (score <= 0 || Target is not { } target || knowledge.HeldWeapon(held.Name, held.Type) is not { } weapon) return score;
        var part = target.Weapons.ToList().FindIndex(n => knowledge.Weapons.Values.First(w => w.Name == n).SameSlotAs(weapon));
        return score * part switch { 0 => MainWeapon, > 0 => 1, _ => OutsideWeapon };
    }

    /// <summary>A weapon's measured share of the damage, and the share to expect from now on.</summary>
    private static (double Measured, double Expected) ShareOf(HeldWeapon weapon, Snapshot run) => DamageModel.ShareOf(weapon, run.Weapons);

    // What a further weapon is worth, by how many you hold.
    // A second one can wait for a good offer at first, and gets more pressing with every level.
    private static double WorthOfSlot(int held, int level) => held switch { 0 => 0.5, 1 => Math.Clamp(0.18 + 0.01 * (level - 5), 0.18, 0.35), 2 => 0.12, 3 => 0.05, _ => 0.02 };

    private RankedPick ScoreNewWeapon(OfferedCard card, Snapshot run, IReadOnlyList<Thing> build, DamageModel model)
    {
        var weapon = knowledge.Weapons.Values.FirstOrDefault(w => w.Name.Equals(card.Name, StringComparison.OrdinalIgnoreCase));
        if (weapon is null) return new(card.Name, card.Description, card.Tier, 0.02, ["The advisor doesn't know this weapon."], "No data") { Guess = true };

        var fit = engine.FitFor(weapon, build, Enough(model));
        var works = Math.Clamp(fit.Value, 0, 2) / 2;
        var score = WorthOfSlot(run.Weapons.Count, run.Level) * (0.3 + 0.7 * works) + 2 * LiveLink * works;
        var reasons = new List<string>();
        var (place, bonus, why) = PlaceOf(weapon, weapon.Stats.Keys, 0, model);
        if (Target is { } target)
        {
            if (why is not null) reasons.Add(why);
            score += bonus;
            if (place == BuildRole.Part) score -= 0.01 * target.Weapons.ToList().FindIndex(n => knowledge.Weapons.Values.First(w => w.Name == n).SameSlotAs(weapon));
            else
            {
                // Weapons can't be given back, so one from outside the build may take the place of a part.
                var needed = target.Weapons.Where(n => !run.Weapons.Any(w => knowledge.HeldWeapon(w.Name, w.Type) is { } held && held.SameSlotAs(knowledge.Weapons.Values.First(t => t.Name == n)))).ToList();
                if (needed.Count > 0 && needed.Count >= SlotsOf(run) - run.Weapons.Count)
                {
                    score = Math.Min(score, TakesSlot);
                    reasons.Insert(0, $"It would take the slot you need for {needed[0]}.");
                }
                else score *= 0.5;
            }
        }
        if (weapon.Key == "Donation")
        {
            // Its text: +1% damage for each 30 gold, up to +300%.
            var gold = Math.Min(3, run.Gold / 3000.0);
            score += 0.04 * (gold - 0.5);
            reasons.Add($"It gets +1% damage per 30 gold you hold, so +{gold * 100:0}% now.");
        }
        if (run.Weapons.Count == 1 && place != BuildRole.Outside) reasons.Add($"You are at level {run.Level} with one weapon, and a second one covers what the first can't.");
        else if (run.Weapons.Count == 3 && place != BuildRole.Part) reasons.Add("A fourth weapon splits your upgrades.");
        reasons.AddRange(fit.Links.Take(1).Select(l => l.Explanation).Where(e => !reasons.Contains(e)));
        if (reasons.Count == 0) reasons.Add(NothingYet);
        return new(card.Name, card.Description, card.Tier, score, reasons.Take(3).ToList(), place == BuildRole.Part ? "The build you chose" : "How its text fits your build") { Guess = place != BuildRole.Part, InBuild = place };
    }

    private RankedPick ScoreOfferedItem(OfferedCard card, Snapshot run, IReadOnlyList<Thing> build, DamageModel model)
    {
        if (card.AtLimit)
            return new(card.Name, card.Description, card.Tier, Refused, ["You already hold as many as the game allows, so you can't take it."], "The game's own limit");
        if (knowledge.Items.GetValueOrDefault(card.Name) is not { } item)
            return new(card.Name, card.Description, card.Tier, 0.02 + 0.02 * card.Tier, ["The advisor doesn't know this item, so read its text."], "Ranked by rarity only") { Guess = true };

        var pick = ScoreItem(item, build, model, run.Items.FirstOrDefault(i => i.Name == item.Name)?.Count ?? 0, run, LiveLink);
        var holds = run.Items.Any(i => i.Name == item.Name);
        if (pick.Score <= -0.5)
        {
            // A missing part of the build is worth having before the part that wakes it up. A useless extra copy isn't.
            var (part, _, whyPart) = PlaceOf(item, item.Stats.Keys, run.Items.FirstOrDefault(i => i.Name == item.Name)?.Count ?? 0, model);
            return part == BuildRole.Part && !holds ? pick with { Score = SleepingPart, InBuild = part, Reasons = [whyPart!, .. pick.Reasons.Take(2)] } : pick with { InBuild = part };
        }
        var reasons = pick.Reasons.ToList();
        var numberless = item.Stats.Count == 0 && item.Conditional.Count == 0 && item.Key != Gluttony;
        var worth = numberless ? Growth.Of(item.Name, run, model, RunMinutes) : null;
        if (worth is not null)
        {
            // Protection that only builds up later doesn't help a player who is low on health now.
            var (now, later) = (worth.Now.Defence, worth.Average.Defence);
            var gain = worth.Average with { Defence = now + (later - now) / (model.Urgency * model.Urgency) };
            pick = pick with { Score = pick.Score + model.Worth(gain, Goal), Guess = worth.Rough, Basis = "Numbers from the item text and the game's code, how the run goes on is our estimate" };
            if (reasons is [NothingYet]) reasons = [];
            reasons.Insert(0, worth.Reason);
        }
        if (numberless && worth is not { Partly: false })
        {
            // Rarity says a little about an effect without a number. It must not beat a known effect just by being unknown.
            var protects = Protects.Any(item.Gives.ContainsKey) ? model.Worth(new Gain(0, 0.02, 0), Goal) : 0;
            pick = pick with { Score = pick.Score + 0.015 * item.Tier + protects, Guess = true };
            if (worth is null) pick = pick with { Basis = "Rarity, because its effect has no number to compare" };
        }
        if (reasons is [NothingYet]) reasons = [numberless ? "Its text has no number that the advisor can compare, so its rarity counts a little." : "Its bonus works part of the time, whatever else you hold."];
        if (item.Key == Terms && run.Items.FirstOrDefault(i => i.Name == item.Name) is not { Count: >= TermsDoublings })
        {
            pick = pick with { Score = pick.Score + model.Worth(model.Of("maxhp", -0.5 * model.MaxHealth), Goal) };
            reasons.Insert(0, "It doubles your damage but halves your max HP.");
        }
        var wanted = item.Stats.Concat(item.Conditional.Select(c => KeyValuePair.Create(c.Stat, c.Amount * Share(c.Tag, item, build)))).Select(a => (a.Key, Gain: model.Of(a.Key, a.Value))).Aggregate(new Gain(), (g, a) => g + a.Gain * (WantedStat * Weight(a.Key, a.Gain, model)));
        if (worth is { Stats.Count: > 0 }) wanted += worth.Average * (WantedStat * worth.Stats.Sum(s => Weight(s, worth.Average, model)) / worth.Stats.Count);
        var (place, bonus, why) = PlaceOf(item, [.. item.Stats.Where(a => a.Value > 0).Select(a => a.Key), .. item.Conditional.Where(c => c.Amount > 0).Select(c => c.Stat), .. worth?.Stats ?? []], run.Items.FirstOrDefault(i => i.Name == item.Name)?.Count ?? 0, model);
        // Being a part, or on the list to avoid, says more than the numbers. Feeding the build comes after them.
        if (why is not null) reasons.Insert(place == BuildRole.Feeds ? Math.Min(1, reasons.Count) : 0, why);
        if (CritNote(item.Stats.GetValueOrDefault(CritChance), model) is { } full && !(place == BuildRole.Part && bonus == 0)) reasons.Insert(0, full);
        reasons = reasons.Distinct().ToList();
        // The build is a reason of its own, also for a part whose effect has no number.
        if (place == BuildRole.Part && !holds) pick = pick with { Guess = false };
        // Gold also buys chests, so of two equal items the cheaper one is better.
        var cost = card.Price is > 0 and var price && run.Gold > 0 ? 0.03 * Math.Min(1, (double)price / run.Gold) : 0;
        var score = pick.Score + model.Worth(wanted, Goal) + bonus - cost;
        // However strong it is by itself, the build was written to go without it.
        if (Target?.Avoid.Contains(item.Name) == true) score = Math.Min(score, Avoided);
        return pick with { Score = score, InBuild = place, Reasons = reasons.Take(3).ToList() };
    }

    // The game multiplies the stat that goes up by 1.15 and the one that goes down by 0.87. Lifesteal gets 8% instead.
    private RankedPick ScorePact(OfferedCard card, DamageModel model)
    {
        const double up = 0.15, down = -0.13, lifesteal = 0.08;
        double Amount(string stat, double share) => stat switch
        {
            "maxhp" => share * model.MaxHealth,
            "lifesteal" when share > 0 => lifesteal,
            _ => share * model.Now(stat),
        };
        var plus = card.Pact.Up is { } u ? model.Of(u, Amount(u, up)) : default;
        var minus = card.Pact.Down is { } d ? model.Of(d, Amount(d, down)) : default;
        var known = card.Pact is { Up: not null, Down: not null };
        var reasons = new List<string> { $"{card.Name}: {EffectOf(plus)}.", $"{card.Description}: {EffectOf(minus)}." };
        if (Target is { } build && card.Pact.Down is { } costs && Wanted(costs)) reasons.Insert(0, $"{build.Name}, the build you chose, needs the stat that goes down.");
        if (!known) reasons.Add("The advisor can't value one of the two stats.");
        return new(card.Name, card.Description, card.Tier, model.Worth(ForBuild(card.Pact.Up ?? "", plus, model) + ForBuild(card.Pact.Down ?? "", minus, model), Goal) - (known ? 0 : 0.03), reasons, "The game's pact amounts, their worth is our estimate") { Guess = !known, InBuild = Target is null ? BuildRole.None : Wanted(card.Pact.Up ?? "") ? BuildRole.Feeds : BuildRole.Outside };
    }

    private RankedPick ScoreAnvil(OfferedCard card, Snapshot run)
    {
        var weapon = run.Weapons.FirstOrDefault(w => w.Name == card.Name);
        var (measured, share) = weapon is null ? (0, 0) : ShareOf(weapon, run);
        var reasons = new List<string> { measured > 0 ? $"It did {measured * 100:0}% of your weapon damage so far, so levels help most here." : $"{card.Description}. There is no damage count for it yet." };
        // Levels stay with a weapon, so one that the build doesn't use needs twice the damage to be worth them.
        var place = Target is null || weapon is null || knowledge.HeldWeapon(weapon.Name, weapon.Type) is not { } thing ? BuildRole.None : ChosenParts().Any(thing.SameSlotAs) ? BuildRole.Part : BuildRole.Outside;
        if (place == BuildRole.Part) reasons.Insert(0, $"It is a weapon of {Target!.Name}, the build you chose.");
        reasons.Add(run.Weapons.Count > 1 ? "You fight without it for a minute." : "It is your only weapon, and it is gone for a minute.");
        return new(card.Name, card.Description, card.Tier, share * (place == BuildRole.Outside ? 0.5 : 1) + 0.001 * (weapon?.Level ?? 0), reasons, measured > 0 ? "The game's own damage count" : "Ranked by level") { Guess = measured == 0, InBuild = place };
    }

    /// <summary>The highest score. Between equals, a part of the build, then what feeds it, then the cheaper one, then the first on the screen.</summary>
    private static RankedPick? BestOf(IEnumerable<RankedPick> picks)
    {
        var all = picks.ToList();
        return all.Where(p => p.Score > all.Max(o => o.Score) - Tie).OrderBy(p => p.InBuild).ThenBy(p => p.Price ?? 0).ThenByDescending(p => p.Score).ThenBy(p => p.Position).FirstOrDefault();
    }

    /// <summary>Always names one choice, because that is what the player has to make.</summary>
    private static PickAdvice Conclude(IEnumerable<RankedPick> picks, Offer offer, int gold = 0)
    {
        var ranked = picks.OrderBy(p => p.TooExpensive).ThenByDescending(p => p.Score).ThenBy(p => p.Position).ToList();
        if (BestOf(ranked.Where(p => p.TooExpensive == ranked[0].TooExpensive)) is { } first) ranked = [first, .. ranked.Where(p => p != first)];
        if (ranked.Count == 0) return new("Nothing to compare", ranked, false) { TakeOne = false };
        var best = ranked[0];
        if (offer.TakeAll && ranked.Count > 1)
            return new(ranked.Count == 2 ? "Take both cards" : $"Take all {ranked.Count} cards", ranked, false) { TakeAll = true, Confidence = $"Planetary Alignment gives you every card on this level. Start with {best.Position}: {best.Name}." };
        // The game numbers its choices, so the number says which one to press.
        var name = best.Position > 0 ? $"{best.Position}: {best.Name}" : best.Name;
        PickAdvice Take(string text) => new(text, ranked, false);
        PickAdvice Leave(string text, string why) => new(text, ranked, false) { TakeOne = false, Confidence = why };

        if (offer.Kind == ChoiceKind.Chest) return ConcludeChest(ranked, offer);
        if (best.Score <= Refused && !ranked.Any(p => p.Score > Refused)) return Leave("Leave", "You hold as many of each as the game allows.");
        var dream = BestOf(ranked.Where(p => p.TooExpensive));
        var unsure = dream is not null && (dream.Guess || ranked.Any(p => p != dream && p.TooExpensive && dream.Score - p.Score < Close));
        if (best.TooExpensive || best.Score < 0 && dream?.Score > 0)
            return dream!.Score > 0 ? Leave($"Save up for {dream.Position}: {dream.Name}", $"You need {dream.Price - gold:N0} more gold. Prices rise with time.{(unsure ? " This is a guess." : "")}") with { IsGuess = unsure }
                : Leave("Buy nothing", "None of these helps your build. Keep the gold.");
        // A merchant sells one thing only, so a missing part that is nearly paid for beats something else now.
        if (offer.Kind == ChoiceKind.Merchant && dream is { InBuild: BuildRole.Part } && best.InBuild != BuildRole.Part && dream.Score - best.Score >= Clear && dream.Price <= SaveUpTo * gold)
            return Leave($"Save up for {dream.Position}: {dream.Name}", $"It is a part of your build, and you need only {dream.Price - gold:N0} more gold. This merchant sells you one thing. Prices rise with time.");
        if (offer.Kind == ChoiceKind.Statue && best.Score <= 0) return Leave("Leave the statue", "Every pact costs your build more than it gives.");
        if (offer.Kind == ChoiceKind.Merchant && best.Score < 0) return Leave("Buy nothing", "None of these helps your build. Keep the gold.");

        var next = ranked.Skip(1).FirstOrDefault(p => !p.TooExpensive);
        var lead = next is null ? double.PositiveInfinity : best.Score - next.Score;
        // Anvil scores are shares of damage, not gains.
        var isGuess = offer.Kind is not ChoiceKind.Anvil && (best.Guess || lead < Close) || offer.Kind == ChoiceKind.Anvil && best.Guess;
        var confidence = next is null ? "" : best.Guess ? "A guess: there is little to go on for this one."
            : lead < Close ? $"A guess: it is only slightly ahead of {next.Name}." : lead >= Clear ? "A clear choice." : $"Better than {next.Name} for your build.";
        if (dream is not null && dream.Score - best.Score >= Clear)
            confidence = $"{confidence} {dream.Name} would be better, but you need {dream.Price - gold:N0} more gold.".Trim();

        if (offer.Kind == ChoiceKind.Vault && offer.Rerolls > 0 && best.InBuild == BuildRole.Outside && best.Score < WorthKeeping)
            return new("Reroll", ranked, true) { Confidence = $"None of these serves your build. If you keep them, take {name}." };
        if (offer.Kind is ChoiceKind.LevelUp or ChoiceKind.Vault && best.Score < Weak && offer.Rerolls > 0)
            return new("Reroll", ranked, true) { Confidence = $"All of these are weak for your build. If you keep them, take {name}." };
        var verb = offer.Kind switch { ChoiceKind.Merchant when best.Price > 0 => "Buy", ChoiceKind.Anvil => "Forge", _ => "Take" };
        return Take($"{verb} {name}") with { Confidence = confidence, IsGuess = isGuess };
    }

    /// <summary>A chest gives everything it shows, so the only choice is to banish its item. A second item comes along by itself.</summary>
    private static PickAdvice ConcludeChest(List<RankedPick> ranked, Offer offer)
    {
        var item = ranked.MinBy(p => p.Position)!;
        if (ranked.Count == 1 && item.Score < 0 && offer.Banishes > 0)
            return new($"Banish {item.Name}", ranked, false) { TakeOne = false, Confidence = $"It doesn't help your build, and you have {offer.Banishes} {(offer.Banishes == 1 ? "banish" : "banishes")} left." };
        return ranked.Count == 1 ? new($"Take {item.Name}", ranked, false) : new("Take both", ranked, false) { Confidence = "The second item comes with the first." };
    }

    private static string Capital(string text) => text == "" ? "" : char.ToUpperInvariant(text[0]) + text[1..];

    [GeneratedRegex(@"(?<sign>[+\-−])\s*(?<n>\d+(?:[.,]\d+)?)\s*(?<p>%)?\s*")]
    private static partial Regex Bonus();
    [GeneratedRegex(@"random stats?\s*[×x]\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex RandomStats();
}
