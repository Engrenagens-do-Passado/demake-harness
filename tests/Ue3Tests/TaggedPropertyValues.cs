using System.Text;
using helengine.demake.unreal3;

internal static partial class Program {
    static readonly string[] ValueNames = ["None", "Core", "Class", "ExampleClass", "Example", "Value", "StrProperty", "DelegateProperty", "StructProperty", "IntProperty", "ObjectProperty", "NativeStruct", "UnknownProperty", "Opaque", "Function"];
    /// @brief Wrap one synthetic export using either the scalar test names or an explicit class-specific name table.
    static byte[] ValuePackage(int version, int licensee, byte[] payload, string[] names = null) {
        names ??= ValueNames;
        int start = version == 490 ? 105 : version == 727 ? 125 : version >= 740 ? 129 : 109;
        int recordSize = version is 490 or 536 ? 72 : version == 727 ? 48 : 68;
        using var s = new MemoryStream(); using var w = new BinaryWriter(s); w.Write(new byte[start]);
        foreach (var name in names) { w.Write(name.Length + 1); w.Write(Encoding.Latin1.GetBytes(name + "\0")); w.Write(0L); }
        int imports = (int)s.Position; foreach (int n in new[] { 1, 0, 2, 0, 0, 3, 0 }) w.Write(n);
        int exports = (int)s.Position; foreach (int n in new[] { -1, 0, 0, 4, 0, 0, 0, 0, payload.Length, exports + recordSize }) w.Write(n);
        w.Write(new byte[recordSize - 40]); w.Write(payload); s.Position = 0;
        w.Write(PackageVersion.Tag); w.Write(licensee << 16 | version); w.Write(version == 727 ? start : exports + recordSize);
        if (version == 727) w.Write(exports + recordSize);
        w.Write(5); w.Write("None\0"u8); w.Write(0);
        foreach (int n in new[] { names.Length, start, 1, exports, 1, imports, exports + recordSize }) w.Write(n);
        s.Position = version == 727 ? 77 : version >= 740 ? 85 : 69; w.Write(1);
        if (version >= 727) { w.Write(1); w.Write(names.Length); }
        return s.ToArray();
    }
    static byte[] ValueTag(int type, byte[] data) {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write(5); w.Write(0); w.Write(type); w.Write(0); w.Write(data.Length); w.Write(0);
        if (type == 8) { w.Write(11); w.Write(0); } w.Write(data); return s.ToArray();
    }
    static byte[] FString(string text, bool wide) {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s); w.Write(wide ? -(text.Length + 1) : text.Length + 1);
        w.Write((wide ? Encoding.Unicode : Encoding.Latin1).GetBytes(text + "\0")); return s.ToArray();
    }
    static void TaggedValueTests() {
        foreach (var v in new[] { (490, 9), (490, 10), (536, 43), (576, 21), (727, 75), (740, 26), (801, 30), (887, 41) }) {
            PropertyPackage P(int type, byte[] bytes) => new("Synthetic.upk", ValuePackage(v.Item1, v.Item2, new byte[4].Concat(ValueTag(type, bytes)).Concat(new byte[8]).ToArray()));
            PropertyTag T(PropertyPackage p) => p.ReadTagged(1, 4).Items[0];
            foreach (bool wide in new[] { false, true }) {
                var p = P(6, FString(wide ? "Saída水" : "Saída", wide));
                Require(TaggedPropertyValueReader.ReadString(p, 1, T(p)) == (wide ? "Saída水" : "Saída"), "FString encoding and exact byte extent");
                var malformed = FString("x", wide); malformed[^1] = 1;
                var bad = P(6, malformed); Reject(() => TaggedPropertyValueReader.ReadString(bad, 1, T(bad)), "FString terminator");
            }
            foreach (byte[] badData in new[] { new byte[3], BitConverter.GetBytes(int.MinValue), new byte[] { 1, 0, 0, 0 }, new byte[] { 0, 0, 0, 0, 0 }, new byte[] { 254, 255, 255, 255, 0, 216, 0, 0 } }) {
                var p = P(6, badData); Reject(() => TaggedPropertyValueReader.ReadString(p, 1, T(p)), "Malformed/truncated FString or invalid UTF16");
            }
            var empty = P(6, new byte[4]); Require(TaggedPropertyValueReader.ReadString(empty, 1, T(empty)) == "", "Zero FString length");
            foreach (int reference in new[] { -1, 0, 1 }) {
                var p = P(7, BitConverter.GetBytes(reference).Concat(BitConverter.GetBytes(14)).Concat(BitConverter.GetBytes(2)).ToArray());
                var d = TaggedPropertyValueReader.ReadDelegate(p, 1, T(p));
                Require(d.Object.Index == reference && d.Function is { Index:14, Number:2, Text:"Function_1" } && d.FunctionOffset == T(p).ValueOffset + 4, "Delegate signed object and native FName pair");
            }
            foreach (byte[] bad in new[] { new byte[11], new byte[13], BitConverter.GetBytes(2).Concat(new byte[8]).ToArray(), new byte[4].Concat(BitConverter.GetBytes(99)).Concat(new byte[4]).ToArray() }) {
                var p = P(7, bad); Reject(() => TaggedPropertyValueReader.ReadDelegate(p, 1, T(p)), "Invalid delegate shape or references");
            }
            byte[] inner = ValueTag(9, BitConverter.GetBytes(7)).Concat(ValueTag(12, new byte[] { 1, 2, 3 })).Concat(new byte[8]).ToArray();
            var structure = P(8, inner);
            var fields = TaggedPropertyValueReader.ReadTaggedStruct(structure, 1, T(structure), TaggedStructInterpretation.ConfirmedTaggedProperties);
            Require(fields.Items.Length == 2 && fields.NativeTail.IsEmpty && (int)fields.Items[0].Value == 7 && fields.Items[1].Value == null && fields.Items[1].RawValue.Length == 3, "Bounded tagged struct preserves opaque fields");
            Reject(() => TaggedPropertyValueReader.ReadTaggedStruct(structure, 1, T(structure), TaggedStructInterpretation.Unknown), "No guessed tagged struct");
            foreach (byte[] bad in new[] { inner[..^1], inner.Concat(new byte[] { 9 }).ToArray(), new byte[4], ValueTag(10, BitConverter.GetBytes(2)).Concat(new byte[8]).ToArray() }) {
                var p = P(8, bad); Reject(() => TaggedPropertyValueReader.ReadTaggedStruct(p, 1, T(p), TaggedStructInterpretation.ConfirmedTaggedProperties), "Struct boundary, native tail or object bounds");
            }
            Reject(() => TaggedPropertyValueReader.ReadDelegate(structure, 1, T(structure)), "Wrong typed reader");
            Reject(() => TaggedPropertyValueReader.ReadString(empty, 1, T(empty) with { RawValue = T(empty).RawValue.ToArray() }), "Detached value tag rejected");
        }
    }
}
