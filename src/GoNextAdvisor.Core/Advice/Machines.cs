using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>Advice for the two machines that make items: the mixer and the phone booth.</summary>
public sealed partial class Advisor
{
    // An average needs a number for a missing part. In a direct choice it simply comes first (MissingPart).
    private const double PartByChance = 0.3;
    // What a player loses at most when a random item turns out to be useless or on the list to avoid.
    private const double BadResult = -0.1;
    // These add what they build up to the player's own stats, and the game's mixer only takes back what a copy gave at once.
    // From the code, build 27672196: none of them has an OnRemove.
    private static readonly HashSet<string> KeepsGrowth = ["Snowball", "Bootleg Excalibur", "Corsair", "Full Metal Jacket", "Participation Trophy", "Pocket Lint", Stockholm];
    private const string Stockholm = "Stockholm Syndrome", Boots = "Wanderer's Boots";
    private const int TopRarity = 9;
    // For a passive that this version doesn't know.
    private const double UnknownPassive = 0.05;
    private const int CopiesAtOnce = 8;

    private PickAdvice AdviseMixer(Offer offer, Snapshot run, DamageModel model)
    {
        var picks = offer.Cards.Select(card => ScorePair(card, offer.Results, run, model) with { Kind = card.Kind, Price = card.Price, TooExpensive = card.Price > run.Gold })
            .OrderByDescending(p => p.Score).ThenBy(p => p.Price).ToList();
        var best = picks[0];
        if (best.Score <= 0)
            return new("Don't mix", picks, false) { TakeOne = false, IsGuess = best.Score > -Close, Confidence = $"Two copies of what you hold are worth more to your build than one random item. The closest is {best.Name}. {best.Reasons[0]}" };
        if (best.TooExpensive)
            return new($"Save up to mix 2 × {best.Name}", picks, false) { TakeOne = false, IsGuess = true, Confidence = $"You need {best.Price - run.Gold:N0} more gold." };
        var others = picks.Skip(1).Count(p => p.Score > 0);
        var after = offer.Uses == 1 ? "This is the last use of the machine." : others > 0 ? $"The machine has {offer.Uses} uses left, so look here again after this one." : "Then stop, unless the new item changes the advice.";
        return new($"Mix 2 × {best.Name}", picks, false) { IsGuess = best.Guess || best.Score < Close, Confidence = $"The result is random, so this counts what you get on average. {after}" };
    }

