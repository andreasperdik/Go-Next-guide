namespace GoNextAdvisor.Core.Game;

public enum StatUnit { Percent, Number }

/// <param name="CardIndex">Position of the stat in the game's card filter list, which card amounts use.</param>
public sealed record Stat(string Key, string Name, string Field, StatUnit Unit, int CardIndex)
{
    public string Format(double value) => Unit == StatUnit.Percent ? $"{value * 100:0.#}%" : $"{value:0.##}";
}

public static class Stats
{
    // Order and CardIndex follow the game's own list (StatFilter). Difficulty (23) and Elite Spawn (24)
    // are card stats without a line on the stats page here.
    public static readonly IReadOnlyList<Stat> All =
    [
        new("damage", "Damage", "damageMult", StatUnit.Percent, 0),
        new("attackspeed", "Attack speed", "fireRateMult", StatUnit.Percent, 1),
        new("critchance", "Crit chance", "critChance", StatUnit.Percent, 2),
        new("critdamage", "Crit damage", "critDamageMult", StatUnit.Percent, 3),
        new("projectiles", "Projectiles", "extraProjectilesAccum", StatUnit.Number, 4),
        new("projsize", "Projectile size", "projectileScaleMult", StatUnit.Percent, 5),
        new("projspeed", "Projectile speed", "projectileSpeedMult", StatUnit.Percent, 6),
        new("range", "Range", "weaponRangeMult", StatUnit.Percent, 7),
        new("knockback", "Knockback", "knockbackMult", StatUnit.Percent, 8),
        new("elitedamage", "Damage vs elites", "eliteDamageMult", StatUnit.Percent, 9),
        new("maxhp", "Extra max HP", "maxHealthBonusAccum", StatUnit.Number, 10),
        new("regen", "HP regen per second", "healthRegenPerSec", StatUnit.Number, 11),
        new("armor", "Armor", "armorRaw", StatUnit.Percent, 12),
        new("evasion", "Evasion", "evasionChance", StatUnit.Percent, 13),
        new("lifesteal", "Lifesteal", "lifestealFraction", StatUnit.Percent, 14),
        new("thorns", "Thorns", "thornsDamage", StatUnit.Number, 15),
        new("movespeed", "Move speed", "_moveSpeedMult", StatUnit.Percent, 16),
        new("dashdistance", "Dash distance", "_dashDistanceMult", StatUnit.Percent, 17),
        new("jumps", "Extra jumps", "extraJumpsAccum", StatUnit.Number, 18),
        new("pickup", "Pickup range", "pickupRange", StatUnit.Percent, 19),
        new("xp", "XP gain", "_xpGainMult", StatUnit.Percent, 20),
        new("gold", "Gold gain", "goldGainMult", StatUnit.Percent, 21),
        new("luck", "Luck", "luck", StatUnit.Percent, 22),
        new("chestdrop", "Chest drop", "rewardDropBonus", StatUnit.Percent, 25),
        new("powerupchance", "Powerup chance", "powerupChanceMult", StatUnit.Percent, 26),
        new("poweruppower", "Powerup power", "powerupBoostMult", StatUnit.Percent, 27),
    ];

    public static readonly IReadOnlyDictionary<string, Stat> ByKey = All.ToDictionary(s => s.Key);

    /// <summary>The names the game uses on its stats page, blessings and pacts, where they differ from ours.</summary>
    private static readonly Dictionary<string, string> GameNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Projectile Count"] = "projectiles", ["Max HP"] = "maxhp", ["HP Regen"] = "regen", ["Elite Damage"] = "elitedamage", ["Powerup Multiplier"] = "poweruppower",
    };

    /// <summary>The key of a stat by the game's name for it, or null.</summary>
    public static string? FromGame(string name) => GameNames.GetValueOrDefault(name) ?? All.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Key;
}

/// <summary>
/// The numbers on the game's own stats page, where they differ from what the game stores. The formulas
/// were read from the game's code, build 27672196. The advice uses the numbers without them.
/// </summary>
public static class StatSheet
{
    /// <summary>Every critical hit does this much before any bonus: twice the damage.</summary>
    public const double BaseCrit = 2;

    /// <summary>What the stored powerup power really does.</summary>
    internal static double PowerupPower(double stored) => stored > 1 ? 1 + 2 * (stored - 1) / (stored + 1) : stored;

    public static IReadOnlyDictionary<string, double> Shown(IReadOnlyDictionary<string, double> stored, double damageTaken, double damageMultiplier = 1)
    {
        double Of(string key) => stored.GetValueOrDefault(key);
        var (evasion, drop, power) = (Of("evasion"), Of("chestdrop"), Of("poweruppower"));
        return new Dictionary<string, double>
        {
            ["damage"] = Of("damage") * damageMultiplier,
            ["attackspeed"] = Of("attackspeed"), ["movespeed"] = Of("movespeed"), ["gold"] = Of("gold"),
            // Crit chance above 100% turns into crit damage.
            ["critdamage"] = Math.Max(1, BaseCrit + Of("critdamage") - 1 + Math.Max(0, Of("critchance") - 1)),
            ["armor"] = 1 - damageTaken,
            ["evasion"] = evasion > 0 ? 0.995 * evasion / (evasion + 1) : evasion,
            ["chestdrop"] = drop > 0 ? (0.02 - 0.0175 / (1 + drop / 7)) / 0.0025 - 1 : Math.Max(-1, drop),
            ["poweruppower"] = PowerupPower(power),
        };
    }
}

