using System.Buffers.Binary;
using System.Text;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.Tests;

/// <summary>A stand-in for the game's memory, laid out the way the real game lays out its objects.</summary>
internal sealed class FakeGame : IMemorySource
{
    public const ulong Module = 0x7FF8_0000_0000;
    private const int StaticFieldsOffset = 0xB8;

    private readonly Dictionary<ulong, byte> _bytes = [];
    private readonly Dictionary<string, ulong> _classes = [];
    private readonly Dictionary<string, ulong> _itemDefs = [];
    private ulong _next = 0x2000_0000;

    public GameLayout Layout { get; }
    public Action<ulong>? OnRead { get; set; }

    public FakeGame()
    {
        ulong slot = 0x1000;
        var classes = LayoutExtractor.Wanted.Concat(LayoutExtractor.Optional).ToDictionary(w => w.Class, w =>
        {
            // The mixer reads more of an item than the rest does, so these fields come after the usual ones.
            var offset = w.Class.StartsWith("Drop.") ? 0x200 : 0x20;
            // These lie packed in a list, the way the real game has them.
            var step = w.Class == "PrestigeLine" ? 4 : 8;
            if (step == 4) offset = 0xC;
            var fields = w.Fields.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Split(':')).ToDictionary(
                f => f[0].TrimStart('@'), f => new FieldLayout(f[0].TrimStart('@'), f[1], w.Class == "Object" ? 0x10 : (offset += step), false));
            return new ClassLayout(w.Class, w.Namespace, slot += 8, fields);
        });
        Layout = new GameLayout(StaticFieldsOffset, classes, new Dictionary<int, string> { [21] = "Shotgun", [47] = "BloodCrescent" })
        {
            Names = new Dictionary<string, IReadOnlyDictionary<int, string>>
            {
                ["ResourceType"] = new Dictionary<int, string> { [0] = "Cloth", [1] = "Fang", [2] = "Bone", [3] = "Wood", [4] = "Iron", [21] = "Diamond", [30] = "Crown" },
                ["ArmorStatType"] = new Dictionary<int, string> { [4] = "Damage", [11] = "Regen", [2] = "MaxHp" },
                ["PrestigeSpecial"] = new Dictionary<int, string> { [1] = "MoveSpeed", [6] = "ProjectileCount", [7] = "MaxHpMult", [12] = "TotemChargeSpeed" },
                ["ArmorPassiveId"] = new Dictionary<int, string> { [11] = "TitanSlayer" },
            },
        };
        foreach (var cls in classes.Values) MarkUnused(cls.Name);
    }

    public GameReader Reader() => new(this, Module, Layout);

    public bool TryRead(ulong address, Span<byte> buffer)
    {
        OnRead?.Invoke(address);
        for (var i = 0; i < buffer.Length; i++)
        {
            if (!_bytes.TryGetValue(address + (ulong)i, out var b)) return false;
            buffer[i] = b;
        }
        return true;
    }

    public void MarkUnused(string cls)
    {
        _classes.Remove(cls);
        Write(Module + Layout.Classes[cls].Slot, 0x2000_0001UL);
    }

    public ulong Class(string name, string? realName = null)
    {
        if (_classes.TryGetValue(name, out var cls)) return cls;
        cls = Allocate(0x200);
        Write(cls + 0x10, Ascii(realName ?? name));
        Write(cls + 0x18, Ascii(Layout.Classes.TryGetValue(name, out var l) ? l.Namespace : ""));
        Write(cls + StaticFieldsOffset, Allocate(0x800));
        if (l is not null) Write(Module + l.Slot, cls);
        return _classes[name] = cls;
    }

    public ulong Static(string cls, string field)
    {
        var at = Class(cls) + StaticFieldsOffset;
        Span<byte> data = stackalloc byte[8];
        TryRead(at, data);
        return BinaryPrimitives.ReadUInt64LittleEndian(data) + (ulong)Layout.Classes[cls].Fields[field].Offset;
    }

    public ulong New(string cls)
    {
        var o = Allocate(0x800);
        Write(o, Class(cls));
        Write(o + 0x10, 1UL << 4);
        return o;
    }

    public void Set<T>(ulong instance, string cls, string field, T value) where T : unmanaged =>
        Write(instance + (ulong)Layout.Classes[cls].Fields[field].Offset, value);

    public ulong Text(string text)
    {
        var o = Allocate(0x20 + text.Length * 2);
        Write(o + 0x10, text.Length);
        var bytes = Encoding.Unicode.GetBytes(text);
        for (var i = 0; i < bytes.Length; i++) _bytes[o + 0x14 + (ulong)i] = bytes[i];
        return o;
    }

    public ulong Array(params ulong[] items)
    {
        var o = Allocate(0x20 + items.Length * 8);
        Write(o + 0x18, (ulong)items.Length);
        for (var i = 0; i < items.Length; i++) Write(o + 0x20 + (ulong)i * 8, items[i]);
        return o;
    }

    public ulong Floats(int length, params (int Index, float Value)[] values)
    {
        var o = Allocate(0x20 + length * 4);
        Write(o + 0x18, (ulong)length);
        foreach (var (index, value) in values) Write(o + 0x20 + (ulong)index * 4, value);
        return o;
    }

    public ulong List(params ulong[] items)
    {
        var o = Allocate(0x30);
        Write(o + 0x10, Array(items));
        Write(o + 0x18, items.Length);
        return o;
    }

    /// <summary>The list of powerups that are on. Its values stand in the list itself.</summary>
    public ulong Buffs(params int[] types)
    {
        var (list, array) = (Allocate(0x30), Allocate(0x20 + types.Length * 24));
        Write(array + 0x18, (ulong)types.Length);
        for (var i = 0; i < types.Length; i++) Write(array + 0x20 + (ulong)i * 24, types[i]);
        Write(list + 0x10, array);
        Write(list + 0x18, types.Length);
        return list;
    }

    /// <summary>A HashSet of texts. Every second slot is one that the game has freed.</summary>
    public ulong TextSet(params string[] values)
    {
        var slots = Allocate(0x20 + values.Length * 32);
        Write(slots + 0x18, (ulong)values.Length * 2);
        for (var i = 0; i < values.Length; i++)
        {
            Write(slots + 0x20 + (ulong)i * 32, 5);
            Write(slots + 0x28 + (ulong)i * 32, Text(values[i]));
            Write(slots + 0x30 + (ulong)i * 32, -1);
        }
        return Set(slots, values.Length * 2);
    }

    public ulong IntSet(params int[] values)
    {
        var slots = Allocate(0x20 + values.Length * 12);
        Write(slots + 0x18, (ulong)values.Length);
        for (var i = 0; i < values.Length; i++) Write(slots + 0x28 + (ulong)i * 12, values[i]);
        return Set(slots, values.Length);
    }

    private ulong Set(ulong slots, int used)
    {
        var o = Allocate(0x40);
        Write(o + 0x18, slots);
        Write(o + 0x24, used);
        return o;
    }

    public ulong Ints(params int[] values)
    {
        var o = Allocate(0x20 + values.Length * 4);
        Write(o + 0x18, (ulong)values.Length);
        for (var i = 0; i < values.Length; i++) Write(o + 0x20 + (ulong)i * 4, values[i]);
        return o;
    }

    /// <summary>A Dictionary with texts as keys. It starts with an entry that the game has freed.</summary>
    public ulong Table<T>(params (string Key, T Value)[] values) where T : unmanaged
    {
        var (table, entries) = (Allocate(0x50), Allocate(0x20 + (values.Length + 1) * 24));
        Write(entries + 0x18, (ulong)values.Length + 1);
        Write(entries + 0x20, -1);
        for (var i = 0; i < values.Length; i++)
        {
            var at = entries + 0x20 + (ulong)(i + 1) * 24;
            Write(at, 5);
            Write(at + 8, Text(values[i].Key));
            Write(at + 16, values[i].Value);
        }
        Write(table + 0x18, entries);
        Write(table + 0x20, values.Length + 1);
        return table;
    }

    /// <summary>A Dictionary with these numbers as keys.</summary>
    public ulong NumberTable(params int[] keys)
    {
        var (table, entries) = (Allocate(0x50), Allocate(0x20 + keys.Length * 24));
        Write(entries + 0x18, (ulong)keys.Length);
        for (var i = 0; i < keys.Length; i++) Write(entries + 0x20 + (ulong)i * 24 + 8, keys[i]);
        Write(table + 0x18, entries);
        Write(table + 0x20, keys.Length);
        return table;
    }

    /// <summary>An item of the phone booth. Each line is a stat, a special bonus or 0, and an amount.</summary>
    public ulong Crafted(string id, string name, int rank, int gold, int[] costs, ulong[] parts, params (int Stat, int Special, float Amount)[] lines)
    {
        var item = New("ForgeItem");
        Set(item, "ForgeItem", "Id", Text(id));
        Set(item, "ForgeItem", "Name", Text(name));
        Set(item, "ForgeItem", "Tier", rank);
        Set(item, "ForgeItem", "Gold", gold);
        Set(item, "ForgeItem", "RoleCost", Ints(costs));
        Set(item, "ForgeItem", "Children", Array(parts));
        var array = Allocate(0x20 + lines.Length * 12);
        Write(array + 0x18, (ulong)lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            Write(array + 0x20 + (ulong)i * 12, lines[i].Stat);
            Write(array + 0x24 + (ulong)i * 12, lines[i].Special);
            Write(array + 0x28 + (ulong)i * 12, lines[i].Amount);
        }
        Set(item, "ForgeItem", "Lines", array);
        return item;
    }

    public ulong Bools(params bool[] values)
    {
        var o = Allocate(0x20 + values.Length);
        Write(o + 0x18, (ulong)values.Length);
        for (var i = 0; i < values.Length; i++) Write(o + 0x20 + (ulong)i, values[i]);
        return o;
    }

    /// <summary>Opens a window of the game, which its class then points to.</summary>
    public ulong Show(string cls)
    {
        var ui = New(cls);
        Write(Static(cls, "Instance"), ui);
        return ui;
    }

    public ulong Variant(string id, int baseType, string name, string description, string hero = "")
    {
        var v = New("Variant");
        Set(v, "Variant", "Id", Text(id));
        Set(v, "Variant", "Base", baseType);
        Set(v, "Variant", "Name", Text(name));
        Set(v, "Variant", "Description", Text(description));
        Set(v, "Variant", "Hero", Text(hero));
        return v;
    }

    /// <summary>A merchant or vault with these items.</summary>
    public ulong OpenShop(string window, (string Item, int Price, bool Sold)[] stock)
    {
        var (ui, vendor) = (Show(window), New("VendorNPC"));
        Set(vendor, "VendorNPC", "inventory", Array(stock.Select(s => Item(s.Item)).ToArray()));
        Set(vendor, "VendorNPC", "sold", Bools(stock.Select(s => s.Sold).ToArray()));
        Set(ui, window, "activeVendor", vendor);
        if (window != "VendorShopUI") return vendor;
        Set(ui, window, "slots", Array(stock.Select(s =>
        {
            var slot = New("Slot");
            Set(slot, "Slot", "priceValue", s.Price);
            return slot;
        }).ToArray()));
        return vendor;
    }

    public ulong Item(string name, int tier = 0)
    {
        if (_itemDefs.TryGetValue(name, out var item)) return item;
        item = New("ItemDef");
        Set(item, "ItemDef", "Name", Text(name));
        Set(item, "ItemDef", "Description", Text("<color=#FFD700>text</color> of " + name));
        Set(item, "ItemDef", "Tier", tier);
        return _itemDefs[name] = item;
    }

    public ulong Weapon(int type, string name, int level)
    {
        var w = New("WeaponBase");
        Set(w, "WeaponBase", "Type", type);
        Set(w, "WeaponBase", "DisplayName", Text(name));
        Set(w, "WeaponBase", "Level", level);
        return w;
    }

    public ulong Card(string name, string description, int tier, string? flag = null, int bits = 0, params (int, float)[] amounts)
    {
        var c = New("PowerUp");
        Set(c, "PowerUp", "Name", Text(name));
        Set(c, "PowerUp", "Description", Text(description));
        Set(c, "PowerUp", "Tier", tier);
        if (flag is not null) Set(c, "PowerUp", flag, true);
        Set(c, "PowerUp", "AutoPickStats", bits);
        if (bits != 0) Set(c, "PowerUp", "AutoPickAmounts", Floats(30, amounts));
        return c;
    }

    /// <summary>Loads a solo run with one weapon and no items.</summary>
    public void StartRun(string character = "Verdicta")
    {
        Write(Static("MainMenuScreen", "s_inMenu"), false);
        foreach (var cls in new[] { "RunSession", "CharacterPerks", "RankedMode", "CoopRunMode", "ArcadeMode", "NetworkServer", "NetworkClient" }) Class(cls);
        Write(Static("CharacterSelection", "RunBody"), Text(character));
        foreach (var cls in new[] { "PlayerStats", "PlayerLevel", "PlayerGold", "PlayerHealth", "ItemInventory", "WeaponManager" })
            Write(Static(cls, "Instance"), New(cls));
        SetStat("luckMult", 1);
        SetStat("damageMult", 1);
        SetStat("damageReductionMult", 1);
        SetStat("maxHealthMult", 1);
        SetStat("runDamageMult", 1);
        SetStat("unhingedDamageMult", 1);
        SetSlots(Weapon(21, "Shotgun", 1), 0, 0, 0);
        SetItems();
    }

    public ulong InstanceOf(string cls)
    {
        Span<byte> data = stackalloc byte[8];
        TryRead(Static(cls, "Instance"), data);
        return BinaryPrimitives.ReadUInt64LittleEndian(data);
    }

    public void SetStat(string field, float value) => Set(InstanceOf("PlayerStats"), "PlayerStats", field, value);
    public void SetSlots(params ulong[] slots) => Set(InstanceOf("WeaponManager"), "WeaponManager", "slots", Array(slots));

    private int _version;
    public void SetItems(params string[] copies)
    {
        var inventory = InstanceOf("ItemInventory");
        Set(inventory, "ItemInventory", "Owned", List(copies.Select(c => Item(c)).ToArray()));
        Set(inventory, "ItemInventory", "_ownedVersion", ++_version);
    }

    public void ShowCards(params ulong[] cards)
    {
        var ui = New("LevelUpUI");
        Write(Static("LevelUpUI", "Instance"), ui);
        Set(ui, "LevelUpUI", "currentPicks", List(cards));
        Set(ui, "LevelUpUI", "rerollCharges", 2);
        Write(Static("LevelUpUI", "IsShowing"), true);
    }

    public void Write<T>(ulong address, T value) where T : unmanaged
    {
        Span<byte> bytes = stackalloc byte[System.Runtime.CompilerServices.Unsafe.SizeOf<T>()];
        System.Runtime.InteropServices.MemoryMarshal.Write(bytes, in value);
        for (var i = 0; i < bytes.Length; i++) _bytes[address + (ulong)i] = bytes[i];
    }

    private ulong Allocate(int size)
    {
        var at = _next;
        _next += (ulong)(size + 15 & ~7);
        for (var i = 0; i < size; i++) _bytes[at + (ulong)i] = 0;
        return at;
    }

    private ulong Ascii(string text)
    {
        // Real class names are not aligned, so neither are these.
        var at = Allocate(text.Length + 2) + 1;
        for (var i = 0; i < text.Length; i++) _bytes[at + (ulong)i] = (byte)text[i];
        return at;
    }
}
