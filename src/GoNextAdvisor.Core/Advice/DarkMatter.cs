using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>One purchase with dark matter, together with all that has to be bought before it.</summary>
/// <param name="Name">What to buy in the end.</param>
/// <param name="Effect">What it does in the game.</param>
/// <param name="Where">Where to click.</param>
/// <param name="Cost">All of it, in dark matter.</param>
/// <param name="Strength">How much stronger a run gets, as a share. Our estimate.</param>
/// <param name="Steps">What to buy in order, with prices. The last one is the purchase itself.</param>
public sealed record DarkBuy(string Name, string Effect, string Where, int Cost, double Strength, string Why, IReadOnlyList<(string Name, int Cost)> Steps)
{
    /// <summary>The measure that everything is compared by: percent of strength for 1,000 dark matter.</summary>
    public double PerThousand => Cost == 0 ? double.PositiveInfinity : 100 * Strength / Cost * 1000;
    public Thing? Thing { get; init; }
    public string PercentText => Strength >= 0.01 ? $"+{100 * Strength:0}%" : $"+{100 * Strength:0.0#}%";
    /// <summary>How many times the plan buys it. Cost and strength are for all of them together.</summary>
    public int Times { get; init; } = 1;
}

/// <param name="Next">The best purchase for its price, or null if nothing is left that helps.</param>
/// <param name="Later">What comes after it, best first, once it is bought. Steps of the same thing are together.</param>
/// <param name="Free">Parts whose materials are already in the bank, so they cost no dark matter.</param>
/// <param name="FreeChange">An item that gets a boost in the Singularity and can be changed for a better one at no cost, or null.</param>
public sealed record DarkAdvice(int Balance, DarkBuy? Next, IReadOnlyList<DarkBuy> Later, IReadOnlyList<string> Free, string? FreeChange)
{
    /// <summary>The first step can be paid, so there is something to click now.</summary>
    public bool BuyNow => Next is not null && Balance >= FirstStep.Cost;

    // A step that materials pay for comes first in the text as well, so it is never the one to save for.
    private (string Name, int Cost) FirstStep => Next!.Steps.FirstOrDefault(s => s.Cost > 0);

    /// <summary>What to do, in one sentence.</summary>
    public string Headline => Next is not { } next ? "Nothing left to buy with dark matter makes your runs stronger."
        : Balance >= next.Cost ? $"Buy now: {next.Name} for {next.Cost:N0} dark matter"
        : BuyNow ? $"Buy {FirstStep.Name} now for {FirstStep.Cost:N0}, on the way to {next.Name}"
        : $"Save up for {(next.Steps.Count > 1 ? $"{FirstStep.Name}, on the way to {next.Name}" : next.Name)}: you have {Balance:N0} of {FirstStep.Cost:N0} dark matter";

    /// <summary>The numbers behind the pick.</summary>
    public string Numbers => Next is not { } next ? "" : $"About {next.PercentText} strength for {next.Cost:N0} dark matter, which is {next.PerThousand:0.0}% for each 1,000."
        + (Later.FirstOrDefault(l => l.Name != next.Name) is { } second ? $" After it comes {second.Name}, with {(Rival?.Name == second.Name ? Rival : second).PerThousand:0.0}%{(second.Times > 1 && Rival?.Name == second.Name ? " for its first step" : "")}." : "");

    /// <summary>The best purchase of another kind, before anything is bought.</summary>
    public DarkBuy? Rival { get; init; }

    /// <summary>How far the estimates can be off before another purchase should come first.</summary>
    public string Sureness => Next is not { } next || Rival is not { Strength: > 0 } rival ? "" : next.PerThousand / rival.PerThousand is var lead && lead >= 2
        ? "This is a clear pick: it stays first even if its strength is only half of our estimate."
        : lead >= 1.25 ? $"This is a fairly safe pick: {rival.Name} would come first only if our estimate is more than {100 * (1 - 1 / lead):0}% too high."
        : $"This is a close call, because the strengths are estimates: {rival.Name} is nearly as good. If the pick is wrong, you lose little.";

    /// <summary>The order on the way, if something else has to be bought first.</summary>
    public string Order => Next is { Steps.Count: > 1 } next ? $"In this order: {string.Join(", ", next.Steps.Select(s => s.Cost == 0 ? $"{s.Name} (with materials you have)" : $"{s.Name} ({s.Cost:N0})"))}." : "";
}

