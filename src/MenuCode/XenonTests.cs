using System.Buffers.Binary;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void XenonTests(Action<bool> check)
    {
        void Reject(Action action)
        {
            try { action(); check(false); }
            catch (InvalidDataException) { check(true); }
        }
        const int sector = 2048;
        var iso = new byte[36 * sector];
        var descriptor = iso.AsSpan(32 * sector);
        "MICROSOFT*XBOX*MEDIA"u8.CopyTo(descriptor);
        BinaryPrimitives.WriteUInt32LittleEndian(descriptor[20..], 33);
        BinaryPrimitives.WriteUInt32LittleEndian(descriptor[24..], 64);
        var root = iso.AsSpan(33 * sector);
        root[2] = 6;
        root[4] = 34;
        root[8] = 32;
        root[12] = 16;
        root[13] = 4;
        "maps"u8.CopyTo(root[14..]);
        root[28] = 35;
        root[32] = 20;
        root[37] = 11;
        "default.xex"u8.CopyTo(root[38..]);
        var child = iso.AsSpan(34 * sector);
        child[4] = 35;
        child[8] = 5;
        child[13] = 5;
        "a.map"u8.CopyTo(child[14..]);
        using var stream = new MemoryStream(iso);
        var index = DiscIndex(stream);
        check(index.Length == 2 && index[1] == new DiscFile("maps/a.map", 35 * sector, 5));
        root[24] = 6;
        Reject(() => DiscIndex(stream));
        root[24] = 0;
        child[4] = 36;
        Reject(() => DiscIndex(stream));
        child[4] = 35;
        child[14] = (byte)'/';
        Reject(() => DiscIndex(stream));
        root[4] = 33;
        Reject(() => DiscIndex(stream));

        var blf = new byte[49];
        "_blf"u8.CopyTo(blf);
        blf[7] = 12;
        "mapi"u8.CopyTo(blf.AsSpan(12));
        blf[19] = 25;
        blf[31] = 5;
        new byte[] { 255, 216, 255, 255, 217 }.CopyTo(blf, 32);
        "_eof"u8.CopyTo(blf.AsSpan(37));
        blf[44] = 12;
        check(BlfImage(blf) == (32, 5, false));
        blf[31] = 6;
        Reject(() => BlfImage(blf));
        blf[31] = 5;
        blf[44] = 0;
        Reject(() => BlfImage(blf));

        var xex = new byte[100];
        "XEX2"u8.CopyTo(xex);
        void Set(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(xex.AsSpan(offset), value);
        Set(8, 96); Set(20, 4);
        Set(24, 0x3ff); Set(28, 56);
        Set(32, 0x10100); Set(36, 0x82001000);
        Set(40, 0x10201); Set(44, 0x82000000);
        Set(48, 0x40006); Set(52, 64);
        Set(56, 8); Set(60, 0x10001);
        Set(64, 0x11223344); Set(68, 42); Set(76, 0xabcdef01);
        XenonImage Parse() => ParseXenon(xex, "", 0, "");
        var target = Parse();
        check(target.TitleIdHex == "ABCDEF01" && target.MediaIdHex == "11223344" && target.VersionHex == "0000002A");
        check(target.EntryPoint == 0x82001000 && target.Sections.Length == 0);
        Reject(() => XenonOffset(target, 0x82001000, 4));
        Set(52, 75);
        Reject(() => Parse());
        Set(52, 64); Set(48, 0x3ff);
        Reject(() => Parse());
        Set(20, 11);
        Reject(() => Parse());

        var code = new Segment(".text", 4096, 512, 32, true, false);
        var plain = target with { Sections = [code], Compression = 0, Encryption = 0 };
        check(XenonOffset(plain, 0x82001004, 28) == 516);
        Reject(() => XenonOffset(plain, 0x82001001, 4));
        Reject(() => XenonOffset(plain, 0x82001000, 5));
        Reject(() => XenonOffset(plain, 0x82001000, 0));
        Reject(() => XenonOffset(plain, 0x82001004, 32));
        Reject(() => XenonOffset(plain with { Sections = [code, code with { Rva = 4100 }] }, 0x82001000, 8));
    }
}
