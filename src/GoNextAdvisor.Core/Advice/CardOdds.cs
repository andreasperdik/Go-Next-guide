using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>
/// The level-up deal as the game's code makes it (build 27707576): what gets drawn, how rare it is and how large its
/// numbers are. Only what a card is worth to the build is our estimate.
/// </summary>
internal static class CardRules
{
    public const double WeaponWeight = 70, ArmorWeight = 45;
    public const int ArmorPieces = 4;
    // Common, Uncommon, Rare, Legendary, Cosmos, Extreme, Divine. The rarer ones are too rare to matter here.
    private static readonly double[] Base = [57.2802, 29.1667, 12.5, 0.9375, 0.104167, 0.010417, 0.001042];
    private static readonly double[] LuckPower = [0, 0.34, 0.74, 1.68, 2.2, 2.2, 2.2];
    private static readonly double[] ArmorSize = [1, 1.1, 1.3, 1.6, 2, 3, 4.5];
    private static readonly double[] WeaponSize = [1, 1.1, 1.3, 1.6, 2, 2.3, 2.6];
    private static readonly double[] FlatDamage = [2, 3, 4, 6, 7, 8, 9];
    public const int Rarities = 7;

    /// <summary>The chance of each rarity. Luck 1 is +100%.</summary>
    public static double[] Chances(double luck)
    {
        var w = Base.Select((b, i) => b * Math.Pow(1 + Math.Max(0, luck), LuckPower[i])).ToArray();
        var sum = w.Sum();
        return w.Select(v => v / sum).ToArray();
    }

    // Armor card amounts before the rarity. Percent stats are in percent points.
    private static readonly (string Stat, double Step, string Text)[] Armor =
    [
        ("maxhp", 18, "Max HP"), ("luck", 10, "Luck"), ("thorns", 10, "Thorns"), ("gold", 9, "Gold gain"), ("damage", 8.75, "Damage"), ("critdamage", 8.75, "Crit damage"),
        ("armor", 8.75, "Armor"), ("pickup", 8.75, "Pickup range"), ("evasion", 8.75, "Evasion"), ("chestdrop", 8.75, "Chest drop"), ("elitespawn", 8.75, ""),
        ("elitedamage", 8, "Damage vs elites"), ("knockback", 8, "Knockback"), ("powerupchance", 8, "Powerup chance"), ("difficulty", 7, "Difficulty"),
        ("lifesteal", 6.25, "Lifesteal"), ("xp", 6, "XP gain"), ("critchance", 6, "Crit chance"), ("range", 6, "Range"), ("attackspeed", 6, "Attack speed"),
        ("dashdistance", 6, "Dash distance"), ("projsize", 6, "Projectile size"), ("projspeed", 6, "Projectile speed"), ("poweruppower", 6, "Powerup power"),
        ("movespeed", 5, "Move speed"), ("regen", 0.6, "HP regen per second"), ("jumps", 0.6, "Extra jumps"),
    ];

    private static readonly string[] Second = ["difficulty", "luck", "xp", "gold", "critchance", "critdamage", "damage"];
    private static readonly string[] Tenths = ["regen", "lifesteal", "jumps"];