/// <summary>
/// Says what to buy next with dark matter. All prices, effects and the order in the tree are from the game's code, build
/// 27672196. The price formulas of the Singularity add up exactly to what a real player had spent. What each effect is
/// worth is our estimate, on one measure: how much stronger it makes an ordinary run of 30 minutes.
/// The best ratio always comes first, even if it takes saving up: with a steady income, that order gives the most over time.
/// </summary>
public sealed class DarkMatterAdvisor(Knowledge knowledge, UnlockAdvisor unlocks)
{
    internal const int DarkMatter = 90;
    private const int LaterTips = 4;
    private const int AstronomyPrice = 1500, MaxStars = 20, MaxSteps = 20, MaxArms = 7000;

    // Our estimates, each for a whole run. "Measured" means on the public leaderboard: 1,846 solo runs, of which 506 lasted 25 to 35 minutes.
    // Those are better players than most, and they only tell how much is used, never what to pick. A run has 1.8 maps.
    // An item or a card works from the moment it comes, so on average for half of the run. A Common item or stat card is worth about 5% by our damage model.
    // 38 copies of 21 different items. A player who switches items off for the build has about 52 left, so one of them turns up in 4 of 10 runs, 1.8 times.
    private const double Maps = 1.8, ItemCopy = 0.03, Card = 0.02;
    private const double ItemPart = 0.4 * 1.8 * ItemCopy;
    // A weapon is one of 4, comes up in most runs, and takes the place of one that fits less.
    private const double WeaponPart = 0.07;
    // Only Planetary Alignment has a score there. It gives 2 more cards every 5 levels, and a run has about 70 levels, but the other levels offer less choice.
    private const double AstronomyPart = 0.5;

    private const string Tree = "UPGRADE TREE", Hole = "UPGRADE TREE > black hole in the middle";
    private static readonly string[] MapNames = ["Medieval Fortress", "Pyramid Necropolis", "Coliseum Ruins", "Pirate Archipelago", "Mystic Hollow", "Nuclear Test Site", "Synthcity", "Hanging Gardens", "Extraterrestrial Base", "Tesseract"];
    // Astronomy opens with the last map of the first chapter. By the route: fortress, coliseum, pyramid.
    private const string OpensAstronomy = "Pyramid Necropolis";

    private static readonly (string Name, string Stat)[] Stars =
        [("Damage", "damage"), ("Max HP", "maxhp"), ("Attack speed", "attackspeed"), ("XP gain", "xp"), ("Luck", "luck"), ("Gold gain", "gold"), ("Damage vs elites", "elitedamage"), ("Chest drop", "chestdrop")];
    private static readonly (string Name, string Stat)[] Arms = [("Damage", "damage"), ("Max HP", "maxhp"), ("Pickup range", "pickup")];
    private static readonly string[] Tiers = ["Common", "Uncommon", "Rare", "Legendary", "Cosmic", "Extreme"];
    private static readonly int[] ItemBase = [40, 60, 90, 140, 220, 340, 520, 800, 1200, 1800];
    private static readonly int[] BuildingBase = [52, 52, 78, 122, 70, 70, 70, 70];

    // Most minus fewest on a map, how much of one more a player makes use of, and what one is worth. The ranges are from the game's code and guide.
    // Used, measured: runs whose map had one more totem used 0.25 more, and one more chest led to 0.14 more opened. Of the others it is about half
    // of the share that players use: 0.6 of the pods and shops, 0.7 of the anvils.
    // Worth: a totem gives the best of 3 blessings with 2 stats each, a pod an item of up to Legendary (now and then a special pod gives a rarer one, after 2 to 10 minutes), and an anvil 3 or 4 weapon levels.
    // An item from a shop costs gold that would have opened chests, and a second shrine asks for health or gold.
    // Kill altars are worth nothing extra: the game takes them off the number of totems, and both give the same blessing.
    // Boss skulls make a run harder, so more of them are no gain in themselves.
    private static readonly (string Name, double Range, double Used, double Worth)[] Buildings =
        [("Totems", 3, 0.25, 0.05), ("Chests", 10, 0.14, ItemCopy), ("Shops", 6, 0.3, ItemCopy / 2), ("Boss skulls", 4, 0, 0), ("Anvils", 2, 0.4, 3.5 * Card / 2), ("Kill altars", 0, 0, 0), ("Shrines", 2, 0.3, ItemCopy / 2), ("Treasure pods", 2, 0.3, 2 * ItemCopy)];