    private RankedPick ScorePair(OfferedCard card, IReadOnlyList<MixResult> results, Snapshot run, DamageModel model)
    {
        var held = run.Items.First(i => i.Name == card.Name).Count;
        Snapshot With(int copies) => run with { Items = [.. run.Items.Select(i => i.Name == card.Name ? i with { Count = copies } : i).Where(i => i.Count > 0)] };
        var reasons = new List<string>();
        RankedPick Pick(double score, bool guess = false) => new(card.Name, "", card.Tier, score, reasons.Take(3).ToList(), "The average of what can come out, their worth is our estimate")
            { Guess = guess, InBuild = Target is null ? BuildRole.None : knowledge.Items.GetValueOrDefault(card.Name) is { } t && ChosenParts().Any(t.SameSlotAs) ? BuildRole.Part : BuildRole.Outside };

        if (knowledge.Items.GetValueOrDefault(card.Name) is not { } item)
        {
            reasons.Add("The advisor doesn't know this item, so keep it.");
            return Pick(-1, true);
        }
        if (held == 2 && Target is { } target && ChosenParts().Any(item.SameSlotAs))
        {
            reasons.Add($"These are your only two, and {item.Name} is part of {target.Name}, the build you chose.");
            return Pick(-1);
        }

        // The two copies that go in: what each would add if you didn't have it.
        var lost = WorthOfCopy(item, With(held - 1), model) + WorthOfCopy(item, With(held - 2), model);
        string? growth = null;
        // Near its limit, an item has little left to give.
        var toCome = run.Grown.TryGetValue(item.Name, out var full) ? Math.Clamp(1 - full / held, 0, 1) : 1;
        if (KeepsGrowth.Contains(item.Name))
        {
            lost *= toCome;
            growth = toCome < 0.01 ? "It can't grow any more, and you keep what it built up." : "You keep what it built up so far, and only lose what it would still add.";
            // The next kill cuts the bonus down to the limit of the copies that are left. Without any copy, nothing does.
            if (item.Name == Stockholm && held > 2 && full > held - 2)
            {
                lost -= model.Worth(model.Of("damage", held - 2 - full), Goal);
                growth = $"With {held - 2} left, its bonus falls back to +{100 * (held - 2)}% damage.";
            }
        }
        else if (item.Name == Boots)
        {
            lost = lost * toCome - model.Worth(model.Of("damage", -2 * full * 2 / held), Goal);
            growth = "The metres that these two copies have counted are lost.";
        }

        var after = With(held - 2);
        var next = results.Where(r => r.Tier == card.Tier + 1).ToList();
        // Below a weight of 1 the game first rolls whether the higher rarity comes at all.
        var chance = card.Tier >= TopRarity || next.Count == 0 ? 0 : next.Any(r => r.Weight >= 1) ? 1 : next.Average(r => r.Weight);
        var lower = results.Where(r => r.Tier <= card.Tier).GroupBy(r => r.Tier).MaxBy(t => t.Key)?.ToList() ?? [];
        double Average(List<MixResult> from) => from.Count == 0 ? 0 : from.Sum(r => r.Weight * Math.Max(BadResult, knowledge.Items.GetValueOrDefault(r.Name) is { } t ? WorthOfCopy(t, after, model) : 0.02 * r.Tier)) / from.Sum(r => r.Weight);
        var gained = chance * Average(next) + (1 - chance) * Average(lower);
        var cost = card.Price is > 0 and var price && run.Gold > 0 ? 0.03 * Math.Min(1, (double)price / run.Gold) : 0;

        var result = chance > 0 ? next : lower;
        if (chance < 1)
            reasons.Add(chance > 0 ? $"Only {chance * 100:0}% of the time it becomes {Article(card.Tier + 1)} item. Otherwise you get {Article(lower.FirstOrDefault()?.Tier ?? card.Tier)} one."
                : card.Tier >= TopRarity ? "There is no higher rarity, so you would trade two items for one." : $"No {Tiers.Items[card.Tier + 1]} item can drop for you now, so you would trade two items for one that isn't better.");
        reasons.Add($"{(lost < 0.005 ? "Two copies do nothing for your build yet" : $"Two copies are worth about {Percent(lost)} to your build")}, and {Article(result.FirstOrDefault()?.Tier ?? card.Tier)} item about {Percent(gained)} on average.");
        if (held > 2) reasons.Add($"You keep {held - 2} of {held}.");
        if (growth is not null) reasons.Add(growth);
        var missing = result.Where(r => knowledge.Items.GetValueOrDefault(r.Name) is { } t && ChosenParts().Any(t.SameSlotAs) && !after.Items.Any(i => i.Name == r.Name)).Select(r => r.Name).ToList();
        if (missing.Count > 0) reasons.Add($"{missing.Count} of the {result.Count} items that can come out {(missing.Count == 1 ? "is a part" : "are parts")} your build still misses: {Listed(missing.Take(3))}.");
        if (run.Items.Any(i => i.Name == Gluttony) && held == 2) reasons.Add("Gluttony counts different items, and that number stays the same if the result is new to you.");
        // An effect without a number is only ranked by rarity.
        var unsure = item.Stats.Count == 0 && item.Conditional.Count == 0 && item.Key != Gluttony && Growth.Of(item.Name, run, model, RunMinutes) is null || result.Count(r => knowledge.Items.GetValueOrDefault(r.Name) is not { } t || t.Stats.Count == 0 && t.Conditional.Count == 0) > result.Count / 2;
        return Pick(gained - lost - cost, unsure);
    }

    /// <summary>What one more copy adds to this run. Below zero for an item that harms the build.</summary>
    private double WorthOfCopy(Thing item, Snapshot run, DamageModel model)
    {
        var held = run.Items.Any(i => i.Name == item.Name);
        var pick = ScoreOfferedItem(new OfferedCard(item.Name, item.Description, item.Tier, CardKind.Item, new Dictionary<string, double>()), run, BuildOf(run), model);
        // -0.5 and less mark an item that does nothing.
        if (pick.Score <= -0.5) return 0;
        return pick.InBuild == BuildRole.Part && !held && pick.Score >= MissingPart ? pick.Score - MissingPart + PartByChance : pick.Score;
    }

    private static string NameOf(string stat) => stat switch { "maxhp" => "max HP", "regen" => "HP regen", "xp" => "XP gain", _ => Stats.ByKey[stat].Name.ToLowerInvariant() };
    private static string Percent(double worth) => $"{Math.Max(0, 100 * (Math.Exp(worth) - 1)):0}%";
    private static string Article(int tier) => $"{(Tiers.Items[tier][0] is 'U' or 'E' ? "an" : "a")} {Tiers.Items[tier]}";
    private static string Listed(IEnumerable<string> names) => names.ToList() is { Count: > 1 } l ? $"{string.Join(", ", l.SkipLast(1))} and {l[^1]}" : string.Concat(names);

