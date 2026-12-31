using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

public enum Goal { Damage, Balanced, Survive }

/// <summary>What a bonus is worth to the current build, split into attack, defence and growth. Each part is a logarithm, so parts add up.</summary>
public readonly record struct Gain(double Attack, double Defence, double Growth)
{
    public static Gain operator +(Gain a, Gain b) => new(a.Attack + b.Attack, a.Defence + b.Defence, a.Growth + b.Growth);
    public static Gain operator *(Gain a, double share) => new(a.Attack * share, a.Defence * share, a.Growth * share);

    public double Total(Goal goal) => goal switch
    {
        Goal.Damage => Attack + 0.3 * Defence + 0.3 * Growth,
        Goal.Survive => 0.4 * Attack + Defence + 0.4 * Growth,
        _ => Attack + 0.7 * Defence + 0.5 * Growth,
    };
}

/// <summary>
/// A simple model of what stats are worth, after the game's damage rules in docs/game-rules.md. It leaves out most of
/// them, so it is only used to put picks in order, and the numbers are never shown as facts.
/// </summary>
public sealed class DamageModel
{
    // Fits the armor and damage taken in three of the game's own run logs to within 1%.
    internal const double ArmorHalf = 0.805;

    private readonly IReadOnlyDictionary<string, double> _stats;
    private readonly double _projectiles, _health, _early, _hits, _difficulty;
    // Crit chance and crit damage of each weapon, with its share of the damage. A weapon without data stands for a usual one.
    private readonly IReadOnlyList<(double Share, double Chance, double Damage)> _crits;

    // The share of the damage that is done by a Shotgun.
    private readonly double _shotgun;

    /// <summary>The map that the run is on, from 1.</summary>
    public int Map { get; }

    public DamageModel(Snapshot? run)
    {
        Map = Math.Max(1, run?.MapNumber ?? 1);
        _stats = run?.Stats ?? new Dictionary<string, double>();
        var weapons = run?.Weapons ?? [];
        _crits = weapons.Count > 0 ? weapons.Select(w => (ShareOf(w, weapons).Expected, w.CritChance, w.CritDamage)).ToList() : [(1, 0.05, 0)];
        _projectiles = 1 + Stat("projectiles", 0) + (weapons.Count > 0 ? weapons.Average(w => w.ExtraProjectiles) : 0);
        _shotgun = weapons.Where(w => w.Name == "Shotgun").Sum(w => ShareOf(w, weapons).Expected);
        _health = Math.Max(50, run?.MaxHealth ?? 100);
        _hits = HitsPerWeapon * Math.Max(1, weapons.Count) * _projectiles * Stat("attackspeed", 1);
        _difficulty = Math.Max(0, run?.Difficulty ?? 0);
        Urgency = run is null ? 1 : UrgencyOf(run);
        // XP, gold and luck pay off over the rest of the run.
        _early = Math.Clamp(1 - (run?.Level ?? 1) / 120.0, 0.25, 1);
    }

    /// <summary>
    /// Average damage per hit compared with no crits: 1 + p(m - 1). From 100% chance on every hit crits,
    /// and the game adds what is above 100% to the crit damage.
    /// </summary>
    public static double CritFactor(double chance, double multiplier) =>
        1 + Math.Clamp(chance, 0, 1) * (Math.Max(1, multiplier) - 1 + Math.Max(0, chance - 1));

    // The game's own sum: a crit does twice the damage, plus the bonuses of the player and the weapon.
    public double CritChance => _crits.Sum(w => w.Share * w.Chance) + Stat("critchance", 0);

    /// <summary>The part of all damage that comes from crits, 0 to 1.</summary>
    public double CritShare => _crits.Sum(w =>
    {
        var chance = Math.Clamp(w.Chance + Stat("critchance", 0), 0, 1);
        return w.Share * (1 - (1 - chance) / CritOf(w.Chance, w.Damage));
    });

    // Weapon by weapon, because one can be above 100% while another still has room.
    private double CritGain(double chance, double damage) => _crits.Sum(w => w.Share * CritOf(w.Chance + chance, w.Damage + damage) / CritOf(w.Chance, w.Damage));

    /// <summary>
    /// How much of this crit chance still makes more hits crit, from 1 (all of it) to 0. The rest isn't lost: the game's code
    /// adds what is above 100% to the crit damage, so 10% too much is worth exactly 10% crit damage.
    /// </summary>
    public double CritRoom(double amount = 0.1)
    {
        double Below(double chance) => Math.Clamp(1 - chance - Stat("critchance", 0), 0, amount) / amount;
        return amount <= 0 ? 1 : _crits.Sum(w => w.Share * Below(w.Chance));
    }