    // The middle of an ordinary run, because a bonus is worth less next to what a run adds later.
    // Measured: halfway between the middle run of 12 to 19 minutes and the middle run of 25 to 35 minutes.
    private static readonly DamageModel Ordinary = new(BuildReviewer.AsRun([]) with
    {
        Level = 53, Health = 200, MaxHealth = 200,
        Stats = new Dictionary<string, double>(BuildReviewer.AsRun([]).Stats)
        {
            ["damage"] = 2.4, ["attackspeed"] = 1.4, ["critchance"] = 0.7, ["critdamage"] = 2, ["xp"] = 1.65, ["luck"] = 1.8, ["gold"] = 1.6, ["elitedamage"] = 1.4, ["chestdrop"] = 0.24, ["pickup"] = 1.3,
            ["regen"] = 3.3, ["lifesteal"] = 0.35, ["armor"] = 0.28, ["evasion"] = 0.3, ["projectiles"] = 1.9, ["movespeed"] = 1.25,
        },
    });

    /// <summary>What the plan has bought so far. It starts with what the player has.</summary>
    private sealed record State(IReadOnlySet<string> Owned, SingularityLevels? Hole, int Astronomy, IReadOnlyList<int> Bank);
    private sealed record Option(DarkBuy Buy, State After);

    public DarkAdvice Advise(Collection mine, IReadOnlyDictionary<string, WrittenBuild>? chosen, Goal goal)
    {
        var save = mine.Save;
        var scores = unlocks.Rank(mine, chosen).ToDictionary(t => (t.Kind, t.Name));
        var state = new State(save.Branches.SelectMany(b => b.Entries).Where(e => Owns(mine, e)).ToHashSet(StringComparer.OrdinalIgnoreCase), save.Singularity, save.Astronomy, save.Bank);
        var slots = ItemSlots(mine, chosen);
        var plan = new List<DarkBuy>();
        var free = new List<string>();
        DarkBuy? next = null, rival = null;
        // The plan ends with the first purchase that has no place on the list any more.
        while (OptionsOf(state, mine, chosen, scores, slots, goal).Where(o => o.Buy.Strength > 0).ToList() is var options && options.MaxBy(o => o.Buy.PerThousand) is { } best)
        {
            state = best.After;
            var same = plan.FindIndex(b => b.Name == best.Buy.Name);
            if (best.Buy.Cost == 0) free.Add(best.Buy.Name);
            else if (next is null) (next, rival) = (best.Buy, options.Where(o => o.Buy.Name != best.Buy.Name && o.Buy.Cost > 0).MaxBy(o => o.Buy.PerThousand)?.Buy);
            else if (same >= 0) plan[same] = plan[same] with { Times = plan[same].Times + 1, Cost = plan[same].Cost + best.Buy.Cost, Strength = plan[same].Strength + best.Buy.Strength };
            else if (plan.Count == LaterTips) break;
            else plan.Add(best.Buy);
        }
        return new DarkAdvice(save.Bank.ElementAtOrDefault(DarkMatter), next, plan, free, Change(save.Singularity, slots, mine, chosen)) { Rival = rival };
    }

    private IEnumerable<Option> OptionsOf(State state, Collection mine, IReadOnlyDictionary<string, WrittenBuild>? chosen, Dictionary<(UnlockKind, string), UnlockTip> scores, IReadOnlyList<Slot> slots, Goal goal)
    {
        foreach (var option in TreeOptions(state, mine, scores)) yield return option;
        if (state.Hole is { } hole)
            foreach (var (name, effect, cost, strength, why, after, thing) in HoleOptions(hole, slots, goal))
                yield return new Option(new DarkBuy(name, effect, $"{Hole} > {PartOf(hole, after)}", cost, strength, why, [(name, cost)]) { Thing = thing }, state with { Hole = after });
        if (mine.Save.Astronomy == 0 && !mine.Save.Superbosses.Contains(OpensAstronomy)) yield break;
        for (var bit = 0; bit < knowledge.Unlocks.Astronomy.Count; bit++)
        {
            if ((state.Astronomy >> bit & 1) == 1 || !scores.TryGetValue((UnlockKind.Astronomy, knowledge.Unlocks.Astronomy[bit].Name), out var tip)) continue;
            var (strength, why) = tip.Name == "Planetary Alignment" ? (tip.Score * AstronomyPart, tip.Why.FirstOrDefault() ?? "") : ModifierFor(bit, mine, chosen, goal);
            yield return new Option(new DarkBuy(tip.Name, tip.Text, tip.Where, AstronomyPrice, strength, why, [(tip.Name, AstronomyPrice)]), state with { Astronomy = state.Astronomy | 1 << bit });
        }
    }

