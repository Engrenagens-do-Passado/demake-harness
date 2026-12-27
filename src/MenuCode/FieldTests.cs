using System.Buffers.Binary;
using System.Text;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void FieldTests(Action<bool> ok)
    {
        var hash = new string('c', 64);
        var f = new Findings("demo", "", hash, "I386", 0x400000, 4,
            [new("text", 0x1000, 0, 512, true, false), new("data", 0x2000, 512, 256, false, true)],
            [new("LampValue", "utf16le", "data", 512, 0x2000)], []);
        var query = new FieldQuery("demo", hash, "Panel", ["LampValue"]);
        var data = new byte[768];
        void Put(int p, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(p), v);
        void Code(int p, string hex) => Convert.FromHexString(hex).CopyTo(data, p);
        Encoding.Unicode.GetBytes("LampValue\0").CopyTo(data, 512);
        Encoding.Unicode.GetBytes("Panel\0").CopyTo(data, 544);
        Encoding.Unicode.GetBytes("Core\0").CopyTo(data, 568);
        Put(600, 0x401180);
        void WriteSite(bool longer)
        {
            Code(0, "68002040008d4c2414e800000000833d002140000075176838204000e80000000083c404a300214000e800000000");
            Code(46, "a1082140008b4c240c8b5424086a006a006a0050a1002140006a006a046a0051525650e8000000008bf083c42c85f674");
            Code(94, longer ? "1d6a006800400000" : "1a6a006a00");
            Code(longer ? 102 : 99, "68202040006a186a008bcee800000000c70658204000");
        }
        void Reject(FieldQuery q)
        {
            try { LocateFields(f, data, q); ok(false); }
            catch (InvalidDataException) { ok(true); }
        }
        foreach (bool longer in new[] { true, false })
        {
            WriteSite(longer);
            var site = LocateFields(f, data, query).Single();
            ok(site.Offset == 24 && site.Length == (longer ? 124 : 121) && site.Table == 0x402058);
            ok(ReadField(f, data, site.Site, site.Length - 1, "LampValue", "Panel") == null);
            foreach (int i in new[] { 5, 16, 22, 37, 67, 74, 94, 97, site.Length - 17, site.Length - 6, 512, 544, 568 })
            {
                data[i] ^= 1;
                Reject(query);
                data[i] ^= 1;
            }
        }
        WriteSite(true);
        Array.Copy(data, 71, data, 73, 53);
        foreach (var variant in new[] {
            ("8b0d082140008b54240c8b4424086a006a006a00518b0d00214000", "52505651"),
            ("8b15082140008b44240c8b4c24086a006a006a00528b1500214000", "50515652") })
        {
            Code(46, variant.Item1);
            Code(79, variant.Item2);
            ok(LocateFields(f, data, query).Single().Length == 126);
            data[79] ^= 1;
            Reject(query);
        }
        WriteSite(false);
        Reject(query with { Sha256 = "wrong" });
        Reject(query with { Names = ["LampValue", "LampValue"] });
        Reject(query with { Names = ["LampValue", "LightDoor"] });
        Reject(query with { Group = "Other" });
        Array.Copy(data, 0, data, 150, 121);
        Reject(query);
    }
}