/// <summary>
/// What items and the character add to damage, attack speed and thorns while a run goes on. The game keeps these apart from
/// the stat itself, and its stats page adds them up. The sums were read from the game's code, build 27672196.
/// Two are left out, because they change with every step: Speeding Ticket's bonus for speed, and Yeet Energy's in the air.
/// </summary>
/// <param name="values">By the names in <see cref="Fields"/>.</param>
public sealed class LiveBonuses(IReadOnlyDictionary<string, double> values)
{
    // Each of these is a share of damage that is simply added. By item: Gluttony, Boss Music, Wanderer's Boots, Block Party,
    // Last-Minute Essay, Stockholm Syndrome, Main Character Syndrome.
    private static readonly string[] Added = ["gluttonyItemDamageBonus", "bossMusicBonus", "distanceDamageBonus", "blockPartyDamageBonus", "essayDamageBonus", "perKillDamageStack", "gluttonyStacks"];
    // These stand at 1 without a bonus.
    private static readonly string[] AddedAboveOne = ["runDamageMult", "unhingedDamageMult"];
    internal static readonly string[] Fields =
        [.. Added, .. AddedAboveOne, "plotArmorDamagePerArmor", "rageDamagePerHpLostPct", "overclockFireRateBonus", "thornsMaxHpPct", "sickComboDamageBonus", "hyperdriveDamagePerSpeed"];

    /// <param name="damageTaken">The share of damage that armor lets through.</param>
    /// <param name="health">From 0 to 1.</param>
    public double Damage(double damageTaken, double health) => Added.Sum(f => values[f]) + AddedAboveOne.Sum(f => values[f] - 1)
        + values["plotArmorDamagePerArmor"] * Math.Max(0, 1 - damageTaken) + values["rageDamagePerHpLostPct"] * (1 - health);

    public double AttackSpeed => values["overclockFireRateBonus"] + values["bossMusicBonus"];

    public double Thorns(int maxHealth) => values["thornsMaxHpPct"] * maxHealth;

    /// <summary>What multiplies all damage after the bonuses are added up: Terms and Conditions, Sick Combo, Hyperdrive and Supreme Phoenix.</summary>
    public double DamageMultiplier(double moveSpeed, double terms, double rebirths)
    {
        // Doubles 6 times, and then adds 1 for each more.
        double Doubled(double times) => times <= 0 ? 1 : Math.Pow(2, Math.Min(times, 6)) + Math.Max(0, times - 6);
        return Doubled(terms) * (1 + Math.Max(0, values["sickComboDamageBonus"])) * (1 + Math.Max(0, moveSpeed - 1) * values["hyperdriveDamagePerSpeed"]) * Doubled(rebirths);
    }
}

/// <summary>
/// Powerups that multiply a stat for up to 30 seconds. The game multiplies the stored stat itself, so the advice has to take
/// them out, or it would treat a few strong seconds as lasting strength. From the game's code, build 27672196, and a live
/// run: Rage with 121% powerup power took damage from 548.8% to 1012.3% and attack speed from 352% to 795.9%.
/// </summary>
internal static class Boosts
{
    /// <summary>By the game's number for each.</summary>
    internal static readonly IReadOnlyDictionary<int, string> Names = new Dictionary<int, string> { [4] = "Rage", [5] = "Haste", [6] = "Homerun" };

    private static readonly (string Boost, string Stat, double Times)[] Effects =
        [("Rage", "damage", 1.55), ("Rage", "attackspeed", 1.9), ("Haste", "movespeed", 1.8), ("Homerun", "gold", 2.2)];

    /// <summary>How many times the usual damage per second the player does at most: more damage per hit, and more hits.</summary>
    public static double DamageTimes(Snapshot run)
    {
        var power = StatSheet.PowerupPower(Math.Max(0.01, run.Stats.GetValueOrDefault("poweruppower", 1)));
        return Effects.Where(e => e.Stat is "damage" or "attackspeed" && run.Boosts.Contains(e.Boost)).Aggregate(1.0, (all, e) => all * Math.Max(1, e.Times * power));
    }

    /// <summary>What the player gained since the powerup started is divided as well. That is little.</summary>
    public static void TakeOut(Dictionary<string, double> stats, IReadOnlyList<string> active)
    {
        var power = StatSheet.PowerupPower(Math.Max(0.01, stats["poweruppower"]));
        foreach (var (boost, stat, times) in Effects)
            if (active.Contains(boost)) stats[stat] /= times * power;
    }
}