    /// <summary>
    /// What a modifier with a price of its own is worth to the builds the player chose, by the same judgment as the setup before a run.
    /// Left out, because their price can't be put in numbers: Hubble Expansion (Difficulty ×1.5), Lagrange Point (standing still) and Solar Gravity (no dash).
    /// </summary>
    private (double Strength, string Why) ModifierFor(int bit, Collection mine, IReadOnlyDictionary<string, WrittenBuild>? chosen, Goal goal)
    {
        var (share, why) = unlocks.Suits(bit, mine, chosen);
        if (share == 0) return (0, "");
        var strength = knowledge.Unlocks.Astronomy[bit].Name switch
        {
            // ×1.4 attacks by day against ×1.4 monster health by night, if both last as long.
            "Equinox" => Ordinary.Worth(new Gain((1.4 + 1 / 1.4) / 2 - 1, 0, 0), goal),
            // Measured: 5% of all damage in the middle one of 79 runs with it.
            "Supernova" => Ordinary.Worth(new Gain(0.05, 0, 0), goal),
            // Twice the attacks for 4 of 6 seconds is a third more. Half of it is taken off for the 2 seconds without any.
            "Pulsar" => Ordinary.Worth(new Gain(1.0 / 6, 0, 0), goal),
            // Half of the hits land that close, and so do half of the hits taken.
            "Spaghettification" => Ordinary.Worth(new Gain(0.5, -0.5, 0), goal),
            // A free level every 90 seconds, for 30 minutes. They come over time.
            "Cosmic Rays" => 20 * Card / 2,
            _ => 0,
        };
        return (Math.Max(0, strength) * share, why);
    }

    // ---- Upgrade tree

    // The entry that must be bought first, for the first 22 of a branch. After those it is always the one before.
    private static readonly int[] Before = [-1, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 6, 7, 7, 8, 9, 10, 11, 12, 13, 15, 16];

    internal static int ParentOf(int index) => index < Before.Length ? Before[index] : index - 1;

    /// <summary>The last entry of a branch costs 11,000, the first a twelfth of it, and the price grows evenly in between.</summary>
    internal static int TreePrice(int index, int count) => 100 * Math.Max(1, (int)Math.Round(Math.Pow(Growth(count), index - count + 1) * 110));

    private static double Growth(int count) => count > 1 ? Math.Pow(12, 1.0 / (count - 1)) : 1;

    /// <summary>The materials that pay for an entry instead of dark matter: resource by amount.</summary>
    internal static IReadOnlyList<(int Resource, int Amount)> Materials(TreeBranch branch, int index)
    {
        var map = Array.IndexOf(MapNames, branch.Map);
        if (map < 0) return [];
        // What one tree or ore vein and one special find give on average, by the game's table.
        const double common = 6.92933, special = 2.43478;
        var count = branch.Entries.Count;
        var growth = Growth(count);
        var share = 260 * Math.Pow(growth, index) / Enumerable.Range(0, count).Sum(i => Math.Pow(growth, i));
        var (tree, ore, rare) = map switch { 0 => (3, 4, 21), 9 => (81, 82, 83), _ => (4 + map, 12 + map, 21 + map) };
        List<(int, int)> cost = [(tree, Rounded(share * common)), (ore, Rounded(share * common)), (rare, Rounded(share * special))];
        // The end of a path also takes something from the map's boss. Which of the two hangs on the name.
        if (map < 9 && !Enumerable.Range(0, count).Any(i => ParentOf(i) == index))
        {
            var hash = branch.Entries[index][2..].Aggregate(0x811c9dc5u, (h, c) => unchecked((h ^ c) * 0x1000193u));
            cost.Add((30 + 3 * map + (int)(hash % 2), 6));
        }
        return cost;
        static int Rounded(double amount) => Math.Max(1, (int)Math.Round(amount));
    }

