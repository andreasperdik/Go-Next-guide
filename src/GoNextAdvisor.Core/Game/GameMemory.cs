using System.Runtime.InteropServices;
using System.Text;

namespace GoNextAdvisor.Core.Game;

/// <summary>Where bytes come from: the real game, or a stand-in during tests. There is no way to write.</summary>
public interface IMemorySource
{
    bool TryRead(ulong address, Span<byte> buffer);
}

/// <summary>A value could not be read or made no sense. The reader then shows nothing instead of a guess.</summary>
public sealed class UnreadableException(string message) : Exception(message);

/// <summary>Reads the game's objects. The offsets are checked per build by <see cref="LayoutExtractor"/>.</summary>
public sealed class GameMemory(IMemorySource source)
{
    internal const byte ClassName = 0x10, ClassNamespace = 0x18;
    internal const byte StringLength = 0x10, StringText = 0x14;
    internal const byte ArrayLength = 0x18, ArrayItems = 0x20;
    // List<T>: the item array, then the size, then a counter that goes up with every change.
    private const int ListItems = 0x10, ListSize = 0x18, ListVersion = 0x1C;

    public T Read<T>(ulong address) where T : unmanaged
    {
        T value = default;
        ReadBytes(address, MemoryMarshal.AsBytes(new Span<T>(ref value)));
        return value;
    }

    public ulong Pointer(ulong address)
    {
        var value = Read<ulong>(address);
        // Objects are 8-byte aligned and live in the lower half of the address space.
        if ((value & 7) != 0 || value >= 0x0000_8000_0000_0000) throw new UnreadableException("found a value that is not an address");
        return value;
    }

    public bool Bool(ulong address) => Read<byte>(address) switch
    {
        0 => false,
        1 => true,
        var other => throw new UnreadableException($"found {other} where a yes/no value should be"),
    };

    public float Float(ulong address)
    {
        var value = Read<float>(address);
        return float.IsFinite(value) ? value : throw new UnreadableException("found a value that is not a number");
    }

    /// <summary>Text of a game string. Null if the pointer is null.</summary>
    public string? Text(ulong text)
    {
        if (text == 0) return null;
        var length = Read<int>(text + StringLength);
        if (length is < 0 or > 8192) throw new UnreadableException("found a text with an impossible length");
        if (length == 0) return "";
        var bytes = new byte[length * 2];
        ReadBytes(text + StringText, bytes);
        return Encoding.Unicode.GetString(bytes);
    }

    public ulong[] ObjectArray(ulong array, int limit)
    {
        var length = Read<ulong>(array + ArrayLength);
        if (length > (ulong)limit) throw new UnreadableException("found a list with an impossible length");
        return Items<ulong>(array, (int)length);
    }

    public int[] IntArray(ulong array, int limit)
    {
        var length = Read<ulong>(array + ArrayLength);
        if (length > (ulong)limit) throw new UnreadableException("found a list with an impossible length");
        return Items<int>(array, (int)length);
    }

    public float[] FloatArray(ulong array, int limit)
    {
        var length = Read<ulong>(array + ArrayLength);
        if (length > (ulong)limit) throw new UnreadableException("found a list with an impossible length");
        return Items<float>(array, (int)length);
    }

    public bool[] BoolArray(ulong array, int limit)
    {
        var length = Read<ulong>(array + ArrayLength);
        if (length > (ulong)limit) throw new UnreadableException("found a list with an impossible length");
        return Items<byte>(array, (int)length).Select(b => b <= 1 ? b == 1 : throw new UnreadableException($"found {b} where a yes/no value should be")).ToArray();
    }

    // HashSet<T>: the buckets, then the slots, then the count and how many slots were ever used.
    // A slot is a hash, the number of the next slot, and the value. A removed value has a negative hash.
    private const int SetSlots = 0x18, SetLast = 0x24;

    public IReadOnlyList<string> TextSet(ulong set, int limit) => SetValues(set, limit, 16, at => Text(Pointer(at + 8)) ?? "");
    public IReadOnlyList<int> IntSet(ulong set, int limit) => SetValues(set, limit, 12, at => Read<int>(at + 8));

    private List<T> SetValues<T>(ulong set, int limit, int slotSize, Func<ulong, T> value)
    {
        var used = Read<int>(set + SetLast);
        if (used < 0 || used > limit) throw new UnreadableException("found a set with an impossible size");
        var values = new List<T>();
        if (used == 0) return values;
        var slots = Pointer(set + SetSlots);
        if ((ulong)used > Read<ulong>(slots + ArrayLength)) throw new UnreadableException("found a set larger than its storage");
        for (var i = 0; i < used; i++)
        {
            var at = slots + ArrayItems + (ulong)(i * slotSize);
            if (Read<int>(at) >= 0) values.Add(value(at));
        }
        return values;
    }