    /// <summary>Most hits crit anyway, so more crit chance is mainly crit damage.</summary>
    public bool CritFull => CritRoom() < 0.5;

    /// <summary>A weapon's measured share of the damage, and the share to expect from now on.</summary>
    internal static (double Measured, double Expected) ShareOf(HeldWeapon weapon, IReadOnlyList<HeldWeapon> weapons)
    {
        var all = weapons.Sum(w => w.Damage);
        var equal = 1.0 / Math.Max(1, weapons.Count);
        // A weapon that came late has done little yet, so an equal share counts for half.
        return all > 0 ? (weapon.Damage / all, (weapon.Damage / all + equal) / 2) : (0, equal);
    }

    /// <summary>The crit factor of one weapon, from its own crit chance and crit damage and the player's.</summary>
    public double CritOf(double chance, double damage) => CritFactor(chance + Stat("critchance", 0), StatSheet.BaseCrit + Stat("critdamage", 1) - 1 + damage);

    /// <summary>How much more survival counts now: 1 when healthy, up to 3 near death when nothing brings health back.</summary>
    public double Urgency { get; }

    /// <summary>The worth of a gain for this goal, with survival weighed by the health that is left.</summary>
    public double Worth(Gain gain, Goal goal) => (gain with { Defence = gain.Defence * Urgency }).Total(goal);

    private double UrgencyOf(Snapshot run)
    {
        const double fine = 0.6;
        if (run.MaxHealth <= 0 || run.Health <= 0) return 1;
        var missing = Math.Clamp(1 - run.Health / (fine * run.MaxHealth), 0, 1);
        // Healing a quarter of the health within half a minute gets the player out of it.
        var heals = 30 * HealingWith(0, 0) >= 0.25 * run.MaxHealth;
        return 1 + (heals ? 0.8 : 2) * missing;
    }

    /// <summary>Projectiles that the player adds to every weapon.</summary>
    public double ExtraProjectiles => Stat("projectiles", 0);
    public double Now(string stat) => _stats.GetValueOrDefault(stat);
    public double MaxHealth => _health;

    public Gain Of(string stat, double amount)
    {
        double Grow(double fallback, double baseline = 0) => Ln((baseline + Stat(stat, fallback) + amount) / (baseline + Stat(stat, fallback)));
        return stat switch
        {
            "damage" or "attackspeed" => new(Grow(1), 0, 0),
            "critchance" => new(Ln(CritGain(amount, 0)), 0, 0),
            "critdamage" => new(Ln(CritGain(0, amount)), 0, 0),
            // The game gives a Shotgun 65% more damage for each of the player's extra projectiles, instead of more pellets.
            "projectiles" => new((1 - _shotgun) * 0.8 * Ln((_projectiles + amount) / _projectiles)
                + _shotgun * Ln((1 + 0.65 * (ExtraProjectiles + amount)) / (1 + 0.65 * ExtraProjectiles)), 0, 0),
            // The game adds this to +% damage instead of multiplying the two, so it is worth less with much damage.
            "elitedamage" => new(0.25 * Grow(1, Stat("damage", 1) - 1), 0, 0),
            "projsize" => new(0.3 * Grow(1), 0, 0),
            "range" => new(0.15 * Grow(1), 0, 0),
            "projspeed" => new(0.1 * Grow(1), 0, 0),
            "knockback" => new(0, 0.1 * Grow(1), 0),
            "maxhp" => new(0, Ln((_health + amount) / _health), 0),
            "armor" => new(0, Grow(0, ArmorHalf), 0),
            "evasion" => new(0, Grow(0, 1), 0),
            "lifesteal" => new(0, Heals(0, amount), 0),
            "regen" => new(0, Heals(amount, 0), 0),
            "thorns" => new(0.002 * amount, Ln((1 - ThornsBlock(Stat(stat, 0))) / (1 - ThornsBlock(Stat(stat, 0) + amount))), 0),
            "movespeed" => new(0, 0.5 * Grow(1), 0),
            "dashdistance" => new(0, 0.15 * Grow(1), 0),
            "jumps" => new(0, 0.05 * amount, 0),
            // The XP for a level rises with about the level, so levels rise with about the square root of the XP.
            "xp" => new(0, 0, Later * _early * More(Grow(1), 0.48)),
            "luck" => new(0, 0, Later * _early * (LuckOn(Stat(stat, 0) + amount) - LuckOn(Stat(stat, 0)))),
            // Chest prices rise with about the square of the chests bought, so chests rise with about the cube root of the gold.
            "gold" => new(0, 0, Later * _early * More(Grow(1), 1.0 / 3)),
            "chestdrop" => new(0, 0, 0.5 * _early * Ln(EliteChest(Stat(stat, 0) + amount) / EliteChest(Stat(stat, 0)))),
            "pickup" => new(0, 0, 0.2 * _early * Grow(1)),
            "powerupchance" => new(0, 0, 0.2 * Ln(PowerupChance(Stat(stat, 1) + amount) / PowerupChance(Stat(stat, 1)))),
            "poweruppower" => new(0, 0, 0.2 * Ln(PowerupPower(Stat(stat, 1) + amount) / PowerupPower(Stat(stat, 1)))),
            _ => default,
        };
    }