    internal static bool Owns(Collection mine, string entry) => entry[2..] is var name && entry[0] switch
    {
        'i' => mine.Save.Items.Contains(name), 'w' => mine.Save.Weapons.Contains(name), _ => mine.Save.Passives.Contains(name),
    };

    /// <summary>The places on the branch that must be bought to get this one, which comes last.</summary>
    internal static List<int> PathTo(TreeBranch branch, int index, Func<string, bool> owned)
    {
        var path = new List<int>();
        for (var at = index; at >= 0 && !owned(branch.Entries[at]); at = ParentOf(at)) path.Insert(0, at);
        return path;
    }

    private IEnumerable<Option> TreeOptions(State state, Collection mine, Dictionary<(UnlockKind, string), UnlockTip> scores)
    {
        foreach (var branch in mine.Save.Branches.Where(b => mine.Save.Maps.Contains(b.Map)))
            for (var i = 0; i < branch.Entries.Count; i++)
            {
                if (state.Owned.Contains(branch.Entries[i]) || TipOf(branch.Entries[i]) is not { Score: > 0 } goal) continue;
                var path = PathTo(branch, i, state.Owned.Contains);
                var bank = state.Bank.ToList();
                var steps = path.Select(at => (branch.Entries[at][2..], Pay(bank, Materials(branch, at)) ? 0 : TreePrice(at, branch.Entries.Count))).ToList();
                // What lies on the way helps as well.
                var strength = path.Sum(at => TipOf(branch.Entries[at]) is { } tip ? Strength(tip) : 0);
                yield return new Option(new DarkBuy(goal.Name, goal.Text, $"{Tree} > {branch.Map} branch", steps.Sum(s => s.Item2), strength, goal.Why.FirstOrDefault() ?? "", steps) { Thing = goal.Thing },
                    state with { Owned = state.Owned.Concat(path.Select(at => branch.Entries[at])).ToHashSet(StringComparer.OrdinalIgnoreCase), Bank = bank });
            }

        UnlockTip? TipOf(string entry) => entry[0] == 'p' ? null : scores.GetValueOrDefault((entry[0] == 'w' ? UnlockKind.Weapon : UnlockKind.Item, entry[2..]));
        static double Strength(UnlockTip tip) => tip.Score * (tip.Kind == UnlockKind.Weapon ? WeaponPart : ItemPart);
    }

    private static bool Pay(List<int> bank, IReadOnlyList<(int Resource, int Amount)> cost)
    {
        if (cost.Count == 0 || cost.Any(c => bank.ElementAtOrDefault(c.Resource) < c.Amount)) return false;
        foreach (var (resource, amount) in cost) bank[resource] -= amount;
        return true;
    }

    // ---- Singularity

    /// <summary>The part of the Singularity where a purchase is made, by the names in the game's wiki.</summary>
    private static string PartOf(SingularityLevels before, SingularityLevels after) =>
        !ReferenceEquals(before.Modules, after.Modules) ? "General" : !ReferenceEquals(before.Stars, after.Stars) || !ReferenceEquals(before.Arms, after.Arms) ? "Stats"
        : !ReferenceEquals(before.Buildings, after.Buildings) ? "The Comet > MAP BUILDINGS" : "The Comet";

    private static int Round(double price) => (int)Math.Floor(price + 0.5);
    internal static int StarPrice(int level) => Round(104 * Math.Pow(1.12, level - 1));
    internal static int ArmPrice(int level) => 40 * level * level;
    internal static int StepPrice(int first, int level) => Round(first * Math.Pow(1.25, level - 1));
    internal static int GoldPrice(int level) => Round(120 * Math.Pow(1.3, level - 1));
    internal static int ItemPrice(int tier, int level) => StepPrice(ItemBase[tier], level);
    internal static int BuildingPrice(int kind, int level) => StepPrice(BuildingBase[kind], level);
    internal static int ChestPrice(int level) => StepPrice(80, level);

    private sealed record Slot(Thing? Best, double Score);

