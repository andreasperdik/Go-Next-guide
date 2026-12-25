using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace GoNextAdvisor.Core.Game;

/// <summary>Read-only view of a 64-bit DLL on disk, addressed the way the code inside it sees memory.</summary>
internal sealed class PeImage
{
    internal sealed record Section(string Name, uint Rva, uint RawOffset, uint RawSize);

    private readonly byte[] _file;
    private readonly uint _exportRva;

    public ulong ImageBase { get; }
    public IReadOnlyList<Section> Sections { get; }

    public PeImage(byte[] file)
    {
        _file = file;
        if (file.Length < 0x100 || U16(0) != 0x5A4D) throw new InvalidDataException("GameAssembly.dll has no MZ header");
        var pe = (int)U32(0x3C);
        if (U32(pe) != 0x4550 || U16(pe + 4) != 0x8664 || U16(pe + 24) != 0x20B)
            throw new InvalidDataException("GameAssembly.dll is not a 64-bit x64 DLL");

        ImageBase = U64(pe + 24 + 24);
        _exportRva = U32(pe + 24 + 112);
        var table = pe + 24 + U16(pe + 20);
        var sections = new List<Section>();
        for (var i = 0; i < U16(pe + 6); i++)
        {
            var o = table + i * 40;
            var name = Encoding.ASCII.GetString(file, o, 8).TrimEnd('\0');
            sections.Add(new Section(name, U32(o + 12), U32(o + 20), U32(o + 16)));
        }
        Sections = sections;
    }

    public ushort U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(_file.AsSpan(offset));
    public uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(_file.AsSpan(offset));
    public ulong U64(int offset) => BinaryPrimitives.ReadUInt64LittleEndian(_file.AsSpan(offset));

    /// <summary>File position of an address inside the loaded DLL.</summary>
    public int Offset(ulong address)
    {
        var rva = address - ImageBase;
        foreach (var s in Sections)
            if (rva >= s.Rva && rva < (ulong)s.Rva + s.RawSize) return (int)(rva - s.Rva + s.RawOffset);
        throw new InvalidDataException($"0x{address:X} is not in GameAssembly.dll");
    }

    public ulong Pointer(ulong address) => U64(Offset(address));
    public int Int32(ulong address) => (int)U32(Offset(address));
    public ReadOnlySpan<byte> Bytes(ulong address, int count) => _file.AsSpan(Offset(address), count);

    /// <summary>The section as 8-byte values. Pointers and class slots are always 8-byte aligned.</summary>
    public ReadOnlySpan<ulong> Words(Section s) =>
        MemoryMarshal.Cast<byte, ulong>(_file.AsSpan((int)s.RawOffset, (int)s.RawSize & ~7));

    public Dictionary<string, ulong> Exports()
    {
        if (_exportRva == 0) throw new InvalidDataException("GameAssembly.dll exports nothing");
        var directory = Offset(ImageBase + _exportRva);
        var names = Offset(ImageBase + U32(directory + 32));
        var functions = Offset(ImageBase + U32(directory + 28));
        var ordinals = Offset(ImageBase + U32(directory + 36));
        var found = new Dictionary<string, ulong>();
        for (var i = 0; i < U32(directory + 24); i++)
        {
            var at = Offset(ImageBase + U32(names + i * 4));
            var end = Array.IndexOf(_file, (byte)0, at);
            found[Encoding.ASCII.GetString(_file, at, end - at)] = ImageBase + U32(functions + U16(ordinals + i * 2) * 4);
        }
        return found;
    }
}
