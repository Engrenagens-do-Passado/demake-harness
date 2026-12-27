using System.Buffers.Binary;
using System.Security.Cryptography;

namespace helengine.demake.unreal3;

// Verify each selected VA against the explicit executable input. Never follow file paths from the ELF.
internal sealed class DecompElf
{
    readonly record struct Load(uint Va, uint Offset, uint Files, uint Memory, bool Executable);
    readonly List<Load> loads = [];
    readonly Dictionary<uint, byte> relocations = [];
    readonly byte[] bytes;
    public string Architecture { get; }
    public string Sha256 { get; }

    public DecompElf(byte[] data)
    {
        bytes = data;
        if (data.Length < 52 || !data.AsSpan().StartsWith("\u007fELF\u0001"u8) ||
            data[5] is not (1 or 2) || data[6] != 1)
            throw new InvalidDataException("Expected an ELF32 executable or shared object.");
        bool be = data[5] == 2;
        ushort U16(int p) => be ? BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(p))
                                : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p));
        uint U32(int p) => be ? BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p))
                              : BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p));
        Architecture = (be, U16(18)) switch
        {
            (true, 20) => "powerpc:be:32",
            (false, 3) => "x86:le:32",
            _ => throw new InvalidDataException("Unsupported ELF32 machine or byte order.")
        };
        if (U16(16) is not (2 or 3) || U32(20) != 1 || U16(40) != 52)
            throw new InvalidDataException("Unexpected ELF header.");
        int Range(uint offset, long size)
        {
            if (offset + size > data.Length) throw new InvalidDataException("Truncated ELF table.");
            return (int)offset;
        }
        int count = U16(44);
        if (U16(42) != 32 || count is 0 or 65535) throw new InvalidDataException("Unsupported ELF program table.");
        int first = Range(U32(28), count * 32);
        for (int i = 0; i < count; i++)
        {
            int p = first + i * 32;
            if (U32(p) != 1) continue; // PT_LOAD
            var load = new Load(U32(p + 8), U32(p + 4), U32(p + 16), U32(p + 20), (U32(p + 24) & 1) != 0);
            Range(load.Offset, load.Files);
            if (load.Files > load.Memory || (long)load.Va + load.Memory > 1L << 32)
                throw new InvalidDataException("Invalid ELF load segment.");
            loads.Add(load);
        }
        if (!loads.Any(s => s.Executable)) throw new InvalidDataException("ELF has no executable segment.");
        Sha256 = Convert.ToHexStringLower(SHA256.HashData(data));

        // Only recognize i386 SHT_REL slots whose 32-bit operand can explain a loaded listing.
        // This does not attempt symbol resolution or certify a loader's symbol bindings.
        if (be || U16(48) == 0) return;
        if (U16(46) != 40) throw new InvalidDataException("Unsupported ELF section table.");
        int sections = Range(U32(32), U16(48) * 40);
        for (int i = 0; i < U16(48); ++i)
        {
            int p = sections + i * 40;
            if (U32(p + 4) != 9 || (U32(p + 8) & 2) == 0) continue;
            uint size = U32(p + 20);
            int start = Range(U32(p + 16), size);
            if (U32(p + 36) != 8 || size % 8 != 0) throw new InvalidDataException("Invalid ELF relocation table.");
            for (int k = start; k < start + size; k += 8)
            {
                byte type = (byte)(U32(k + 4) & 255);
                if (type is 1 or 2 && !relocations.TryAdd(U32(k), type))
                    throw new InvalidDataException("Ambiguous i386 relocation.");
            }
        }
    }

    public int Offset(uint va, int size)
    {
        if (size is < 1 or > 1048576 || (Architecture == "powerpc:be:32" && ((va | (uint)size) & 3) != 0))
            throw new InvalidDataException("Invalid function size or alignment.");
        long end = (long)va + size;
        var matches = loads.Where(s => va < (long)s.Va + s.Memory && s.Va < end).ToArray();
        if (matches is not [{ Executable: true } s] || va < s.Va || end > (long)s.Va + s.Files)
            throw new InvalidDataException($"Expected one executable file-backed range at 0x{va:x8}.");
        return checked((int)((long)va - s.Va + s.Offset));
    }

    public ReadOnlySpan<byte> Code(uint va, int size) => bytes.AsSpan(Offset(va, size), size);

    public string? Slot(uint instruction, uint address, ReadOnlySpan<byte> original, ReadOnlySpan<byte> loaded)
    {
        if (address < instruction || (long)address + 4 > (long)instruction + original.Length ||
            original.Length != loaded.Length || !relocations.TryGetValue(address, out byte type)) return null;
        int offset = (int)(address - instruction);
        if (!original[..offset].SequenceEqual(loaded[..offset]) ||
            !original[(offset + 4)..].SequenceEqual(loaded[(offset + 4)..])) return null;
        return type == 1 ? "R_386_32" : "R_386_PC32";
    }
}