    private static string Line((string Stat, double Step, string Text) stat, int rarity)
    {
        var tenths = Tenths.Contains(stat.Stat);
        double amount = 0;
        for (var t = 0; t <= rarity; t++)
        {
            var rolled = Math.Round(ArmorSize[t] * stat.Step * 0.8, tenths ? 1 : 0);
            amount = t == 0 ? rolled : Math.Max(rolled, amount + (tenths ? 0.1 : 1));
        }
        var percent = stat.Stat == "difficulty" || Stats.ByKey.TryGetValue(stat.Stat, out var known) && known.Unit == StatUnit.Percent;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"+{amount:0.#}{(percent ? "%" : "")} {stat.Text}");
    }

    /// <summary>Every armor card of one rarity with its chance: two stats, the first any of 27 and the second one of seven.</summary>
    public static IEnumerable<(string Text, double Chance)> ArmorCards(int rarity)
    {
        foreach (var first in Armor)
        {
            var seconds = Second.Where(s => s != first.Stat).ToList();
            foreach (var second in seconds)
            {
                var lines = new[] { first, Armor.First(a => a.Stat == second) }.Where(a => a.Text != "").Select(a => Line(a, rarity));
                yield return (string.Join("\n", lines), 1.0 / Armor.Length / seconds.Count);
            }
        }
    }

    // What a card of each weapon can raise, from the game's code.
    private static readonly Dictionary<string, string> Raises = new()
    {
        ["Implosion"] = "D S C M N", ["Aura"] = "D S C M U", ["Pulse Aura"] = "D S C M", ["Guided Missile"] = "D S V C M N", ["Spirit Spear"] = "D S N C M",
        ["Black Hole"] = "D S V N", ["Meteor"] = "D S C M N", ["Radioactive Dust"] = "D S L P U", ["Fallout"] = "D S L P", ["Coronabirus"] = "D S P N",
        ["Slot Machine"] = "D C M", ["Playing Card"] = "D V C M N H", ["Wheel of Fortune"] = "D C M N V A", ["Heads or Tails"] = "D V C M N S",
        ["Dice Roll"] = "D S V N H", ["Firecracker"] = "D S N C M", ["Combo Counter"] = "D L C M", ["Burning Forge"] = "D S V N C M",
        ["Zeus Lightning"] = "D C M N B", ["Fireball"] = "D S V C M N", ["Shotgun"] = "A D N C M", ["Claws"] = "D C M N", ["Water Drop"] = "D S V N",
        ["Solar System"] = "D O N C M", ["Plague"] = "D C M N", ["Judgment Arrow"] = "D V C M B", ["Goblin Catapult"] = "D N I C M",
        ["Olympus Fist"] = "D S N C M", ["Donation"] = "D V C M N", ["Mysterious Trap"] = "D S N I", ["Hungry Mimic"] = "D S N",
        ["9mm"] = "D V N C M B", ["Mjolnir"] = "D S N C M", ["Whip"] = "A D S C M", ["Shuriken"] = "D S N C M", ["Drill"] = "D S C M",
        ["Chainsaw"] = "D S N C M", ["Circular Saw"] = "D S N C M", ["Tornado"] = "D S N C M", ["Vinyl"] = "D S N C M", ["Static Cone"] = "D S N C M",
        ["Katana"] = "D S C M N", ["Blood Crescent"] = "D S N C M", ["Phantom Blades"] = "D N I C M",
    };
    private const string Usual = "D S N C M";

    /// <summary>Every upgrade card for this weapon at one rarity with its chance. A common card raises one thing 45% of the time, any other two.</summary>
    public static IEnumerable<(IReadOnlyList<UpgradeLine> Lines, double Chance)> WeaponCards(HeldWeapon weapon, int rarity)
    {
        var size = WeaponSize[rarity];
        var lines = Raises.GetValueOrDefault(weapon.Name, Usual).Split(' ').Select(code => Upgrade(code, weapon, size, FlatDamage[rarity])).ToList();
        var two = rarity == 0 ? 0.55 : 1.0;
        var pairs = lines.Count * (lines.Count - 1) / 2;
        for (var i = 0; i < lines.Count; i++)
        {
            if (two < 1) yield return ([lines[i]], (1 - two) / lines.Count);
            for (var j = i + 1; j < lines.Count; j++) yield return ([lines[i], lines[j]], two / pairs);
        }
    }

    // What isn't read from the weapon, such as its size, counts from 1.
    private static UpgradeLine Upgrade(string code, HeldWeapon weapon, double size, double flat)
    {
        var name = weapon.Name;
        UpgradeLine Grow(string label, double now, double by) => new(label, now, Math.Round(now + by * size, 2), false, false);
        return code switch
        {
            "D" => new("Damage", weapon.FlatDamage, weapon.FlatDamage + flat + (name == "Shotgun" ? 2 : 0), false, true),
            "A" => Grow("Attack Speed", Math.Max(1, weapon.AttackSpeed), name is "Claws" or "Wheel of Fortune" ? 0.08 : 0.1),
            "S" => Grow("Projectile Size", 1, name == "Mushroom" ? 0.2 : name == "Coronabirus" ? 0.16 : 0.15),
            "V" => Grow("Projectile Speed", 1, name == "Judgment Arrow" ? 0.3 : 0.15),
            "C" => new("Crit Chance", weapon.CritChance * 100, (weapon.CritChance + 0.05 * size) * 100, true, false),
            "M" => new("Crit Damage", weapon.CritDamage * 100, (weapon.CritDamage + (name == "Whip" ? 0.18 : 0.2) * size) * 100, true, false),
            "N" => Grow("Projectile Count", 1 + weapon.ExtraProjectiles, 1),
            "P" => Grow("Poison", 1, 0.2),
            "L" => Grow("Duration", 1, name == "Mushroom" ? 0.3 : 0.25),
            "I" => Grow("Minion Speed", 1, 0.15),
            "O" => Grow("Orbit Speed", 1, name == "Solar System" ? 0.65 : 0.15),
            "U" => Grow("Pulse Speed", 1, 0.1),
            "H" => Grow("Roll Luck", 1, 0.5),
            _ => Grow("Bounces", 1, 1),
        };
    }
}

