namespace GoNextAdvisor.Core.Game;

public enum ReadState { NoRun, Run, NotReady }

/// <param name="Message">Why there is no snapshot, in words for the player.</param>
public sealed record ReadResult(ReadState State, Snapshot? Snapshot, string Message);

public sealed record CatalogItem(string Name, int Tier, string Description, int MaxCopies);
public sealed record CatalogWeapon(string Type, string Name, string Description);
public sealed record Catalog(IReadOnlyList<CatalogItem> Items, IReadOnlyList<CatalogWeapon> Weapons);

/// <summary>Turns the game's memory into a <see cref="Snapshot"/>. Finds every object again on each read.</summary>
public sealed class GameReader(IMemorySource source, ulong gameAssembly, GameLayout layout)
{
    private const int BaseMaxLevel = 50;
    private const int MaxItems = 5000;

    private readonly GameMemory _memory = new(source);
    private readonly Dictionary<string, ulong> _classes = [];
    private (ulong Inventory, int Version, IReadOnlyList<HeldItem> Items)? _items;

    /// <summary>Reads the current build. A failed check gives <see cref="ReadState.NotReady"/>, never a partial build.</summary>
    public ReadResult Read()
    {
        try
        {
            if (Bool("MainMenuScreen", "s_inMenu")) return NoRun();
            var stats = Instance("PlayerStats");
            return stats == 0 ? NoRun() : new ReadResult(ReadState.Run, ReadRun(stats), "Run loaded");
        }
        catch (NotReadyException e)
        {
            // PlayerStats is first used when a run loads, so an unused class simply means no run yet.
            return new ReadResult(ReadState.NoRun, null, $"No run loaded ({e.Message})");
        }
        catch (UnreadableException e)
        {
            return new ReadResult(ReadState.NotReady, null, $"Can't read the build right now: {e.Message}");
        }
    }

    /// <summary>All items and weapons the game knows, with their texts. Null until the game has built its lists.</summary>
    public Catalog? ReadCatalog()
    {
        try
        {
            var items = _memory.ObjectList(_memory.Pointer(Static("ItemCatalog", "All")), 1000).Select(i => new CatalogItem(
                RequiredText(i, "ItemDef", "Name"), Int(i, "ItemDef", "Tier"), GameText.Plain(Text(i, "ItemDef", "Description")), Int(i, "ItemDef", "MaxDropCopies"))).ToList();
            var weapons = _memory.ObjectList(_memory.Pointer(Static("PowerUpCatalog", "Weapons")), 500).Select(w => new CatalogWeapon(
                WeaponType(Int(w, "WeaponDef", "Type")), RequiredText(w, "WeaponDef", "Name"), GameText.Plain(Text(w, "WeaponDef", "Description")))).ToList();
            return items.Count == 0 || weapons.Count == 0 ? null : new Catalog(items, weapons);
        }
        catch (Exception e) when (e is UnreadableException or NotReadyException) { return null; }
    }

    private ReadResult NoRun()
    {
        _items = null;
        return new ReadResult(ReadState.NoRun, null, "No run loaded");
    }

    private Snapshot ReadRun(ulong stats)
    {
        var level = Instance("PlayerLevel");
        var gold = Instance("PlayerGold");
        var health = Instance("PlayerHealth");
        if (level == 0 || gold == 0 || health == 0) throw new UnreadableException("the run is still loading");

        var values = Stats.All.ToDictionary(s => s.Key, s => (double)_memory.Float(stats + Field("PlayerStats", s.Field)));
        values["luck"] *= _memory.Float(stats + Field("PlayerStats", "luckMult"));

        return new Snapshot(
            _memory.Read<int>(Static("RunSession", "RunId")),
            _memory.Read<int>(Static("RunSession", "MapDepth")) + 1,
            _memory.Read<int>(Static("RunSession", "Kills")),
            Character(),
            Int(level, "PlayerLevel", "level"), Int(gold, "PlayerGold", "Gold"),
            Int(health, "PlayerHealth", "currentHealth"), Int(health, "PlayerHealth", "maxHealth"),
            values, Weapons(), Items(), Offer(), NotSolo());
    }

    // RunBody is the body the run uses. Selected is the menu choice, for the moments when RunBody is empty.
    private string? Character()
    {
        var run = _memory.Text(_memory.Pointer(Static("CharacterSelection", "RunBody")));
        if (!string.IsNullOrEmpty(run)) return run;
        var selected = _memory.Text(_memory.Pointer(Static("CharacterSelection", "Selected")));
        return string.IsNullOrEmpty(selected) ? null : selected;
    }

