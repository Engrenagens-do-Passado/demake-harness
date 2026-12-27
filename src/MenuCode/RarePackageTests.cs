using System.Buffers.Binary;
using System.IO.Compression;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void RarePackageTests(Action<bool> check)
    {
        const int header = 32, table = header + 120;
        var pkg = new byte[table + 75];
        void Set(int at, int value) => BinaryPrimitives.WriteInt32BigEndian(pkg.AsSpan(at), value);
        void Reject(Action act)
        {
            try { act(); check(false); }
            catch (InvalidDataException) { check(true); }
        }
        Set(0, 2); Set(4, 1); Set(8, 55); Set(12, header); Set(16, pkg.Length - header);
        "CAFF07.08.06.0036"u8.CopyTo(pkg.AsSpan(header));
        Set(header + 20, 120); Set(header + 28, 1); Set(header + 32, 1);
        pkg[header + 72] = 1; pkg[header + 73] = 1;
        Set(header + 76, 6); Set(header + 80, 71);
        Set(table + 9, 4);
        ".data\0"u8.CopyTo(pkg.AsSpan(table + 33));
        Set(table + 39, 6);
        "asset\0"u8.CopyTo(pkg.AsSpan(table + 47));
        Set(table + 57, 1); Set(table + 65, 4); pkg[table + 69] = 1;
        check(RareCount(pkg) == 1);
        var parsed = RareParse(pkg, "fixture.pkg", 0);
        check(parsed.Names.Single() == "asset" && parsed.BundleId == 55);
        check(parsed.Sections.Single() == new RareSection(".data", table + 71, 4, 4));
        check(parsed.Parts.Single() == new RarePart(1, 0, 4, 0));
        Set(table + 71, 0x11223344);
        var payload = RarePayloads(pkg, "fixture.pkg", n => n == "asset").Single();
        check(payload is { Package: "fixture.pkg", Block: 0, Asset: 0, Name: "asset", Section: ".data", Offset: 0 });
        check(payload.Data.AsSpan().SequenceEqual(new byte[] { 0x11, 0x22, 0x33, 0x44 }));
        var single = RareStandalone(pkg[header..], "fixture.caff", _ => true).Single();
        check(RareStandaloneNames(pkg[header..], "fixture.caff") is ["asset"]);
        check(single is { Block: 0, Asset: 0, Name: "asset", Offset: 0 } && single.Data.SequenceEqual(payload.Data));
        Reject(() => RareStandalone(pkg[header..^1], "truncated.caff", _ => true).ToArray());
        payload.Data[0] = 0;
        check(pkg[table + 71] == 0x11);
        check(!RarePayloads(pkg, "fixture.pkg", n => n == "absent").Any());
        check(!RarePayloads(pkg, "fixture.pkg", _ => true, ".gpu").Any());
        Set(table + 65, 5);
        Reject(() => RareParse(pkg, "", 0));
        Reject(() => RarePayloads(pkg, "fixture.pkg", _ => true).ToArray());
        Set(table + 65, 4); Set(table + 57, 0);
        Reject(() => RareParse(pkg, "", 0));
        Set(table + 57, 1); Set(16, pkg.Length - header - 1);
        Reject(() => RareParse(pkg, "", 0));
        Set(0, 3);
        Reject(() => RareCount(pkg));
        using var data = new MemoryStream();
        using (var zip = new ZLibStream(data, CompressionLevel.Fastest, true)) zip.Write("hello"u8);
        var compressed = data.ToArray();
        check(RareExpand(compressed, 0, compressed.Length, 5, true).AsSpan().SequenceEqual("hello"u8));
        Reject(() => RareExpand(compressed, 0, compressed.Length, 4, true));
        Reject(() => RareExpand(compressed, 1, compressed.Length, 5, true));
    }
}
