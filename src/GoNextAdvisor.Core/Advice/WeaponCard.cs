using System.Globalization;
using System.Text.RegularExpressions;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Core.Advice;

/// <summary>One line of an upgrade card, such as "Projectile Count: 1.0 → 2.3".</summary>
/// <param name="Added">The card writes flat bonuses with a plus sign, such as "+0 → +2". They add to a base that the card doesn't show.</param>
public sealed record UpgradeLine(string Label, double Old, double New, bool Percent, bool Added);

/// <summary>Reads the numbers on a weapon upgrade card and estimates how much more damage the weapon does.</summary>
public static partial class WeaponCard
{
    public static IReadOnlyList<UpgradeLine> Read(string text) => Line().Matches(text).Select(m => new UpgradeLine(Long(m.Groups["label"].Value.Trim()),
        Number(m.Groups["old"].Value), Number(m.Groups["new"].Value), m.Groups["unit"].Value == "%", m.Groups["old"].Value.StartsWith('+'))).ToList();

    /// <summary>The weapon's damage after the upgrade, divided by its damage before.</summary>
    public static double Factor(IEnumerable<UpgradeLine> lines, DamageModel model, HeldWeapon? weapon = null)
    {
        var all = lines.ToList();
        var name = weapon?.Name ?? "";
        // The card shows what the weapon has now, but only for what it changes.
        (double Old, double New) Crit(string label, double now) => all.FirstOrDefault(l => l.Label == label) is { } l ? (l.Old / 100, l.New / 100) : (now, now);
        var (chance, damage) = (Crit("Crit Chance", weapon?.CritChance ?? 0), Crit("Crit Damage", weapon?.CritDamage ?? 0));
        // Crit chance and crit damage multiply each other, so they count together.
        var factor = model.CritOf(chance.New, damage.New) / model.CritOf(chance.Old, damage.Old);
        // Most of a Circular Saw's damage is bleed, which never crits.
        if (name == "Circular Saw") factor = Math.Pow(factor, 0.2);
        foreach (var line in all)
        {
            var ratio = line.Old > 0 && line.New > 0 ? line.New / line.Old : 1;
            double Up(double power) => line.Old > 0 ? Math.Pow(ratio, power) : 1.05;
            factor *= line.Label switch
            {
                "Crit Chance" or "Crit Damage" => 1,
                "Damage" => line.Added ? DamageRatio(name, weapon, line.Old, line.New) : ratio,
                "Attack Speed" or "Pulse Speed" or "Minion Speed" => ratio,
                "Projectile Count" => Projectiles(name, line.Old, line.New, model.ExtraProjectiles),
                "Orbit Speed" => Math.Pow(ratio, name == "Solar System" ? 0.6 : 0.7),
                "High Card" or "Roll Luck" => Up(0.4),
                "Projectile Speed" => name == "Circular Saw" ? 1 : Math.Pow(ratio, name == "Black Hole" ? 0.5 : 0.1),
                "Projectile Size" or "Size" => Up(name switch { "Aura" or "Pulse Aura" => 0.5, "Black Hole" or "Void Tentacles" => 0.4, "Drill" => 0.2, "Circular Saw" => 0.1, _ => 0.3 }),
                "Duration" => Up(name is "Radioactive Dust" ? 0.65 : 0.3),
                // Poison and bounces: part of the damage, or more targets now and then.
                _ => Up(0.3),
            };
        }
        return factor;
    }

    // A hit is the weapon's own damage plus what upgrades and the player add. The own damage is from the game's code, build 27707576.
    private static double DamageRatio(string name, HeldWeapon? weapon, double old, double now)
    {
        var (own, each) = name switch
        {
            "Whip" => (12.0, 1.0), "Circular Saw" or "Drill" => (3, 1), "Pulse Aura" => (5, 1), "Aura" => (6, 20), "Black Hole" => (1.5, 1),
            "Shotgun" => (2, 1), "Shuriken" => (8, 1), "9mm" or "Olympus Fist" => (11, 1), "Meteor" or "Mjolnir" => (14, 1),
            "Guided Missile" => (13, 1), "Katana" or "Lasso" or "Claws" or "Hot Potato" => (12, 1),
            "D20" or "Goblin Catapult" => (9, 1), "Blood Crescent" or "Bouncing Comet" or "Firecracker" or "Static Cone" or "Vinyl" or "Dice Roll" => (8, 1),
            "Void Tentacles" => (TentaclesOwn(weapon?.Level ?? 1), 5),
            _ => (10, 1),
        };
        return (own + each * now) / (own + each * old);
    }

    private static double TentaclesOwn(int level)
    {
        var late = Math.Pow(Math.Max(0, Math.Min(level, 50) - 4) / 46.0, 2);
        return 10 * (1 + 5.5 * (level - 1) / 49) * (1 + 3 * late);
    }

    // What more projectiles do depends on the weapon. From the game's code, how crowds and bosses mix is our judgment.
    private static double Projectiles(string name, double old, double now, double extra)
    {
        // The game fires whole projectiles only. A part of one waits for the next, so it counts for half.
        double Count(double card) => Math.Max(1, (Math.Floor(card + 1e-6) + card) / 2) + extra;
        var (before, after) = (Count(old), Count(now));
        return name switch
        {
            // Its card shows the pellets.
            "Shotgun" => after / before,
            "Aura" or "Pulse Aura" or "Judgment Arrow" or "Sword of Damocles" or "Combo Counter" or "Super Combo" or "Prospector" or "Radioactive Dust" or "Phantom Blades" => after / before,
            "Fallout" => Math.Pow(after / before, 0.6),
            "Black Hole" => Math.Pow(after / before, 0.9),
            // Each crack aims at another monster. On one boss, the next two cracks do half.
            "Whip" => (after / before + (1 + 0.5 * Math.Min(after - 1, 2)) / (1 + 0.5 * Math.Min(before - 1, 2))) / 2,
            "Void Tentacles" => (1 + 0.36 * (Math.Min(after, 6) - 1)) / (1 + 0.36 * (Math.Min(before, 6) - 1)) * Math.Max(1, after / Math.Max(6, before)),
            "Drill" => Math.Pow(after / before, 0.35),
            _ => Math.Pow(after / before, 0.8),
        };
    }

    /// <summary>For example "projectile count 1 to 2.3".</summary>
    public static string Describe(UpgradeLine line)
    {
        var unit = line.Percent ? "%" : "";
        return $"{line.Label.ToLowerInvariant()} {line.Old:0.##}{unit} to {line.New:0.##}{unit}";
    }

    private static string Long(string label) => label.Replace("Dmg", "Damage").Replace("Proj. ", "Projectile ").Replace("Proj ", "Projectile ").Replace("Atk ", "Attack ");
    private static double Number(string text) => double.Parse(text.Replace(',', '.').TrimStart('+'), CultureInfo.InvariantCulture);

    [GeneratedRegex(@"(?<label>[A-Za-z][A-Za-z. ]*?)\s*:\s*(?<old>[+-]?\d+(?:[.,]\d+)?)\s*(?:%|s)?\s*(?:→|->)\s*(?<new>[+-]?\d+(?:[.,]\d+)?)\s*(?<unit>%|s)?")]
    private static partial Regex Line();
}
