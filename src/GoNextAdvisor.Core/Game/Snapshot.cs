using System.Text.RegularExpressions;

namespace GoNextAdvisor.Core.Game;

public sealed record HeldWeapon(int Slot, string Type, string Name, int Level, int MaxLevel,
    double FlatDamage, double CritChance, double CritDamage, double AttackSpeed, int ExtraProjectiles);

public sealed record HeldItem(string Name, int Tier, int Count);

/// <param name="Amounts">Stat key to amount, as the game stores them. Empty for cards without plain stats.</param>
public sealed record OfferedCard(string Name, string Description, int Tier, CardKind Kind, IReadOnlyDictionary<string, double> Amounts);

public enum CardKind { Stat, Weapon, Armor, Passive }

public sealed record Offer(IReadOnlyList<OfferedCard> Cards, int Rerolls, int Skips);

/// <summary>Everything the player has at one moment.</summary>
public sealed record Snapshot(
    int RunId, int MapNumber, int Kills, string? Character, int Level, int Gold, int Health, int MaxHealth,
    IReadOnlyDictionary<string, double> Stats,
    IReadOnlyList<HeldWeapon> Weapons,
    IReadOnlyList<HeldItem> Items,
    Offer? Offer,
    string? NotSoloReason);

public static partial class GameText
{
    /// <summary>Removes the game's formatting marks, such as &lt;color=#FFD700&gt;.</summary>
    public static string Plain(string? text) => text is null ? "" : Tags().Replace(text, "").Trim();

    [GeneratedRegex("</?[a-zA-Z][^<>]*>")]
    private static partial Regex Tags();
}

public static class Tiers
{
    public static readonly string[] Items = ["Common", "Uncommon", "Rare", "Legendary", "Cosmic", "Extreme", "Divine", "Darkness", "God", "Galaxy"];
    public static readonly string[] Colours = ["#4DD94D", "#408CFF", "#D959F2", "#FFD91A", "#4FF0E0", "#FF291A", "#FFF2B8", "#D485FF", "#DBE8FF", "#ED6BFF"];

    // The game numbers card rarities differently from item rarities: 0 is "none" and 4 is unused.
    public static int FromCard(int bookTier) => bookTier switch { >= 1 and <= 3 => bookTier - 1, >= 5 and <= 11 => bookTier - 2, _ => 0 };
}