    // Our estimate of what all later levels, or all later chests and items, add to a run, as a logarithm and averaged over the time left.
    private const double Later = 1.75;
    private static double More(double ln, double power) => Math.Exp(power * ln) - 1;

    // Our estimate for a weapon with one projectile and no attack speed bonus. The game's intervals aren't read.
    private const double HitsPerWeapon = 1.2;
    /// <summary>
    /// Health back per second. From the game's code: lifesteal is no share of the damage. Each hit heals 1 HP with that chance.
    /// </summary>
    private double HealingWith(double regen, double lifesteal) => Math.Max(0, Stat("regen", 0) + regen + _hits * (Stat("lifesteal", 0) + lifesteal));
    // What comes back in 20 seconds counts like that much more health.
    private double Heals(double regen, double lifesteal) => Ln((_health + 20 * HealingWith(regen, lifesteal)) / (_health + 20 * HealingWith(0, 0)));

    // All from the game's code, Common first: a rarity's weight is multiplied by (1 + Luck) to its power. The first pair is for
    // blessings and level-up cards with how large they are, the second for chests. An item's worth by rarity is our estimate.
    private static readonly (double Weight, double Power, double Worth)[] Cards =
        [(57.28, 0, 1), (29.17, 0.34, 1.1), (12.5, 0.74, 1.3), (0.94, 1.68, 1.6), (0.104, 2.2, 2), (0.0104, 2.2, 3), (0.001, 2.2, 4.5)];
    private static readonly (double Weight, double Power, double Worth)[] Chests =
        [(728.9, 0, 1), (170, 0.42, 1.5), (75, 0.95, 2), (25, 1.55, 3), (1, 2.2, 4.5), (0.115, 2.2, 6)];
    /// <summary>How much larger luck makes the average card and the average chest item, as logarithms added up.</summary>
    internal static double LuckOn(double luck)
    {
        double Average((double Weight, double Power, double Worth)[] tiers)
        {
            var weights = tiers.Select(t => t.Weight * Math.Pow(1 + Math.Max(0, luck), t.Power)).ToList();
            return weights.Zip(tiers, (w, t) => w * t.Worth).Sum() / weights.Sum();
        }
        return Ln(Average(Cards)) + Ln(Average(Chests));
    }

    /// <summary>The chance that an elite drops a chest, from the game's code: 0.25% without a bonus, and never above 2%.</summary>
    internal static double EliteChest(double bonus) => bonus <= 0 ? 0.0025 * Math.Max(0.01, 1 + bonus) : 0.02 - 0.0175 / (1 + bonus / 7);
    // Both from the game's code: what goes above 1 counts less and less, up to 6 and 3.
    internal static double PowerupChance(double chance) => chance <= 1 ? Math.Max(0.01, chance) : 1 + 5 * (chance - 1) / (chance + 4);
    internal static double PowerupPower(double power) => power <= 1 ? Math.Max(0.01, power) : 1 + 2 * (power - 1) / (power + 1);

    /// <summary>
    /// What more difficulty costs. From the game's code, and checked in a live run: at difficulty D monsters have 1 + 2D times the health,
    /// bosses 1 + 6D and monster damage is 1 + 0.05D. There are 1 + D times the monsters, which give XP and gold to those who can kill them.
    /// </summary>
    public Gain Harder(double amount)
    {
        if (amount == 0) return default;
        var to = Math.Max(0, _difficulty + amount);
        double Times(double by) => Ln((1 + by * to) / (1 + by * _difficulty));
        // Our estimates: a quarter of the fight is against bosses, a quarter is against monsters that die in one hit anyway,
        // and half of the extra monsters pay off.
        var paid = 0.5 * Later * _early * (More(Times(1), 0.48) + More(Times(1), 1.0 / 3));
        return new(-0.5 * Times(2) - 0.25 * Times(6), -Times(0.05), paid);
    }

    /// <summary>The part of each monster hit that Thorns block, from the game's code: 1% per 100 Thorns, up to 20%.</summary>
    internal static double ThornsBlock(double thorns) => Math.Clamp(thorns / 10_000, 0, 0.2);

    private double Stat(string key, double fallback) => _stats.TryGetValue(key, out var v) && v > 0 ? v : fallback;
    private static double Ln(double ratio) => ratio > 0 ? Math.Log(ratio) : -1;
}
