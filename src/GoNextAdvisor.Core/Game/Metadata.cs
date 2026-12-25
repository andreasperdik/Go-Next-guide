using System.Buffers.Binary;
using System.Text;

namespace GoNextAdvisor.Core.Game;

/// <summary>
/// The parts of global-metadata.dat (version 39) that name classes and fields.
/// The header is a list of (offset, size, count). Some record sizes depend on how many classes
/// there are, so they are checked instead of assumed.
/// </summary>
internal sealed class Metadata
{
    private const uint Magic = 0xFAB11BAF;
    private const int Strings = 2, FieldDefaults = 7, DefaultData = 8, Fields = 11, Types = 19;
    private const int FieldSize = 12, TypeSize = 82, DefaultSize = 12;

    internal readonly record struct TypeDef(int Index, string Namespace, string Name, int ByvalType, int ParentType, int FieldStart, int FieldCount);
    internal readonly record struct FieldDef(int Index, string Name, int Type);

    private readonly byte[] _data;
    private readonly Lazy<Dictionary<int, (int Type, int Offset)>> _defaults;

    public IReadOnlyList<TypeDef> TypeDefs { get; }

    public Metadata(byte[] data)
    {
        _data = data;
        if (data.Length < 400 || U32(0) != Magic) throw new InvalidDataException("global-metadata.dat is encrypted or damaged");
        if (U32(4) != 39) throw new InvalidDataException($"global-metadata.dat has version {U32(4)}; this app only knows version 39");
        Expect(Types, TypeSize);
        Expect(Fields, FieldSize);
        Expect(FieldDefaults, DefaultSize);

        var (start, _, count) = Section(Types);
        var types = new TypeDef[count];
        for (var i = 0; i < count; i++)
        {
            var o = start + i * TypeSize;
            types[i] = new TypeDef(i, Text(I32(o + 4)), Text(I32(o)), I32(o + 8), I32(o + 16), I32(o + 26), U16(o + 62));
        }
        TypeDefs = types;
        _defaults = new(ReadDefaults);
    }

    public IEnumerable<FieldDef> FieldsOf(TypeDef type)
    {
        var start = Section(Fields).Offset;
        for (var i = 0; i < type.FieldCount; i++)
        {
            var o = start + (type.FieldStart + i) * FieldSize;
            yield return new FieldDef(type.FieldStart + i, Text(I32(o)), I32(o + 4));
        }
    }

    /// <summary>Value of an int constant, such as an enum member. Null if the field has none.</summary>
    public int? IntConstant(int fieldIndex) =>
        _defaults.Value.TryGetValue(fieldIndex, out var d) && d.Offset >= 0 ? CompressedInt(Section(DefaultData).Offset + d.Offset) : null;

    private Dictionary<int, (int, int)> ReadDefaults()
    {
        var (start, _, count) = Section(FieldDefaults);
        var map = new Dictionary<int, (int, int)>(count);
        for (var i = 0; i < count; i++) map[I32(start + i * DefaultSize)] = (I32(start + i * DefaultSize + 4), I32(start + i * DefaultSize + 8));
        return map;
    }

    private int CompressedInt(int o)
    {
        uint b = _data[o];
        uint v;
        if (b < 0x80) v = b;
        else if ((b & 0xC0) == 0x80) v = (b & 0x3F) << 8 | _data[o + 1];
        else if ((b & 0xE0) == 0xC0) v = (b & 0x1F) << 24 | (uint)_data[o + 1] << 16 | (uint)_data[o + 2] << 8 | _data[o + 3];
        else if (b == 0xF0) v = U32(o + 1);
        else return b == 0xFE ? int.MaxValue : int.MinValue;
        return (v & 1) != 0 ? -(int)(v >> 1) - 1 : (int)(v >> 1);
    }

    private (int Offset, int Size, int Count) Section(int i) => (I32(8 + i * 12), I32(12 + i * 12), I32(16 + i * 12));

    private void Expect(int section, int recordSize)
    {
        var (_, size, count) = Section(section);
        if (count <= 0 || size != count * recordSize) throw new InvalidDataException("global-metadata.dat has an unexpected layout");
    }

    private string Text(int index)
    {
        var at = Section(Strings).Offset + index;
        var end = Array.IndexOf(_data, (byte)0, at);
        return Encoding.UTF8.GetString(_data, at, end - at);
    }

    private int I32(int o) => BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(o));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(o));
    private ushort U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(o));
}