    /// <summary>For each rarity, the item that the player has and that the builds want most.</summary>
    private List<Slot> ItemSlots(Collection mine, IReadOnlyDictionary<string, WrittenBuild>? chosen) => Enumerable.Range(0, ItemBase.Length).Select(tier =>
        knowledge.Items.Values.Where(i => i.Tier == tier && mine.Has(i) && !mine.IsOff(i)).Select(i => new Slot(i, unlocks.Worth(i, mine, chosen).Score)).Where(s => s.Score > 0)
            .OrderByDescending(s => s.Score).ThenBy(s => s.Best!.Name, StringComparer.Ordinal).FirstOrDefault() ?? new Slot(null, 0)).ToList();

    /// <summary>The steps stay when the item is changed, so a better item is free. Names the one with the most steps.</summary>
    private string? Change(SingularityLevels? hole, IReadOnlyList<Slot> slots, Collection mine, IReadOnlyDictionary<string, WrittenBuild>? chosen)
    {
        if (hole is null) return null;
        for (var place = 0; place < slots.Count; place++)
        {
            var tier = Enumerable.Range(0, slots.Count).OrderByDescending(t => hole.Items[t]).ElementAt(place);
            if (hole.Items[tier] == 0) return null;
            if (slots[tier].Best is not { } best || knowledge.Items.GetValueOrDefault(hole.ItemNames[tier]) is not { } now) continue;
            if (slots[tier].Score > 1.2 * unlocks.Worth(now, mine, chosen).Score) return $"Free: in the Singularity, under The Comet, change the boosted {TierName(tier)} item from {now.Name} to {best.Name}. Your builds need it more, and the steps you paid for stay.";
        }
        return null;
    }

    private static string TierName(int tier) => tier < Tiers.Length ? Tiers[tier] : "top rarity";

