namespace helengine.demake.unreal3;

internal static partial class Program
{
    static bool KnownPadding(ReadOnlySpan<byte> bytes, bool x86)
    {
        while (!bytes.IsEmpty)
        {
            if (bytes[0] is 0x90 or 0xcc) bytes = bytes[1..];
            // LEA ECX,[ECX+0] preserves the whole register only in 32-bit code.
            else if (x86 && bytes is [0x8d, 0x49, 0, ..]) bytes = bytes[3..];
            else return false;
        }
        return true;
    }

    static bool RangesMatch(Body proof, Extent[] ranges, ReadOnlySpan<byte> original, bool x86)
    {
        if (ranges.Length == 1) return ranges[0] == new Extent(proof.Start, proof.End);
        if (ranges.Length < 2 || original.Length != proof.Size || ranges[0].Start != proof.Start ||
            ranges[^1].End != proof.End) return false;
        ulong last = proof.Start;
        foreach (var part in ranges)
        {
            if (part.Start < last || part.End <= part.Start || part.End > proof.End) return false;
            if (part.Start > last)
            {
                // Only unvisited alignment bytes can be absent from a listing.
                if (proof.Instructions.Any(op => op.Address < part.Start && op.Next > last)) return false;
                var gap = original.Slice(checked((int)(last - proof.Start)), checked((int)(part.Start - last)));
                if (!KnownPadding(gap, x86)) return false;
            }
            last = part.End;
        }
        return last == proof.End;
    }

    static void PaddingTests(Action<bool> check)
    {
        var data = Convert.FromHexString("eb038d490090c3");
        var proof = new Body("Pad", 8, 15, 7, "", [], [],
            [new(8, 2, "eb03", "JMP", "0xd", ""), new(13, 1, "90", "NOP", "", "NOP"), new(14, 1, "c3", "RET", "", "RET")]);
        var code = new Lifted("Pad", 8, 7, "return;", null, [], [new(8, 10), new(13, 15)]);
        check(KnownPadding(Convert.FromHexString("908d4900cc"), true));
        check(!KnownPadding(Convert.FromHexString("8d4901"), true));
        check(!KnownPadding(Convert.FromHexString("8d4800"), true));
        check(!KnownPadding(Convert.FromHexString("8d4900"), false));
        check(Problem(proof, code, data, true) == null);
        check(Problem(proof, code, data, false) != null);
        check(Problem(proof, code, data[..^1], true) != null);
        check(Problem(proof, code, Convert.FromHexString("eb038d490190c3"), true) != null);
        check(Problem(proof, code with { Ranges = [new(8, 12), new(11, 15)] }, data, true) != null);
        check(Problem(proof, code with { Ranges = [new(8, 10), new(14, 15)] }, data, true) != null);
        check(Problem(proof, code with { Ranges = [new(9, 10), new(13, 15)] }, data, true) != null);
    }
}
