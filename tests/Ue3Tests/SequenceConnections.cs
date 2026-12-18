using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using helengine.demake.unreal3;

internal static partial class Program {
    static readonly string[] SequenceNames = ["None", "Core", "Class", "SeqAct_Test", "Test", "OutputLinks", "ArrayProperty", "Links", "LinkedOp", "ObjectProperty", "InputLinkIdx", "IntProperty", "LinkDesc", "StrProperty", "bDisabled", "BoolProperty", "Unknown", "MysteryProperty", "InputLinks", "VariableLinks", "LinkedVariables", "ExpectedType"];
    static byte[] SequenceFixture(int version, int licensee, byte[] payload) {
        int start = version == 490 ? 105 : version == 727 ? 125 : version >= 740 ? 129 : 109;
        int recordSize = version is 490 or 536 ? 72 : version == 727 ? 48 : 68;
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        w.Write(new byte[start]);
        foreach (string name in SequenceNames) { w.Write(name.Length + 1); w.Write(Encoding.Latin1.GetBytes(name + "\0")); w.Write(0L); }
        int imports = (int)stream.Position; foreach (int n in new[] { 1, 0, 2, 0, 0, 3, 0 }) w.Write(n);
        int exports = (int)stream.Position; foreach (int n in new[] { -1, 0, 0, 4, 0, 0, 0, 0, payload.Length, exports + recordSize }) w.Write(n);
        w.Write(new byte[recordSize-40]); w.Write(payload);
        stream.Position = 0; w.Write(PackageVersion.Tag); w.Write(licensee << 16 | version); w.Write(version == 727 ? start : exports + recordSize);
        if (version == 727) w.Write(exports + recordSize);
        w.Write(5); w.Write("None\0"u8); w.Write(0);
        foreach (int n in new[] { SequenceNames.Length, start, 1, exports, 1, imports, exports + recordSize }) w.Write(n);
        stream.Position = version == 727 ? 77 : version >= 740 ? 85 : 69; w.Write(1);
        if (version >= 727) { w.Write(1); w.Write(SequenceNames.Length); }
        return stream.ToArray();
    }
    static byte[] SequencePayload(int target = 1, int input = 2, bool wide = false, bool later = false) {
        byte[] Fields(Action<BinaryWriter> action) { using var s = new MemoryStream(); using var w = new BinaryWriter(s); action(w); w.Write(0L); return s.ToArray(); }
        void Tag(BinaryWriter w, int name, int type, byte[] data) { w.Write(name); w.Write(0); w.Write(type); w.Write(0); w.Write(data.Length); w.Write(0); w.Write(data); }
        byte[] Array(params byte[][] elements) { using var s = new MemoryStream(); using var w = new BinaryWriter(s); w.Write(elements.Length); foreach (var element in elements) w.Write(element); return s.ToArray(); }
        byte[] wire = Fields(w => { Tag(w, 8, 9, BitConverter.GetBytes(target)); Tag(w, 10, 11, BitConverter.GetBytes(input)); });
        byte[] description;
        using (var s = new MemoryStream()) { using var w = new BinaryWriter(s); string text = wide ? "Saída" : "Out"; w.Write(wide ? -(text.Length + 1) : text.Length + 1); w.Write((wide ? Encoding.Unicode : Encoding.Latin1).GetBytes(text + "\0")); description = s.ToArray(); }
        byte[] pin = Fields(w => { Tag(w, 12, 13, description); Tag(w, 7, 6, Array(wire, Fields(_ => { })));
            w.Write(14); w.Write(0); w.Write(15); w.Write(0); w.Write(0); w.Write(0); if (later) w.Write((byte)1); else w.Write(1);
            Tag(w, 16, 17, [3, 2, 1]); });
        byte[] fields = Fields(w => Tag(w, 5, 6, Array(pin, Fields(w => Tag(w, 7, 6, Array())))));
        return new byte[4].Concat(fields).Concat(new byte[] { 123 }).ToArray();
    }
    static void SequenceConnectionTests() {
        SequenceIOTests();
        foreach (var variant in new[] { (490, 9), (536, 43), (576, 21), (727, 75), (740, 26), (801, 30), (887, 41) }) {
            foreach (bool wide in new[] { false, true }) foreach (int reference in new[] { -1, 0, 1 }) {
                var package = new PropertyPackage("Synthetic.upk", SequenceFixture(variant.Item1, variant.Item2, SequencePayload(reference, 2, wide, variant.Item1 >= 727)));
                var result = SequenceConnectionReader.Read(package, 1, 4); var pin = result.OutputLinks[0];
                Require(result.OutputLinks.Length == 2 && pin.Index == 0 && pin.Links[1].Index == 1, "Sequence array indices");
                Require(pin.Links[0].LinkedOp.Index == reference && pin.Links[0].InputLinkIdx == 2, "Sequence signed reference and input index");
                Require(pin.Links[1].LinkedOp == null && pin.Links[1].InputLinkIdx == null, "Sequence absent fields remain absent");
                Require(pin.LinkDesc == (wide ? "Saída" : "Out") && result.OutputLinks[1].LinkDesc == null, "Sequence optional descriptions");
                Require(result.OutputLinks[1].Links.Length == 0 && pin.LinkedOp == null, "Sequence empty array versus absent reference");
                Require(pin.Properties.Items.Single(t => t.Name.Text == "bDisabled").Value is true && pin.Properties.Items.Single(t => t.Name.Text == "Unknown").RawValue.Span.SequenceEqual(new byte[] { 3, 2, 1 }), "Sequence conditions and opaque tags preserved");
                Require(result.Properties.NativeTail.Span.SequenceEqual(new byte[] { 123 }) && pin.Properties.NativeTail.IsEmpty, "Sequence native tail ownership");
                Reject(() => SequenceConnectionReader.Read(package, 1, 0), "No guessed property prefix");
            }
            foreach (int reference in new[] { -2, 2 }) Reject(() => SequenceConnectionReader.Read(new("Bad.upk", SequenceFixture(variant.Item1, variant.Item2, SequencePayload(reference, later: variant.Item1 >= 727))), 1, 4), "Sequence nested reference bound");
            Reject(() => SequenceConnectionReader.Read(new("Bad.upk", SequenceFixture(variant.Item1, variant.Item2, SequencePayload(1, -1, later: variant.Item1 >= 727))), 1, 4), "Sequence invalid input index");
            var original = new PropertyPackage("Synthetic.upk", SequenceFixture(variant.Item1, variant.Item2, SequencePayload(later: variant.Item1 >= 727)));
            var valid = SequenceConnectionReader.Read(original, 1, 4);
            foreach (int count in new[] { -1, int.MaxValue, 0, 3 }) {
                var raw = original.ExpandedData.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(valid.Properties.Items[0].ValueOffset), count);
                Reject(() => SequenceConnectionReader.Read(new("Bad.upk", raw), 1, 4), "Sequence invalid array count or leftover");
            }
            var missing = original.ExpandedData.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(missing.AsSpan(valid.Properties.Items[0].Offset), 16);
            Require(SequenceConnectionReader.Read(new("Missing.upk", missing), 1, 4).OutputLinks == null, "Sequence absent OutputLinks is not an empty array");
            var top = valid.Properties.Items[0];
            var duplicate = new byte[4].Concat(top.RawTag.ToArray()).Concat(top.RawTag.ToArray()).Concat(new byte[8]).ToArray();
            Reject(() => SequenceConnectionReader.Read(new("Duplicate.upk", SequenceFixture(variant.Item1, variant.Item2, duplicate)), 1, 4), "Sequence duplicate OutputLinks");
            var empty = new byte[4].Concat(top.RawTag.Span[..24].ToArray()).Concat(new byte[12]).ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(empty.AsSpan(20), 4);
            Require(SequenceConnectionReader.Read(new("Empty.upk", SequenceFixture(variant.Item1, variant.Item2, empty)), 1, 4).OutputLinks.Length == 0, "Sequence explicit empty OutputLinks");
            var pin0 = valid.OutputLinks[0];
            var description = pin0.Properties.Items.Single(t => t.Name.Text == "LinkDesc");
            foreach (int length in new[] { int.MinValue, -2, 0, 99 }) {
                var badString = original.ExpandedData.ToArray();
                BinaryPrimitives.WriteInt32LittleEndian(badString.AsSpan(description.ValueOffset), length);
                Reject(() => SequenceConnectionReader.Read(new("String.upk", badString), 1, 4), "Sequence malformed LinkDesc length");
            }
            var nested = pin0.Properties.Items.Single(t => t.Name.Text == "Links");
            foreach (int count in new[] { -1, int.MaxValue, 0, 3 }) {
                var raw = original.ExpandedData.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(nested.ValueOffset), count);
                Reject(() => SequenceConnectionReader.Read(new("Nested.upk", raw), 1, 4), "Sequence malformed nested Links");
            }
            var wrongType = original.ExpandedData.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(wrongType.AsSpan(pin0.Links[0].Properties.Items[0].Offset+8), 11);
            Reject(() => SequenceConnectionReader.Read(new("WrongType.upk", wrongType), 1, 4), "Sequence wrong LinkedOp tag type");
            var badIndex = original.ExpandedData.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(badIndex.AsSpan(top.Offset+20), 1);
            Reject(() => SequenceConnectionReader.Read(new("StaticArray.upk", badIndex), 1, 4), "Sequence unverified static array index");
        }
        Reject(() => SequenceConnectionReader.Read(new("Unverified.upk", SequenceFixture(490, 10, SequencePayload())), 1, 4), "Sequence exact variant dispatch");
    }

    static void SequenceCliTests(string scratch) {
        var root=Directory.CreateDirectory(Path.Combine(scratch,"seq")).FullName;
        var output=Path.Combine(root,"report.json");
        var input=Path.Combine(root,"Synthetic.upk");
        File.WriteAllBytes(input,SequenceFixture(490,9,SequencePayload()));
        string[] command=["sequencia","--raiz",root,"--arquivo","Synthetic.upk","--inicio","4"];
        Check(0,[..command,"--saida",output]);
        using var result=JsonDocument.Parse(File.ReadAllBytes(output));
        var row=result.RootElement.GetProperty("matches")[0];
        var pins=row.GetProperty("outputLinks");
        Require(row.GetProperty("serializedLinkCount").GetInt32()==2 && pins.GetArrayLength()==2,"CLI reports serialized pins");
        Require(pins[0].GetProperty("links")[0].GetProperty("target").GetString()=="Synthetic.Test","CLI resolves the positive target");
        Require(pins[0].GetProperty("links")[1].GetProperty("target").ValueKind==JsonValueKind.Null,"absent target");
        Require(pins[0].GetProperty("links")[0].GetProperty("status").GetString()=="missing-inputlinks-defaults-unobserved","CLI distinguishes an omitted input array");
        Require(pins[0].GetProperty("links")[1].GetProperty("status").GetString()=="missing-reference","CLI distinguishes a missing wire target");
        Require(row.GetProperty("variableLinks").ValueKind==JsonValueKind.Null && row.GetProperty("inputLinks").ValueKind==JsonValueKind.Null,"Missing serialized fields stay null");
        Require(pins[1].GetProperty("links").GetArrayLength()==0,"empty link array");
        Require(row.GetProperty("sourceSha256").GetString()==PackageTable.Hash(File.ReadAllBytes(input)),"physical hash");
        Check(1,[..command,"--saida",output]);
        Check(1,[..command,"--id","2"]);
        Check(1,[..command,"--id","0"]);
        Check(1,"sequencia","--raiz",root,"--arquivo","Synthetic.upk");
        Check(3,[..command,"--classe","SeqEvent_*"]);
        Check(0,[..command,"--classe","SeqAct_*","--id","1"]);
        File.WriteAllBytes(input,SequenceFixture(490,9,SequencePayload(2)));
        Check(2,command);
        // Compose two independent synthetic top-level field sets with one final terminator and tail.
        foreach(int index in new[]{0,2}) {
            byte[] withIO=[.. SequenceIOPayload()[..^9], .. SequencePayload(input:index)[4..]];
            File.WriteAllBytes(input,SequenceFixture(490,9,withIO));
            string report=Path.Combine(root,"io-"+index+".json");
            string summary=Check(index==0?0:2,[..command,"--saida",report]);
            var io=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(report));
            var operation=io.GetProperty("matches")[0];
            var wire=operation.GetProperty("outputLinks")[0].GetProperty("links")[0];
            Require(operation.GetProperty("inputLinks").GetArrayLength()==2 && wire.GetProperty("targetInputCount").GetInt32()==2,"Explicit inputs retained");
            var variables=operation.GetProperty("variableLinks");
            Require(variables[0].GetProperty("linkedVariables").GetArrayLength()==3 && variables[1].GetProperty("linkedVariables").GetArrayLength()==0,"Variable references and empty array survive output");
            Require(variables[0].GetProperty("linkedVariables")[0].GetProperty("reference").GetProperty("index").GetInt32()==-1,"Signed variable reference survives output");
            Require(wire.GetProperty("status").GetString()==(index==0?"in-range-serialized-array":"out-of-range-serialized-array"),"Explicit target pin bounds");
            Require(io.GetProperty("complete").GetBoolean()==(index==0) && io.GetProperty("errors").GetInt32()==(index==0?0:1),"Contradiction makes the report partial");
            Require(summary.Contains("wires=2") && summary.Contains("unresolved=1") && summary.Contains(index==0?"invalid=0":"invalid=1"),"Summary distinguishes contradictions and unknowns");
        }
    }
}