    /// <summary>What the player can still spend at the phone booth, and what is made so far.</summary>
    internal sealed class Purse(Booth booth, int gold)
    {
        private readonly Dictionary<string, BoothItem> _items = booth.Items.ToDictionary(i => i.Id);
        public Dictionary<string, int> Owned { get; private init; } = booth.Items.ToDictionary(i => i.Id, i => i.Owned);
        public Dictionary<string, int> Resources { get; private init; } = new(booth.Resources);
        public int Gold { get; private set; } = gold;

        public Purse Copy() => new(booth, Gold) { Owned = new(Owned), Resources = new(Resources) };

        /// <summary>
        /// Makes an item with all its missing parts, like FORGE ALL in the game. What was spent may be more than there is, so
        /// <see cref="Short"/> says what is missing.
        /// </summary>
        /// <returns>The parts that were there already and are now used up.</returns>
        public List<BoothItem> Make(BoothItem item)
        {
            var used = new List<BoothItem>();
            foreach (var part in item.Parts.Select(p => _items.GetValueOrDefault(p)).OfType<BoothItem>())
            {
                if (Owned[part.Id] > 0) used.Add(part);
                else used.AddRange(Make(part));
                Owned[part.Id]--;
            }
            // Every copy that you own makes the next one 1.5 times as expensive, rounded up. Matches the prices of a live run.
            var times = Math.Pow(1.5, Owned[item.Id]);
            Gold -= (int)Math.Ceiling(item.Gold * times);
            foreach (var (resource, units) in item.Costs) Resources[resource] = Resources.GetValueOrDefault(resource) - (int)Math.Ceiling(units * times);
            Owned[item.Id]++;
            return used;
        }

        public bool Paid => Gold >= 0 && Resources.Values.All(r => r >= 0);
        public bool OnlyGoldShort => Gold < 0 && Resources.Values.All(r => r >= 0);
        public string Short => Listed([.. Resources.Where(r => r.Value < 0).Select(r => $"{-r.Value:N0} {r.Key}"), .. Gold < 0 ? [$"{-Gold:N0} gold"] : Array.Empty<string>()]);
    }

