using System.Buffers.Binary;
using System.Security.Cryptography;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void DecompComparisonTests(Action<bool> check)
    {
        void Reject(Action action)
        {
            try { action(); check(false); }
            catch (InvalidDataException) { check(true); }
        }
        static byte[] Sample(bool be)
        {
            byte[] data = new byte[228];
            "\u007fELF\u0001\u0001\u0001"u8.CopyTo(data);
            if (be) data[5] = 2;
            void Field16(int position, ushort value)
            {
                if (be) BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position), value);
                else BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(position), value);
            }
            void Field32(int position, uint value)
            {
                if (be) BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(position), value);
                else BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(position), value);
            }
            Field16(16, 2); Field16(18, (ushort)(be ? 20 : 3)); Field32(20, 1); Field32(28, 52);
            Field16(40, 52); Field16(42, 32); Field16(44, 1);
            Field32(52, 1); Field32(56, 192); Field32(60, 0x1000); Field32(68, 8); Field32(72, 10); Field32(76, 5);
            if (be) Convert.FromHexString("7c691b784e800020").CopyTo(data, 192);
            else
            {
                Field32(32, 96); Field16(46, 40); Field16(48, 2);
                Field32(140, 9); Field32(144, 2); Field32(152, 216); Field32(156, 8); Field32(172, 8);
                Field32(216, 0x1001); Field32(220, 2);
                Convert.FromHexString("e8fcffffff90c390").CopyTo(data, 192);
            }
            return data;
        }
        static DecompSymbol Symbol(DecompElf elf) => new("sample", elf.Sha256, elf.Architecture, "0x1000", 8,
            Convert.ToHexStringLower(SHA256.HashData(elf.Code(0x1000, 8))), "partial", 2, null, null, null, "demo");
        var ppc = new DecompElf(Sample(true));
        check(ppc.Architecture == "powerpc:be:32" && ppc.Offset(0x1004, 4) == 196);
        Reject(() => ppc.Offset(0x1001, 4));
        Reject(() => ppc.Offset(0x1000, 12));
        var r = Symbol(ppc);
        var a = DecompRead(r, ppc, "0x1000 7c691b78 mr r9, r3\n0x1004 4e800020 blr", "void sample() {}");
        var b = DecompRead(r with { Name = "alt" }, ppc, "00001004  4e800020    blr\n1000  7C691B78   or r9,r3,r3", "void sample() {}");
        var pair = DecompJoin(a, b);
        check(pair is { State: "compared", SameEncoding: 2, MnemonicChanges: 1, Conflicts: 0 });
        check(DecompJoin(a, null).State == "right-missing" && DecompJoin(null, a).State == "left-missing");
        check(DecompJoin(a, b with { PseudocodeLines = 0 }).State == "pseudocode-missing");
        check(DecompJoin(a, b with { Source = r with { Size = 4 } }).State == "different-span");
        Reject(() => DecompRead(r with { Sha256 = "0" }, ppc, "", null));
        Reject(() => DecompRead(r with { Architecture = "x86:le:32" }, ppc, "", null));
        Reject(() => DecompRead(r with { BinarySha256 = "0" }, ppc, "", null));
        Reject(() => DecompRead(r, ppc, "1000 7c691b78 mr\n1000 7c691b78 or", null));
        Reject(() => DecompRead(r, ppc, "1000 7c691b78 mr\n1005 4e800020 blr", null));
        Reject(() => DecompText("unused", "../escape", "x"));
        Reject(() => DecompText("unused", @"..\escape", "x"));
        var x86 = new DecompElf(Sample(false));
        var x = Symbol(x86);
        const string listing = "1000 e8fcffffff call 00001001h\n1006 c3 ret";
        const string loaded = "1000 e8ab000000 CALL 0x10b0\n1006 c3 RET";
        var rel = new DecompRelocation("0x1001", "external", "e8fcffffff", "e8ab000000");
        var plain = DecompRead(x, x86, listing, "void f() {}");
        check(plain.Gaps is [{ Address: "0x00001005", Size: 1 }, { Address: "0x00001007", Size: 1 }]);
        var relocated = DecompRead(x with { Relocations = [rel] }, x86, loaded, "void fn() {}");
        var mapped = DecompJoin(plain, relocated);
        check(mapped is { State: "compared", SameEncoding: 1, LoadedDifferences: 1, LoadedTargetChanges: 1, Conflicts: 0 });
        check(mapped.Review[0].Right!.Slot == "R_386_PC32");
        var modified = DecompRead(x with { Relocations = [rel with { Loaded = "e8ac000000" }] }, x86,
            loaded.Replace("e8ab", "e8ac"), "f");
        check(DecompJoin(relocated, modified).Review.Single().Reason == "different-loaded-values");
        check(DecompJoin(plain, DecompRead(x, x86, loaded, "f")).State == "listing-conflict");
        check(DecompJoin(plain, DecompRead(x, x86, listing.Replace("1001h", "1002h"), "f")).Conflicts == 1);
        Reject(() => DecompRead(x with { Relocations = [rel with { Address = "0x1000" }] }, x86, loaded, "f"));
        Reject(() => DecompRead(x with { Relocations = [rel with { Loaded = "e9ab000000" }] }, x86,
            loaded.Replace("e8ab", "e9ab"), "f"));
        Reject(() => DecompRead(x, x86, "1000 e8fcffffff call 0x1001\n1001 ff invalid", "f"));
        Reject(() => x86.Offset(0x1006, 3));
        Reject(() => new DecompElf(Sample(false)[..180]));
        byte[] mixed = Sample(false);
        mixed[18] = 20;
        Reject(() => new DecompElf(mixed));
        check(DecompTarget(false,"call","call [0x40]") == null && DecompTarget(true,"bf","bf 2, 0x42") == "0x00000042");
        var writer = new StringWriter();
        DecompReview(writer, new("one", "1",""), new("two","2",""), [pair with { Name = "<sample>" }]);
        check(!writer.ToString().Contains("<sample>") && writer.ToString().Contains("&lt;sample&gt;"));
    }
}