    private List<HeldWeapon> Weapons()
    {
        var manager = Instance("WeaponManager");
        if (manager == 0) throw new UnreadableException("the run is still loading");
        var slots = _memory.ObjectArray(_memory.Pointer(manager + Field("WeaponManager", "slots")), 16);
        var characterBonus = _memory.Read<int>(Static("CharacterPerks", "s_weaponLevelBonus"));

        var weapons = new List<HeldWeapon>();
        for (var i = 0; i < slots.Length; i++)
        {
            var w = slots[i];
            if (w == 0 || IsDestroyed(w)) continue;
            var type = WeaponType(Int(w, "WeaponBase", "Type"));
            var name = GameText.Plain(Text(w, "WeaponBase", "DisplayName"));
            var level = Int(w, "WeaponBase", "Level");
            if (level is < 0 or > 100_000) throw new UnreadableException("found a weapon with an impossible level");
            weapons.Add(new HeldWeapon(i + 1, type, name == "" ? type : name, level,
                BaseMaxLevel + Int(w, "WeaponBase", "ForgeMaxLevelBonus") + characterBonus,
                Float(w, "FlatDamage"), Float(w, "CritChance"), Float(w, "CritDamageMult"), Float(w, "AttackSpeedMult"),
                Int(w, "WeaponBase", "ExtraProjectiles")));
        }
        return weapons;
    }

    private IReadOnlyList<HeldItem> Items()
    {
        var inventory = Instance("ItemInventory");
        if (inventory == 0) throw new UnreadableException("the run is still loading");
        var version = Int(inventory, "ItemInventory", "_ownedVersion");
        var list = _memory.Pointer(inventory + Field("ItemInventory", "Owned"));
        if (list == 0) return [];
        // The size is compared as well, in case the game changes the list before it raises the version.
        var owned = _memory.ObjectList(list, MaxItems);
        if (_items is { } known && known.Inventory == inventory && known.Version == version && known.Items.Sum(i => i.Count) == owned.Length)
            return known.Items;

        // The list has one entry per copy, in the order they were picked up.
        var items = owned.GroupBy(i => i)
            .Select(g => (Name: RequiredText(g.Key, "ItemDef", "Name"), Tier: Int(g.Key, "ItemDef", "Tier"), Count: g.Count()))
            .GroupBy(i => i.Name)
            .Select(g => new HeldItem(g.Key, g.First().Tier, g.Sum(i => i.Count)))
            .ToList();
        if (items.Any(i => i.Tier < 0 || i.Tier >= Tiers.Items.Length)) throw new UnreadableException("found an item with an unknown rarity");
        if (Int(inventory, "ItemInventory", "_ownedVersion") != version) throw new UnreadableException("the items changed while they were read");
        _items = (inventory, version, items);
        return items;
    }

    private Offer? Offer()
    {
        // This class is first used at the first level-up.
        if (!TryClass("LevelUpUI", out _) || !Bool("LevelUpUI", "IsShowing")) return null;
        var ui = Instance("LevelUpUI");
        if (ui == 0) return null;
        // The mystery card is hidden by the game on purpose, so it is not read here.
        var picks = _memory.Pointer(ui + Field("LevelUpUI", "currentPicks"));
        if (picks == 0) return null;
        var cards = _memory.ObjectList(picks, 16).Where(c => c != 0).Select(Card).ToList();
        if (!Bool("LevelUpUI", "IsShowing") || cards.Count == 0) return null;
        return new Offer(cards, Int(ui, "LevelUpUI", "rerollCharges"), Int(ui, "LevelUpUI", "skipCharges"));
    }