    private PickAdvice AdviseBooth(Offer offer, Snapshot run, DamageModel model)
    {
        var booth = offer.Booth!;
        var purse = new Purse(booth, run.Gold);
        // Before spending, what comes out has to be worth more than the parts that go in.
        (Purse After, RankedPick Pick, Snapshot Run) Try(Purse from, BoothItem item, Snapshot? with = null)
        {
            var start = with ?? run;
            var after = from.Copy();
            var used = after.Make(item);
            var price = from.Gold - after.Gold;
            return (after, ScoreCrafted(item, used, price, start, with is null ? model : new DamageModel(start)) with { TooExpensive = !after.Paid }, Holding(start, item, used));
        }

        var finals = booth.Items.Where(i => i.Rank == BoothItem.Completed && i.Owned == 0).Select(i => (Item: i, Try(purse, i).Pick)).OrderByDescending(f => f.Pick.Score).ToList();
        var wanted = finals.Where(f => f.Pick.Score > 0).ToList();
        var (now, left) = (new List<RankedPick>(), purse);
        var later = new List<(BoothItem Item, RankedPick Pick, Purse After)>();
        foreach (var (item, _) in wanted)
        {
            var (after, pick, _) = Try(left, item);
            if (after.Paid) { now.Add(pick with { Take = true }); left = after; }
            else later.Add((item, pick, after));
        }
        // What is left of a map that you have left can't grow, so only gold can still be found for an item there.
        var waits = later.Where(l => !booth.LeftBehind || l.After.OnlyGoldShort).ToList();
        List<RankedPick> All(IEnumerable<RankedPick> first) => first.Concat(later.Select(l => l.Pick)).Concat(finals.Select(f => f.Pick)).DistinctBy(p => p.Name).ToList();
        // Another world's items cost the same as these and are paid with this map's resources.
        int? second = null;
        if (booth.SecondWorld is { } gold)
        {
            BoothItem Fresh(BoothItem i) => i with { Owned = 0, Costs = i.Costs.Where(c => c.Key != i.BossDrop).ToDictionary() };
            var there = booth with { Items = booth.Items.Select(Fresh).ToList(), Resources = left.Resources };
            if (there.Items.Where(i => i.Rank == BoothItem.Completed).Any(i => { var p = new Purse(there, left.Gold - gold); p.Make(i); return p.Paid; })) second = gold;
        }
        const string IfBoss = ", if you have the boss drop for it";
        const string refund = "The game gives the resources back after the run, so using them costs you nothing later.";

        if (now.Count > 0)
        {
            var all = now.Count == finals.Count;
            var rest = waits.Count > 0 ? $"For {waits[0].Item.Name} you then still need {waits[0].After.Short}." : refund;
            var skipped = finals.Where(f => f.Pick.Score <= 0).Select(f => f.Pick.Name).ToList();
            if (skipped.Count > 0) rest = $"Leave {Listed(skipped)}: it costs your build more than it gives.";
            if (second is { } price && waits.Count == 0) rest = $"{(skipped.Count > 0 ? rest + " " : "")}Then unlock a second world for {price:N0} gold: you can still pay for a completed item from there{IfBoss}.";
            return new(all && now.Count > 1 ? $"Forge {(now.Count == 2 ? "both" : $"all {now.Count}")} completed items, {now[0].Name} first" : $"Forge {string.Join(", then ", now.Select(p => p.Name))}", All(now), false)
            {
                TakeAll = all && now.Count > 1, IsGuess = now[0].Guess || now[0].Score < Close, Confidence = $"Your gold and resources are enough, also for the missing parts. {rest}",
            };
        }
        if (waits.Count > 0)
        {
            var (goal, _, after) = waits[0];
            // A part made now works until the completed item uses it up, and it has to be made anyway.
            if (NextPart(goal, booth, purse) is { } part)
            {
                var pick = Try(purse, part).Pick with { Take = true };
                return new($"Forge {part.Name}, a part of {goal.Name}", All([pick with { Reasons = [$"You need it for {goal.Name}, the best completed item here for your build.", .. pick.Reasons.Take(2)] }]), false)
                    { Confidence = $"It already helps until then. For all of {goal.Name} you are short of {after.Short}." };
            }
            return new($"Save up for {goal.Name}", All([]), false) { TakeOne = false, Confidence = $"It is the best one here for your build. You still need {after.Short}." };
        }

        if (second is { } unlock && finals.All(f => f.Pick.Score <= 0))
            return new($"Unlock a second world for {unlock:N0} gold", All([]), false) { TakeOne = false, IsGuess = true, Confidence = $"There is no completed item left to make here, and you can still pay for one from there{IfBoss}. What its items give stays hidden until you pay." };

        // Nothing big is left to make, so what the resources still buy is a gain.
        var copies = new Dictionary<string, (RankedPick Pick, int Count)>();
        // Each copy counts on top of the ones before it, so the second of the same is worth a little less.
        var then = run;
        for (var n = 0; n < CopiesAtOnce; n++)
        {
            var best = booth.Items.Where(i => i.Rank < BoothItem.Completed).Select(i => Try(left, i, then)).Where(t => t.After.Paid && t.Pick.Score > 0).OrderByDescending(t => t.Pick.Score).FirstOrDefault();
            if (best.Pick is null) break;
            (left, then) = (best.After, best.Run);
            copies[best.Pick.Name] = copies.TryGetValue(best.Pick.Name, out var c) ? (c.Pick, c.Count + 1) : (best.Pick with { Take = true }, 1);
        }
        if (copies.Count == 0) return new("Forge nothing here now", All([]), false) { TakeOne = false, Confidence = finals.Count == 0 ? "You have every completed item, and more copies cost more than they give." : "Nothing that you can pay for helps your build." };
        var list = copies.Values.OrderByDescending(c => c.Pick.Score).ToList();
        return new($"Forge {string.Join(", ", list.Select(c => c.Count > 1 ? $"{c.Count} × {c.Pick.Name}" : c.Pick.Name))}", All(list.Select(c => c.Pick)), false)
            { IsGuess = list[0].Pick.Guess, Confidence = $"{(finals.Count == 0 ? "You have every completed item." : "The completed items here are out of reach.")} Copies add up. {refund}" };
    }

