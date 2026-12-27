using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

// Some x86 tables start with no method pointers in the file. The startup code
// installs member pointers and zero adjustments into consecutive 12-byte rows.
internal sealed record InitSite(string Owner, string Pointer, string Entry);
internal sealed record InitializedRow(UiPair Pair, ulong Reference, ulong Routine, ulong ProcedureWrite,
    ulong AdjustmentWrite, string RoutineSha256);

internal static partial class Program
{
    internal static Findings WithInitializers(Findings f, byte[] image)
    {
        if (f.Query?.Initializers is null) return f;
        if (f.PointerSize != 4 || f.Query.Initializers.Length is < 1 or > 8)
            throw new InvalidDataException("Expected 1 to 8 x86 initializer references.");
        var rows = f.Query.Initializers.SelectMany(x => Initializer(f, image, x)).ToArray();
        if (rows.Select(x => x.Pair.EntryRva).Distinct().Count() != rows.Length ||
            rows.Any(r => f.Pairs.Any(p => p.EntryRva == r.Pair.EntryRva || p.Name == r.Pair.Name)))
            throw new InvalidDataException("Conflicting menu registration.");
        return f with { Initialized = rows };
    }

    static InitializedRow[] Initializer(Findings f, byte[] image, InitSite query)
    {
        if (!Regex.IsMatch(query.Owner, @"\A[AU][a-zA-Z0-9_]{3,95}\z"))
            throw new InvalidDataException("Unexpected menu class.");
        ulong entry = Va(query.Entry), reference = Va(query.Pointer);
        if (entry > uint.MaxValue || reference % 4 != 0 || Pointer(f, image, reference) != entry)
            throw new InvalidDataException("Missing initializer reference.");
        int first = Offset(f, entry, 1, true);
        var code = f.Sections.Single(s => s.Code && first >= s.Offset && first - s.Offset < s.Size);
        int cursor = first;
        var rows = new List<(UiName Label, uint Address, uint Proc, ulong Write)>();
        void Op(params ReadOnlySpan<byte> op)
        {
            if (cursor > code.Offset + code.Size - op.Length || !image.AsSpan(cursor, op.Length).SequenceEqual(op))
                throw new InvalidDataException($"Unexpected x86 registration instruction at 0x{Pc():x}.");
            cursor += op.Length;
        }
        uint Word()
        {
            if (cursor > code.Offset + code.Size - 4) throw new InvalidDataException("Truncated registration operand.");
            uint value = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(cursor, 4));
            cursor += 4;
            return value;
        }
        ulong Pc() => entry + (uint)(cursor - first);
        bool zero = false;
        void ClearContext()
        {
            if (zero) throw new InvalidDataException("Unexpected repeated zeroing.");
            Op(0x33, 0xc9);
            zero = true;
        }
        while (cursor < code.Offset + code.Size)
        {
            if (image[cursor] == 0x33)
            {
                if (cursor + 1 < code.Offset + code.Size && image[cursor + 1] == 0xc0) break;
                ClearContext();
                continue;
            }
            if (rows.Count >= 64) throw new InvalidDataException("Oversized initializer.");
            Op(0xb8);
            uint proc = Word();
            Offset(f, proc, 1, true);
            if (cursor < code.Offset + code.Size && image[cursor] == 0x33) ClearContext();
            ulong write = Pc();
            Op(0xa3);
            uint row = checked(Word() - 4u);
            if (row % 4 != 0 || rows.Count > 0 && row != checked(rows[^1].Address + 12))
                throw new InvalidDataException("Nonconsecutive member pointer.");
            Offset(f, row, 12, false);
            uint name = checked((uint)Pointer(f, image, row));
            var label = f.Names.SingleOrDefault(n => f.ImageBase + n.Rva == name);
            if (label == null || !(label.Name.StartsWith("int" + query.Owner + "exec", StringComparison.Ordinal) ||
                label.Name.StartsWith(query.Owner + "exec", StringComparison.Ordinal)) ||
                !Regex.IsMatch(label.Name, @"\A[A-Za-z_][a-zA-Z0-9_]{1,200}\z") ||
                Pointer(f, image, row + 4) != 0 || Pointer(f, image, row + 8) != 0)
                throw new InvalidDataException("Unexpected class or nonempty method pointer.");
            rows.Add((label, row, proc, write));
        }
        if (!zero || rows.Count < 2 || rows.DistinctBy(r => r.Label.Name).Count() != rows.Count)
            throw new InvalidDataException("Incomplete initialization run.");
        Op(0x33, 0xc0);
        ulong adjust = Pc();
        foreach (var row in rows)
        {
            Op(0x89, 0x0d);
            if (Word() != checked(row.Address + 8)) throw new InvalidDataException("Wrong member adjustment.");
        }
        uint end = checked(rows[^1].Address + 12);
        Offset(f, end, 12, false);
        Op(0xa3);
        if (Word() != checked(end + 4)) throw new InvalidDataException("Wrong final member pointer.");
        Op(0x89, 0x0d);
        if (Word() != checked(end + 8) || Pointer(f, image, end) != 0 || Pointer(f, image, end + 4) != 0 ||
            Pointer(f, image, end + 8) != 0) throw new InvalidDataException("Incomplete terminator.");
        Op(0xc3);
        string sha = Convert.ToHexStringLower(SHA256.HashData(image.AsSpan(first, cursor - first)));
        return rows.Select((row, i) => new InitializedRow(
            new(row.Label.Name, row.Label.Rva, checked((uint)(row.Address - f.ImageBase)),
                checked((uint)(row.Proc - f.ImageBase)), rows.Count), reference, entry, row.Write,
            adjust + (uint)i * 6, sha)).ToArray();
    }
}
