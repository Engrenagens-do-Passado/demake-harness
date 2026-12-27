using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record FieldQuery(string Game, string Sha256, string Group, string[] Names);
    sealed record FieldSite(string Name, string Group, int Offset, ulong NameAddress, ulong Site,
        ulong OffsetSite, ulong RegisterName, ulong Constructor, ulong Table, int Length, string ByteHash);

    // One bounded MSVC x86 reflected-property layout. Never join two unrelated pushes
    // by proximity. Require the Core guard, the same type pointer, descriptor allocation,
    // the null branch, group, byte offset, constructor and vptr in the same block.
    static FieldSite? ReadField(Findings f, byte[] bytes, ulong site, int available, string name, string group)
    {
        if (f.PointerSize != 4 || available < 121) return null;
        var p = Offset(f, site, Math.Min(available, 126), true);
        bool At(int i, params ReadOnlySpan<byte> pattern) => bytes.AsSpan(p + i, pattern.Length).SequenceEqual(pattern);
        uint U32(int i) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p + i, 4));
        if (!At(0, 0x68) || !At(5, 0x8d, 0x4c, 0x24, 0x14, 0xe8) || !At(14, 0x83, 0x3d) ||
            !At(20, 0x00, 0x75, 0x17, 0x68) || !At(28, 0xe8) || !At(33, 0x83, 0xc4, 0x04, 0xa3) ||
            !At(41, 0xe8) || U32(16) == 0 || U32(16) != U32(37)) return null;
        // The compiler rotates EAX, ECX and EDX across consecutive descriptors.
        int r = At(46, 0xa1) ? 0 : At(46, 0x8b, 0x0d) ? 1 : At(46, 0x8b, 0x15) ? 2 : -1;
        if (r < 0) return null;
        int first = (r + 1) % 3, second = (r + 2) % 3;
        int delta = r == 0 ? 0 : 2;
        int args = 51 + delta / 2;
        if (available < 121 + delta || !At(args, 0x8b, (byte)(0x44 + 8 * first), 0x24, 0x0c,
                0x8b, (byte)(0x44 + 8 * second), 0x24, 0x08, 0x6a, 0, 0x6a, 0, 0x6a, 0, (byte)(0x50 + r)) ||
            !bytes.AsSpan(p + args + 15, 1 + delta / 2).SequenceEqual(bytes.AsSpan(p + 46, 1 + delta / 2)) ||
            U32(16) != U32(67 + delta) || !At(71 + delta, 0x6a, 0, 0x6a, 4, 0x6a, 0,
                (byte)(0x50 + first), (byte)(0x50 + second), 0x56, (byte)(0x50 + r), 0xe8) ||
            !At(86 + delta, 0x8b, 0xf0, 0x83, 0xc4, 0x2c, 0x85, 0xf6, 0x74) || !At(95 + delta, 0x6a, 0)) return null;
        int slot = At(97 + delta, 0x6a, 0) ? 104 + delta : At(97 + delta, 0x68, 0, 0x40, 0, 0) ? 107 + delta : 0;
        int length = slot + 17;
        if (slot == 0 || length > available || 95 + delta + bytes[p + 94 + delta] != length || !At(slot - 5, 0x68) ||
            !At(slot, 0x6a) || bytes[p + slot + 1] > 127 || !At(slot + 2, 0x6a, 0, 0x8b, 0xce, 0xe8) ||
            !At(slot + 11, 0xc7, 0x06)) return null;
        if (ReadLabel(f, bytes, U32(1), 96) != name || ReadLabel(f, bytes, U32(24), 16) != "Core" ||
            ReadLabel(f, bytes, U32(slot - 4), 96) != group) return null;
        ulong Call(int at) => RefOperand(f, bytes, site + (uint)at, "call");
        foreach (var i in new[] { 9, 28, 41, 81 + delta, slot + 6 })
            Offset(f, Call(i), 1, true);
        ulong table = RefOperand(f, bytes, site + (uint)slot + 11, "store");
        Offset(f, Pointer(f, bytes, table), 1, true);
        return new(name, group, bytes[p + slot + 1], U32(1), site, site + (uint)slot,
            Call(9), Call(slot + 6), table, length,
            Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(p, length))));
    }

    static FieldSite[] LocateFields(Findings f, byte[] bytes, FieldQuery q)
    {
        bool Label(string? value) => value != null && Regex.IsMatch(value, @"\A[A-Za-z_][A-Za-z_0-9]{2,95}\z");
        if (q.Game != f.Id || q.Sha256 != f.Sha256 || f.PointerSize != 4 ||
            q.Names is not { Length: > 0 and <= 32 } || !q.Names.All(Label) || !Label(q.Group) ||
            q.Names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != q.Names.Length)
            throw new InvalidDataException("Expected distinct UI field identifiers and a matching x86 build.");
        var wanted = f.Names.Where(n => q.Names.Contains(n.Name)).ToDictionary(n => f.ImageBase + n.Rva, n => n.Name);
        var found = new List<FieldSite>();
        foreach (var s in f.Sections.Where(s => s.Code))
        {
            var code = bytes.AsSpan(s.Offset, s.Size);
            for (int at = 0; at <= code.Length - 121; at++)
            {
                int skip = code[at..].IndexOf((byte)0x68);
                if (skip < 0 || (at += skip) > code.Length - 121) break;
                if (!wanted.TryGetValue(BinaryPrimitives.ReadUInt32LittleEndian(code[(at + 1)..]), out var name)) continue;
                var field = ReadField(f, bytes, f.ImageBase + s.Rva + (uint)at, code.Length - at, name, q.Group);
                if (field != null) found.Add(field);
            }
        }
        foreach (string n in q.Names)
            if (found.Count(x => x.Name == n) != 1)
                throw new InvalidDataException($"Missing or ambiguous field: {q.Group}.{n}.");
        return found.OrderBy(x => x.Site).ToArray();
    }

    static int Fields(string catalog, string queryFile, string destination)
    {
        var q = Load<FieldQuery>(queryFile);
        var f = Verified(catalog, q.Game);
        var bytes = File.ReadAllBytes(f.Path);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != f.Sha256) throw new InvalidDataException("Input changed.");
        var fields = LocateFields(f, bytes, q);
        NewFolder(destination);
        Save(Under(destination, "fields.json"), new { game = f.Id, f.Sha256, fields });
        foreach (var field in fields)
            Console.WriteLine($"FIELD {field.Group}.{field.Name} offset=0x{field.Offset:x} site=0x{field.Site:x}");
        return 0;
    }
}