    /// <summary>The biggest missing part of an item that can be paid for now.</summary>
    private static BoothItem? NextPart(BoothItem goal, Booth booth, Purse purse)
    {
        var parts = goal.Parts.Select(p => booth.Items.FirstOrDefault(i => i.Id == p)).OfType<BoothItem>().ToList();
        var missing = parts.Where(p => p.Owned == 0).ToList();
        foreach (var part in missing)
        {
            var after = purse.Copy();
            after.Make(part);
            if (after.Paid) return part;
        }
        return missing.Select(p => NextPart(p, booth, purse)).FirstOrDefault(p => p is not null);
    }

    /// <summary>The run with this item made and its parts used up.</summary>
    private static Snapshot Holding(Snapshot run, BoothItem item, IEnumerable<BoothItem> used)
    {
        var (stats, health) = (new Dictionary<string, double>(run.Stats), (double)run.MaxHealth);
        foreach (var (made, sign) in used.Select(u => (u, -1)).Prepend((item, 1)))
            foreach (var (name, amount) in made.Stats)
                if (name == GameReader.MaxHealthShare) health += sign * amount * run.MaxHealth;
                else
                {
                    if (name == "maxhp") health += sign * amount;
                    stats[name] = stats.GetValueOrDefault(name) + sign * amount;
                }
        return run with { Stats = stats, MaxHealth = (int)health };
    }

    private RankedPick ScoreCrafted(BoothItem item, IReadOnlyList<BoothItem> used, int price, Snapshot run, DamageModel model)
    {
        (Gain Gain, Gain ForBuild, double Harder) Sum(IEnumerable<KeyValuePair<string, double>> stats)
        {
            var (gain, forBuild, harder) = (new Gain(), new Gain(), 0.0);
            foreach (var (name, amount) in stats)
            {
                if (name == Difficulty) { harder += amount; continue; }
                var (stat, real) = name == GameReader.MaxHealthShare ? ("maxhp", amount * model.MaxHealth) : (name, amount);
                var g = model.Of(stat, Counting(stat, real, model));
                (gain, forBuild) = (gain + g, forBuild + ForBuild(stat, g, model));
            }
            return (gain, forBuild, harder);
        }
        var gets = Sum(item.Stats);
        var gives = Sum(used.SelectMany(u => u.Stats));
        double Worth((Gain Gain, Gain ForBuild, double Harder) s) => model.Worth(s.ForBuild + model.Harder(s.Harder), Goal);
        var cost = price > 0 && run.Gold > 0 ? 0.03 * Math.Min(1, (double)price / run.Gold) : 0;
        var known = item.Passive is null ? null : Passives.Of(item.Passive, model);
        var passiveWorth = item.Passive is null ? 0 : known is null ? UnknownPassive : model.Worth(ForBuild(known.Stat, known.Gain, model), Goal);
        var score = Worth(gets) - Worth(gives) - cost + passiveWorth + 0.005 * item.Extras.Count;

        string One(string stat, double amount) => stat switch
        {
            Difficulty => $"+{amount * 100:0.#}% difficulty",
            GameReader.MaxHealthShare => $"+{amount * 100:0.#}% max HP",
            "projectiles" when amount == 1 => "+1 projectile",
            _ => $"+{Stats.ByKey[stat].Format(amount)} {NameOf(stat)}",
        };
        var reasons = new List<string> { $"{string.Join(", ", item.Stats.Select(s => One(s.Key, s.Value)).Concat(item.Extras))}: {EffectOf(gets.Gain)}." };
        var wanted = item.Stats.Keys.Select(s => s == GameReader.MaxHealthShare ? "maxhp" : s).Where(Wanted).Select(NameOf).ToList();
        if (Target is { } build && wanted.Count > 0) reasons.Insert(0, $"{build.Name}, the build you chose, wants {Listed(wanted)}.");
        if (gets.Harder > 0) reasons.Add(HarderNote(gets.Harder, model));
        if (item.Passive is { } passive) reasons.Add(known is null ? $"It carries the passive {passive} in this run." : $"Its passive {passive}: {known.Text}.");
        if (used.Count > 0) reasons.Add($"It uses up {Listed(used.Select(u => u.Name).Distinct())}, and what {(used.Count == 1 ? "it gives" : "they give")} goes with that.");
        return new(item.Name, item.Rank switch { BoothItem.Completed => "Completed item", 1 => "Intermediate item", _ => "Base item" }, item.Rank, score, reasons.Take(3).ToList(), "The game's own numbers, their worth is our estimate")
        {
            Kind = CardKind.Crafted, Price = price, Guess = item.Stats.Count == 0, InBuild = Target is null ? BuildRole.None : wanted.Count > 0 ? BuildRole.Feeds : BuildRole.Outside,
        };
    }
}