/// <summary>How good a fresh deal of cards is likely to be, to weigh it against the one on the screen.</summary>
internal sealed class CardOdds
{
    // Each thing that can be drawn: its weight, and the values it can have with their chances, lowest first.
    private readonly List<(double Weight, double[] Values, double[] Upto)> _pool = [];
    private readonly int _cards;
    private readonly double[] _grid;
    private double[]? _best;

    public CardOdds(IEnumerable<(double Weight, IEnumerable<(double Value, double Chance)> Cards)> pool, int cards)
    {
        foreach (var (weight, values) in pool)
        {
            var sorted = values.OrderBy(v => v.Value).ToList();
            var upto = new double[sorted.Count];
            var total = 0.0;
            for (var i = 0; i < sorted.Count; i++) upto[i] = total += sorted[i].Chance;
            if (sorted.Count > 0) _pool.Add((weight, sorted.Select(v => v.Value).ToArray(), upto.Select(u => u / total).ToArray()));
        }
        _cards = Math.Min(cards, _pool.Count);
        var all = _pool.SelectMany(p => p.Values).Order().ToList();
        // A few hundred points say enough about where the values lie.
        _grid = all.Count <= 400 ? [.. all.Distinct()] : [.. Enumerable.Range(0, 400).Select(i => all[i * (all.Count - 1) / 399]).Distinct()];
    }

    // The chance that the best card of a deal is worth no more than each point of the grid. Cards are drawn by weight, none twice.
    private double[] Best()
    {
        if (_best is not null) return _best;
        var upto = _pool.Select(p => _grid.Select(x =>
        {
            var i = Array.BinarySearch(p.Values, x);
            if (i < 0) i = ~i - 1;
            else while (i + 1 < p.Values.Length && p.Values[i + 1] <= x) i++;
            return i < 0 ? 0 : p.Upto[i];
        }).ToArray()).ToList();
        var best = new double[_grid.Length];
        var drawn = new bool[_pool.Count];
        var chances = new double[_cards + 1][];
        for (var d = 0; d <= _cards; d++) chances[d] = new double[_grid.Length];
        Array.Fill(chances[0], 1);
        void Draw(int depth, double chance, double left)
        {
            if (depth == _cards)
            {
                for (var g = 0; g < best.Length; g++) best[g] += chance * chances[depth][g];
                return;
            }
            for (var i = 0; i < _pool.Count; i++)
            {
                if (drawn[i]) continue;
                drawn[i] = true;
                for (var g = 0; g < best.Length; g++) chances[depth + 1][g] = chances[depth][g] * upto[i][g];
                Draw(depth + 1, chance * _pool[i].Weight / left, left - _pool[i].Weight);
                drawn[i] = false;
            }
        }
        Draw(0, 1, _pool.Sum(p => p.Weight));
        return _best = best;
    }

    /// <summary>The average worth of the best card in a deal.</summary>
    public double Expected
    {
        get
        {
            var (best, sum, before) = (Best(), 0.0, 0.0);
            for (var g = 0; g < _grid.Length; g++) { sum += _grid[g] * (best[g] - before); before = best[g]; }
            return sum;
        }
    }

    /// <summary>The worth that this share of all deals stays under.</summary>
    public double Below(double share)
    {
        var best = Best();
        for (var g = 0; g < _grid.Length; g++)
            if (best[g] >= share) return _grid[g];
        return _grid.Length > 0 ? _grid[^1] : 0;
    }
}