    // Dictionary<TKey, TValue>: like a HashSet, but each entry is a hash, the number of the next entry, the key and the value.
    private const int MapEntries = 0x18, MapUsed = 0x20, MapEntrySize = 24;

    /// <summary>A Dictionary with texts as keys.</summary>
    /// <param name="value">Reads the value at an address.</param>
    public Dictionary<string, T> TextMap<T>(ulong map, int limit, Func<ulong, T> value)
    {
        var used = Read<int>(map + MapUsed);
        if (used < 0 || used > limit) throw new UnreadableException("found a table with an impossible size");
        var values = new Dictionary<string, T>();
        if (used == 0) return values;
        var entries = Pointer(map + MapEntries);
        if ((ulong)used > Read<ulong>(entries + ArrayLength)) throw new UnreadableException("found a table larger than its storage");
        for (var i = 0; i < used; i++)
        {
            var at = entries + ArrayItems + (ulong)(i * MapEntrySize);
            if (Read<int>(at) >= 0 && Text(Pointer(at + 8)) is { } key) values[key] = value(at + 16);
        }
        return values;
    }

    /// <summary>The keys of a Dictionary with numbers as keys and objects as values.</summary>
    public List<int> NumberKeys(ulong map, int limit)
    {
        var used = Read<int>(map + MapUsed);
        if (used < 0 || used > limit) throw new UnreadableException("found a table with an impossible size");
        if (used == 0) return [];
        var entries = Pointer(map + MapEntries);
        if ((ulong)used > Read<ulong>(entries + ArrayLength)) throw new UnreadableException("found a table larger than its storage");
        return Enumerable.Range(0, used).Select(i => entries + ArrayItems + (ulong)(i * MapEntrySize)).Where(at => Read<int>(at) >= 0).Select(at => Read<int>(at + 8)).ToList();
    }

    /// <summary>The objects in a List. Fails if the game changed the list during the read.</summary>
    public ulong[] ObjectList(ulong list, int limit) => ListValues(list, limit, Items<ulong>);

    /// <summary>The first number of each value in a List whose values stand in the list itself.</summary>
    public int[] FirstNumbers(ulong list, int limit, int valueSize) =>
        ListValues(list, limit, (array, size) => Enumerable.Range(0, size).Select(i => Read<int>(array + ArrayItems + (ulong)(i * valueSize))).ToArray());

    private T[] ListValues<T>(ulong list, int limit, Func<ulong, int, T[]> read)
    {
        var version = Read<int>(list + ListVersion);
        var size = Read<int>(list + ListSize);
        var array = Pointer(list + ListItems);
        if (size < 0 || size > limit) throw new UnreadableException("found a list with an impossible length");
        if (size > 0 && (ulong)size > Read<ulong>(array + ArrayLength)) throw new UnreadableException("found a list longer than its storage");
        var items = size == 0 ? [] : read(array, size);
        if (Read<int>(list + ListVersion) != version) throw new UnreadableException("the list changed while it was read");
        return items;
    }

    /// <summary>Name of the class an object belongs to.</summary>
    public string ClassNameOf(ulong instance) => ClassNameAt(Pointer(instance));

    public string ClassNameAt(ulong cls) => AsciiText(NamePointer(cls + ClassName));
    public string NamespaceAt(ulong cls) => AsciiText(NamePointer(cls + ClassNamespace));

    // Names in the metadata file are not aligned, so only the range is checked.
    private ulong NamePointer(ulong address)
    {
        var value = Read<ulong>(address);
        return value is > 0xFFFF and < 0x0000_8000_0000_0000 ? value : throw new UnreadableException("found a value that is not an address");
    }

    private string AsciiText(ulong address)
    {
        // Byte by byte, because a longer read could cross into memory that is not there.
        var text = new StringBuilder();
        while (text.Length < 128)
        {
            var b = Read<byte>(address + (ulong)text.Length);
            if (b == 0) return text.ToString();
            text.Append((char)b);
        }
        throw new UnreadableException("found a name that does not end");
    }

    private T[] Items<T>(ulong array, int count) where T : unmanaged
    {
        var items = new T[count];
        if (count > 0) ReadBytes(array + ArrayItems, MemoryMarshal.AsBytes(items.AsSpan()));
        return items;
    }

    private void ReadBytes(ulong address, Span<byte> buffer)
    {
        if (address < 0x10000 || !source.TryRead(address, buffer)) throw new UnreadableException($"memory at 0x{address:X} can't be read");
    }
}
