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
}
