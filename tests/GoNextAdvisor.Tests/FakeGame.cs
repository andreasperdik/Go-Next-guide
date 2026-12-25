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
        var classes = LayoutExtractor.Wanted.ToDictionary(w => w.Class, w =>
        {
            var offset = 0x20;
            var fields = w.Fields.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Split(':')).ToDictionary(
                f => f[0].TrimStart('@'), f => new FieldLayout(f[0].TrimStart('@'), f[1], w.Class == "Object" ? 0x10 : (offset += 8), false));
            return new ClassLayout(w.Class, w.Namespace, slot += 8, fields);
        });
        Layout = new GameLayout(StaticFieldsOffset, classes, new Dictionary<int, string> { [21] = "Shotgun", [47] = "BloodCrescent" });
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