    private OfferedCard Card(ulong card)
    {
        bool Flag(string name) => _memory.Bool(card + Field("PowerUp", name));
        var kind = Flag("IsWeapon") ? CardKind.Weapon : Flag("IsArmor") ? CardKind.Armor : Flag("IsPassive") ? CardKind.Passive : CardKind.Stat;

        var amounts = new Dictionary<string, double>();
        var array = _memory.Pointer(card + Field("PowerUp", "AutoPickAmounts"));
        // On weapon cards the same numbers describe the weapon, not the player.
        if (kind != CardKind.Weapon && array != 0)
        {
            var bits = Int(card, "PowerUp", "AutoPickStats");
            var values = _memory.FloatArray(array, 64);
            foreach (var stat in Stats.All)
                if ((bits >> stat.CardIndex & 1) != 0 && stat.CardIndex < values.Length && float.IsFinite(values[stat.CardIndex]))
                    amounts[stat.Key] = values[stat.CardIndex];
        }
        return new OfferedCard(GameText.Plain(RequiredText(card, "PowerUp", "Name")), GameText.Plain(Text(card, "PowerUp", "Description")),
            Tiers.FromCard(Int(card, "PowerUp", "Tier")), kind, amounts);
    }

    /// <summary>
    /// The advisor is for solo runs. Returns why this run doesn't count as one, or null if it is solo.
    /// Anything that can't be read counts as "not solo".
    /// </summary>
    private string? NotSolo()
    {
        try
        {
            if (Bool("RankedMode", "Active")) return "this is a ranked run";
            if (Bool("RankedMode", "Coop") || Bool("RankedMode", "Duel")) return "this is a ranked co-op run or a duel";
            if (_memory.Read<int>(Static("CoopRunMode", "Mode")) is not (0 or 1)) return "this is a co-op or versus mode";
            if (_memory.Read<int>(Static("ArcadeMode", "Current")) != 0) return "this is an arcade mode";
            if (Bool("NetworkServer", "active")) return "the game is hosting other players";
            if (_memory.Read<int>(Static("NetworkClient", "connectState")) is not (0 or 4)) return "the game is connected to other players";
            return null;
        }
        catch (Exception e) when (e is NotReadyException or UnreadableException)
        {
            return $"the advisor can't tell if this is a solo run ({e.Message})";
        }
    }

    private string WeaponType(int type) => layout.WeaponTypes.GetValueOrDefault(type) ?? throw new UnreadableException($"found unknown weapon type {type}");

    /// <summary>The object behind a class's Instance. 0 if there is none, or if the game has destroyed it.</summary>
    private ulong Instance(string cls)
    {
        var instance = _memory.Pointer(Static(cls, "Instance"));
        if (instance == 0 || IsDestroyed(instance)) return 0;
        if (_memory.ClassNameOf(instance) != cls) throw new UnreadableException($"{cls} points to something else");
        return instance;
    }

    // Unity keeps the object but clears this pointer.
    private bool IsDestroyed(ulong instance) => _memory.Read<ulong>(instance + Field("Object", "m_CachedPtr")) == 0;

    private ulong Field(string cls, string name) => (ulong)layout.Classes[cls].Fields[name].Offset;
    private int Int(ulong instance, string cls, string name) => _memory.Read<int>(instance + Field(cls, name));
    private float Float(ulong weapon, string name) => _memory.Float(weapon + Field("WeaponBase", name));
    private string? Text(ulong instance, string cls, string name) => _memory.Text(_memory.Pointer(instance + Field(cls, name)));
    private bool Bool(string cls, string name) => _memory.Bool(Static(cls, name));

    private string RequiredText(ulong instance, string cls, string name) =>
        Text(instance, cls, name) is { Length: > 0 } text ? text : throw new UnreadableException($"{cls} has no {name.ToLowerInvariant()}");

    /// <summary>Address of a static field.</summary>
    private ulong Static(string cls, string name)
    {
        var data = _memory.Pointer(Class(cls) + (ulong)layout.StaticFieldsOffset);
        return data != 0 ? data + Field(cls, name) : throw new NotReadyException($"the game has not used {cls} yet");
    }

    private ulong Class(string name) => TryClass(name, out var cls) ? cls : throw new NotReadyException($"the game has not used {name} yet");

    private bool TryClass(string name, out ulong cls)
    {
        if (_classes.TryGetValue(name, out cls)) return true;
        var wanted = layout.Classes[name];
        var value = _memory.Read<ulong>(gameAssembly + wanted.Slot);
        // An odd number is the class's number, not its address: the game has not needed the class yet.
        if (value == 0 || (value & 1) != 0) return false;
        if (_memory.ClassNameAt(value) != name || _memory.NamespaceAt(value) != wanted.Namespace)
            throw new UnreadableException($"the place for {name} holds something else");
        _classes[name] = cls = value;
        return true;
    }

    private sealed class NotReadyException(string message) : Exception(message);
}