    private static IEnumerable<(string Name, string Effect, int Cost, double Strength, string Why, SingularityLevels After, Thing? Thing)> HoleOptions(SingularityLevels hole, IReadOnlyList<Slot> slots, Goal goal)
    {
        double Of(string stat, double amount) => Ordinary.Worth(Ordinary.Of(stat, stat == "maxhp" ? amount * Ordinary.MaxHealth : amount), goal);
        static IReadOnlyList<int> Up(IReadOnlyList<int> levels, int at) => [.. levels.Select((l, i) => i == at ? l + 1 : l)];

        for (var i = 0; i < Stars.Length; i++)
            if (hole.Stars[i] is var have and < MaxStars)
                yield return ($"{Stars[i].Name} star", $"+0.25% {Lower(Stars[i].Name)} in every run, star {have + 1} of {MaxStars}.", StarPrice(have + 1), Of(Stars[i].Stat, 0.0025), "It helps every build, and works from the first second.", hole with { Stars = Up(hole.Stars, i) }, null);
        for (var i = 0; i < Arms.Length; i++)
            if (hole.Arms[i] is var have and < MaxArms)
                yield return ($"{Arms[i].Name} arm", $"+0.1% {Lower(Arms[i].Name)} in every run, step {have + 1} of an endless arm.", ArmPrice(have + 1), Of(Arms[i].Stat, 0.001), "The first steps are cheap, and the price rises fast.", hole with { Arms = Up(hole.Arms, i) }, null);
        for (var i = 0; i < Buildings.Length; i++)
            if (hole.Buildings[i] is var have and < MaxSteps)
            {
                var (name, range, used, worth) = Buildings[i];
                // A step lifts the fewest by a twentieth of the range. The number in between is random, so the average rises by half of that.
                yield return ($"{name} on each map", $"Moves the lowest number of {Lower(name)} on a map 5% closer to the highest, step {have + 1} of {MaxSteps}.", BuildingPrice(i, have + 1), Maps * range / 20 / 2 * used * worth,
                    "It works on every map of every run, and the first steps are cheap.", hole with { Buildings = Up(hole.Buildings, i) }, null);
            }
        for (var tier = 0; tier < slots.Count; tier++)
            if (slots[tier] is { Best: { } item } && hole.Items[tier] is var have and < MaxSteps)
                yield return ($"{TierName(tier)} item boost", $"{item.Name} turns up 1% more often than other {TierName(tier)} items, step {have + 1} of {MaxSteps}. Set it to {item.Name}.", ItemPrice(tier, have + 1), slots[tier].Score * ItemPart * 0.01,
                    $"{item.Name} is the {TierName(tier)} item your builds need most.", hole with { Items = Up(hole.Items, tier) }, item);
        // Measured: 1 of 20 items from chests in a run, and luck does more than chests.
        if (hole.Chest < MaxSteps)
            yield return ("First chest luck", $"+25% luck for the first chest of a run, step {hole.Chest + 1} of {MaxSteps}.", ChestPrice(hole.Chest + 1),
                (Of("luck", 0.25 * (hole.Chest + 1)) - Of("luck", 0.25 * hole.Chest)) / 20, "An early item helps for the whole run.", hole with { Chest = hole.Chest + 1 }, null);
        // A run spends about 4,000 gold, so 10 are 0.25% more. They count double, because the first chest costs only 30.
        if (hole.Gold < MaxSteps)
            yield return ("Start gold", $"Start each run with 10 more gold, step {hole.Gold + 1} of {MaxSteps}.", GoldPrice(hole.Gold + 1), Of("gold", 2 * 1.6 * 0.0025), "It opens your first chest a little sooner.", hole with { Gold = hole.Gold + 1 }, null);

        // Left out, because they make no run stronger in a way we can count: Portal Sweep (materials) and Wide Eyes (fog).
        (int Bit, string Name, string Effect, int Cost, double Strength, string Why)[] modules =
        [
            (0, "Anvil Tune", "Anvils upgrade a parked weapon 10% faster.", 5000, 0.005, "You wait less at each anvil."),
            (1, "Keen Eye", "+4% crit chance.", 5000, Of("critchance", 0.04), "Crits do at least double damage."),
            // Measured: 387 elites in half an hour, so 13 a minute.
            (2, "Field Medic", "Killing an elite heals 2% of your max HP.", 7500, Of("regen", 13 * 0.02 * Ordinary.MaxHealth / 60), "Healing you don't have to look for."),
            // A quarter of the gold goes to merchants, and the rest to chests.
            (3, "Bulk Deal", "Merchants are 10% cheaper.", 7500, Of("gold", 1.6 * 0.25 * (1 / 0.9 - 1)), "Cheaper items at every merchant."),
            (4, "Vital Hum", "Heals 0.3% of your max HP every second.", 10000, Of("regen", 0.003 * Ordinary.MaxHealth), "It never stops healing."),
            (6, "Savings", "Chests are 2% cheaper.", 12500, Of("gold", 1.6 * 0.75 * (1 / 0.98 - 1)), "Cheaper chests."),
            (8, "Second Wind", "One more second of safety after a revive.", 15000, 0.002, "It can save a revive."),
            // The first chest is a cheap one.
            (9, "Void Key", "The first chest on each map is free.", 15000, Maps * 0.3 * ItemCopy, "A free item on each map."),
        ];
        foreach (var (bit, name, effect, cost, strength, why) in modules)
            if (hole.Modules[bit] == 0) yield return (name, effect, cost, strength, why, hole with { Modules = Up(hole.Modules, bit) }, null);

        (string Name, string Effect, int Cost, double Strength, string Why)[] once =
        [
            // It turns one poor choice of cards into an ordinary one.
            ("Spare Reroll", "One more level-up reroll in every run.", 1500, 0.5 * Card, "It turns one bad level-up into a good one."),
            ("Spare Banish", "One more banish in every run.", 2000, 0.5 * Card, "A card you never want stays away for the rest of the run."),
            ("Spare Skip", "One more skip in every run.", 1200, 0.1 * Card, "It rarely matters, because most cards help a little."),
            ("Warm-Up", "+10% speed for the first 60 seconds.", 1000, Of("movespeed", 0.1) / 30, "One minute of a long run."),
            ("Wide Reach", "+25% pickup range on the first map.", 1800, Of("pickup", 0.25 * 1.3) / Maps, "You lose less XP on the first map."),
            ("Good Start", "The first chest of a run is never Common.", 2500, 0.5 * ItemCopy, "A better first item, in every run."),
            ("Fourth Card", "The first level-up of a run shows 4 cards.", 4000, 0.25 * Card, "One better choice in each run."),
        ];
        for (var i = 0; i < once.Length; i++)
            if (hole.Once[i] == 0) yield return (once[i].Name, once[i].Effect, once[i].Cost, once[i].Strength, once[i].Why, hole with { Once = Up(hole.Once, i) }, null);
    }

    private static string Lower(string name) => name == "XP gain" ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
