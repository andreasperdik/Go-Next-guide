using System.Text.RegularExpressions;

namespace GoNextAdvisor.Core.Game;

public sealed record HeldWeapon(int Slot, string Type, string Name, int Level, int MaxLevel,
    double FlatDamage, double CritChance, double CritDamage, double AttackSpeed, int ExtraProjectiles)
{
    /// <summary>Damage this weapon did in this run, by the game's own count.</summary>
    public double Damage { get; init; }
}

/// <summary>A boss as its health bar on the screen shows it.</summary>
public sealed record BossBar(string Name, double Health, double MaxHealth, bool Super);

public sealed record HeldItem(string Name, int Tier, int Count);

/// <param name="Amounts">Stat key to amount, as the game stores them. Empty for cards without plain stats.</param>
public sealed record OfferedCard(string Name, string Description, int Tier, CardKind Kind, IReadOnlyDictionary<string, double> Amounts)
{
    /// <summary>Its place on the screen, from 1. That is also the key that picks it.</summary>
    public int Position { get; init; }
    /// <summary>A Glitched Cartridge made the card count twice.</summary>
    public bool Doubled { get; init; }
    /// <summary>In gold. Null if there is no price or it can't be read.</summary>
    public int? Price { get; init; }
    /// <summary>You hold as many as the game allows, so it refuses to give another.</summary>
    public bool AtLimit { get; init; }
    /// <summary>For a statue's pact: the stat keys that go up and down.</summary>
    public (string? Up, string? Down) Pact { get; init; }
}

public enum CardKind { Stat, Weapon, Armor, Passive, Item, Pact, HeldWeapon, Pair, Crafted }

/// <summary>Where the game asks for a choice.</summary>
public enum ChoiceKind { LevelUp, Merchant, Vault, Altar, Statue, Anvil, Chest, Mixer, PhoneBooth }

/// <summary>An item that the mixer can hand out.</summary>
/// <param name="Weight">Its chance compared with the others of its rarity.</param>
public sealed record MixResult(string Name, int Tier, double Weight);

/// <summary>An item that the phone booth can make.</summary>
/// <param name="Rank">0 for a base item, 1 for an intermediate one, 2 for a completed one.</param>
/// <param name="Costs">By resource, for the first copy.</param>
/// <param name="Parts">The ids of the items that it uses up.</param>
/// <param name="Stats">Stat key to amount.</param>
public sealed record BoothItem(string Id, string Name, int Rank, int Gold, IReadOnlyDictionary<string, int> Costs, IReadOnlyList<string> Parts, IReadOnlyDictionary<string, double> Stats)
{
    public const int Completed = 2;
    public int Owned { get; init; }
    /// <summary>The resource among its costs that only a boss drops, or null.</summary>
    public string? BossDrop { get; init; }
    /// <summary>What it also gives that isn't a stat here, in words.</summary>
    public IReadOnlyList<string> Extras { get; init; } = [];
    /// <summary>The passive that a completed item carries in this run, or null.</summary>
    public string? Passive { get; init; }
}

/// <summary>The open tab of the phone booth.</summary>
/// <param name="Resources">What the player holds, by resource.</param>
/// <param name="LeftBehind">The player has left this map, so its resources can't be gathered any more.</param>
public sealed record Booth(IReadOnlyList<BoothItem> Items, IReadOnlyDictionary<string, int> Resources, bool LeftBehind)
{
    /// <summary>The gold for a second world's items on this map. Null while the game doesn't offer that.</summary>
    public int? SecondWorld { get; init; }
}

/// <summary>What the player can choose from right now.</summary>
public sealed record Offer(IReadOnlyList<OfferedCard> Cards, int Rerolls, int Skips)
{
    public ChoiceKind Kind { get; init; }
    /// <summary>Null if it can't be read.</summary>
    public int? Banishes { get; init; }
    /// <summary>Every card can be taken, one after the other: every fifth level with Planetary Alignment.</summary>
    public bool TakeAll { get; init; }
    /// <summary>The game also shows a face-down card. What it hides is not read.</summary>
    public bool HasMysteryCard { get; init; }
    /// <summary>How often the mixer can still be used.</summary>
    public int Uses { get; init; }
    /// <summary>What the mixer can hand out, of every rarity.</summary>
    public IReadOnlyList<MixResult> Results { get; init; } = [];
    public Booth? Booth { get; init; }
}

/// <summary>Everything the player has at one moment.</summary>
public sealed record Snapshot(
    int RunId, int MapNumber, int Kills, string? Character, int Level, int Gold, int Health, int MaxHealth,
    IReadOnlyDictionary<string, double> Stats,
    IReadOnlyList<HeldWeapon> Weapons,
    IReadOnlyList<HeldItem> Items,
    Offer? Offer,
    string? NotSoloReason)
{
    /// <summary>A ranked solo run. The advice stays on, with a warning.</summary>
    public bool Ranked { get; init; }
    /// <summary>How many weapons this run can hold, where the player's own setting doesn't count. Otherwise null.</summary>
    public int? WeaponSlots { get; init; }
    /// <summary>How full the items are that grow up to a limit, by name: 1 for one full copy, 2 for two. Empty for others.</summary>
    public IReadOnlyDictionary<string, double> Grown { get; init; } = new Dictionary<string, double>();
    /// <summary>The powerups that raise a stat for some seconds right now. <see cref="Stats"/> leaves them out, and <see cref="Shown"/> has them.</summary>
    public IReadOnlyList<string> Boosts { get; init; } = [];
    /// <summary>What the game's own stats page shows, where it differs from <see cref="Stats"/>.</summary>
    public IReadOnlyDictionary<string, double> Shown { get; init; } = new Dictionary<string, double>();
    /// <summary>What the clock of this map shows. Null if it can't be read.</summary>
    public double? MapSeconds { get; init; }
    /// <summary>The boss skulls of this map, as the game's list of goals counts them. Null if it can't be read or isn't counted yet.</summary>
    public (int Used, int Total)? BossSkulls { get; init; }
    /// <summary>The street lamps of this map, counted the same way.</summary>
    public (int Used, int Total)? StreetLamps { get; init; }
    /// <summary>Bosses that the skulls used on this map add to each wave. Null if it can't be read.</summary>
    public int? BonusBosses { get; init; }
    /// <summary>The difficulty that counts for monster health: 0.08 for +8%. Null if it can't be read.</summary>
    public double? Difficulty { get; init; }
    /// <summary>All damage dealt in this run. Null if it can't be read.</summary>
    public double? TotalDamage { get; init; }
    /// <summary>The bosses with a health bar right now. Null if they can't be read.</summary>
    public IReadOnlyList<BossBar>? Bosses { get; init; }
}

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
