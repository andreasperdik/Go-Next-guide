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
    // The usual damage of a weapon before upgrades. Cards show only what comes on top of it.
    private const double BaseDamage = 10;

    public static IReadOnlyList<UpgradeLine> Read(string text) => Line().Matches(text).Select(m => new UpgradeLine(Long(m.Groups["label"].Value.Trim()),
        Number(m.Groups["old"].Value), Number(m.Groups["new"].Value), m.Groups["unit"].Value == "%", m.Groups["old"].Value.StartsWith('+'))).ToList();

    /// <summary>The weapon's damage after the upgrade, divided by its damage before.</summary>
    public static double Factor(IEnumerable<UpgradeLine> lines, DamageModel model, HeldWeapon? weapon = null)
    {
        var all = lines.ToList();
        // The card shows what the weapon has now, but only for what it changes.
        (double Old, double New) Crit(string label, double now) => all.FirstOrDefault(l => l.Label == label) is { } l ? (l.Old / 100, l.New / 100) : (now, now);
        var (chance, damage) = (Crit("Crit Chance", weapon?.CritChance ?? 0), Crit("Crit Damage", weapon?.CritDamage ?? 0));
        // Crit chance and crit damage multiply each other, so they count together.
        var factor = model.CritOf(chance.New, damage.New) / model.CritOf(chance.Old, damage.Old);
        foreach (var line in all)
        {
            var ratio = line.Old > 0 && line.New > 0 ? line.New / line.Old : 1;
            factor *= line.Label switch
            {
                "Crit Chance" or "Crit Damage" => 1,
                "Damage" => line.Added ? (BaseDamage + line.New) / (BaseDamage + line.Old) : ratio,
                "Attack Speed" => ratio,
                "Projectile Count" => Math.Pow((Math.Max(1, line.New) + model.ExtraProjectiles) / (Math.Max(1, line.Old) + model.ExtraProjectiles), 0.8),
                "Orbit Speed" or "Pulse Speed" or "Minion Speed" => Math.Pow(ratio, 0.7),
                "High Card" or "Roll Luck" => line.Old > 0 ? Math.Pow(ratio, 0.4) : 1.05,
                "Projectile Speed" => Math.Pow(ratio, 0.1),
                // Size, poison, duration, bounces: part of the damage, or more targets now and then.
                _ => line.Old > 0 ? Math.Pow(ratio, 0.3) : 1.05,
            };
        }
        return factor;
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
