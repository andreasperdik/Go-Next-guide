namespace GoNextAdvisor.Core.Advice;

/// <param name="Text">What it does, in short.</param>
/// <param name="Stat">The stat that a build has to want for the passive to serve it.</param>
/// <param name="Gain">Our estimate of what it adds on average.</param>
public sealed record PassiveWorth(string Text, string Stat, Gain Gain);

/// <summary>
/// The passives that come up in level-ups, and that completed items of the phone booth carry. The effects are the game's own texts, build 27672196. How
/// often a condition holds is our assumption, so the worth is an estimate.
/// </summary>
public static class Passives
{
    // Enemies close to the player, and the part of the damage that goes to bosses and elites.
    private const double Near = 3, OnBosses = 0.25;
    // Metres per second of a projectile without bonuses, and of the player. Both are rough, since each weapon has its own.
    private const double ProjectileSpeed = 15, RunSpeed = 7;

    /// <summary>Null for a passive that this version doesn't know.</summary>
    public static PassiveWorth? Of(string name, DamageModel model)
    {
        var crit = Math.Clamp(model.CritChance, 0, 1);
        var size = Math.Max(0.1, model.Now("projsize") is > 0 and var s ? s : 1);
        var speed = ProjectileSpeed * (model.Now("projspeed") is > 0 and var v ? v : 1);
        var burst = 1 + Math.Max(0, model.ExtraProjectiles);
        PassiveWorth Damage(string text, double share, string stat = "damage") => new(text, stat, new Gain(Math.Log(1 + Math.Max(0, share)), 0, 0));
        PassiveWorth Bonus(string text, string stat, double amount) => new(text, stat, model.Of(stat, amount));

        return name.Replace(" ", "").ToLowerInvariant() switch
        {
            "executioner" => Damage("enemies below 15% HP take +150% damage", 0.1),
            "overkill" => Damage("5% of excess damage goes to the nearest enemy", 0.01),
            "crushingblow" => Damage("every 10th hit does 300% damage", 0.2),
            "predator" => Damage("double damage to an enemy that stands alone", 0.1),
            "crowdbreaker" => Damage("+8% damage per enemy close to you, up to +80%", 0.08 * Near),
            "escalation" => Damage("+1% damage per hit in a row on the same target, up to +50%", 0.1),
            "dominance" => Damage("+100% damage for 2 s after killing an elite", 0.05),
            "storedforce" => Damage("+1% damage per second while you stand still", 0.03),
            "shatterpoint" => Damage("+30% damage to enemies hit again within 0.6 s", 0.15),
            "pressure" => Damage("+3% damage per second without being hit, up to +60%", 0.25),
            "payback" => Damage("your next attack doubles when you are hit", 0.01),
            "titanslayer" => Damage("+6% damage per hit in a row on a boss or elite, up to +150%", OnBosses * 0.8, "elitedamage"),
            "merciless" => Damage("+50% damage for 10 s after killing a boss", 0.03),
            "adrenaline" => Bonus("+50% attack speed for 5 s after killing a boss", "attackspeed", 0.02),
            "overflowingspeed" => Damage("attack speed above 50 attacks a second becomes damage", 0.02, "attackspeed"),
            "flurry" => Bonus("+2% attack speed per hit in a row, up to +60%", "attackspeed", 0.45),
            "hyperactive" => Bonus("+4% attack speed per m/s above your base speed, up to +40%", "attackspeed", Math.Clamp(0.04 * RunSpeed * (model.Now("movespeed") - 1), 0, 0.4)),
            "accelerant" => Bonus("+1% attack speed per kill in one hit, up to +30%", "attackspeed", 0.1),
            // A chain of crits lasts 1 / (1 - chance) hits on average.
            "criticalmomentum" => Bonus("+3% crit chance per crit in a row, up to +45%", "critchance", crit >= 1 ? 0 : Math.Min(0.45, 0.03 * crit / (1 - crit))),
            "supercrit" => Damage("20% of crits do double damage", 0.2 * CritShare(model), "critchance"),
            "jackpot" => Damage("every 20th crit does five times the damage", 0.2 * CritShare(model), "critchance"),
            "markedfordeath" => Damage("crits mark enemies, which then take +20% damage", 0.2 * Math.Min(1, 3 * crit), "critchance"),
            "deadeye" => Bonus("the first hit on an enemy at full health is a crit", "critchance", 0.1 * (1 - crit)),
            "bloodcrit" => Bonus("crit kills heal 2 HP", "regen", 3 * crit) with { Stat = "critchance" },
            "criticalbleed" => Damage("crits add a poison stack", 0.02 * crit, "critchance"),
            "executioncrit" => Bonus("+35% crit chance against enemies below 30% HP", "critchance", 0.35 * 0.3),
            "focusedfury" => Bonus("+2% crit chance per hit in a row on the same target, up to +40%", "critchance", 0.1),
            "fatalchain" => Bonus("+50% crit damage for 4 s after a crit kill", "critdamage", 0.5 * Math.Min(1, 2 * crit)),
            "reboundvolley" => Damage("projectiles that miss fly back", 0.05, "projectiles"),
            "finalround" => Damage("the last projectile of a burst does +60% damage", 0.6 / burst, "projectiles"),
            "firstround" => Bonus("the first projectile of a burst is 60% larger", "projsize", 0.6 / burst),
            "swarmintelligence" => Damage("weapons aim at targets that weren't shot at yet", 0.02, "projectiles"),
            "massiveimpact" => Bonus("projectiles of 150% size or more knock enemies away", "knockback", size >= 1.5 ? 0.2 : 0) with { Stat = "projsize" },
            "crushingpresence" => Damage("40% of your bonus projectile size becomes damage", 0.4 * (size - 1), "projsize"),
            "growingthreat" => Damage("projectiles grow as they fly, up to +60% damage", 0.2, "projsize"),
            "compression" => Damage("projectiles below 100% size gain damage", 0.6 * (1 - size), "damage"),
            "sizeoverflow" => Damage("projectile size above 200% becomes damage", size - 2, "projsize"),
            "machimpact" => Damage("+2.5% damage per m/s of projectile speed above 15, up to +100%", Math.Min(1, 0.025 * (speed - 15)), "projspeed"),
            "sonicboom" => Damage("projectiles at 25 m/s or more send a shockwave", speed >= 25 ? 0.2 : 0.02, "projspeed"),
            "railgun" => Damage("projectiles at 30 m/s or more pierce 2 more enemies", speed >= 30 ? 0.25 : 0.02, "projspeed"),
            "acceleration" => Bonus("projectiles speed up in flight, up to 2.5 times", "projspeed", 0.75),
            "speedsplit" => Damage("projectiles at 20 m/s or more split in two on a hit", speed >= 20 ? 0.3 : 0.03, "projspeed"),
            "velocitycrit" => Bonus("+2% crit damage per m/s of projectile speed above 10, up to +80%", "critdamage", Math.Clamp(0.02 * (speed - 10), 0, 0.8)),
            "instantdelivery" => Damage("projectiles at 28 m/s or more fly 2.2 times as fast", speed >= 28 ? 0.05 : 0, "projspeed"),
            "terminalvelocity" => Damage("projectiles that fly 15 m or more do double damage", 0.15, "range"),
            // Only some weapons bounce, and the advisor doesn't know which of yours do.
            "trickshot" => Damage("each bounce adds 15% damage, if your weapons bounce", 0.04),
            "pinball" => Damage("each bounce adds 12% speed, if your weapons bounce", 0.01),
            "rebound" => Damage("the last bounce flies back to you, if your weapons bounce", 0.02),
            "chainbounce" => Damage("kills give a bounce back, if your weapons bounce", 0.03),
            "perfectricochet" => Damage("every 5th bounce is a crit, if your weapons bounce", 0.02, "critchance"),
            "ricochetexplosion" => Damage("the last bounce explodes, if your weapons bounce", 0.04),
            "infiniterebound" => Damage("35% of crits don't use up a bounce, if your weapons bounce", 0.02, "critchance"),
            _ => null,
        };
    }

    /// <summary>How much of all damage comes from crits.</summary>
    private static double CritShare(DamageModel model)
    {
        var chance = Math.Clamp(model.CritChance, 0, 1);
        var all = model.CritOf(model.CritChance - model.Now("critchance"), 0);
        return all <= 0 ? 0 : Math.Clamp((all - (1 - chance)) / all, 0, 1);
    }
}
