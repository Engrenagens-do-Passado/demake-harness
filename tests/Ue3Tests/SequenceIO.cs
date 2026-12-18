using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using helengine.demake.unreal3;
using helengine.demake.unreal3.Harness;

internal static partial class Program {
    static byte[] SequenceIOPayload(int inputRef = 1, int expectedRef = -1, int[] variableRefs = null, bool empty = false, bool absent = false) {
        byte[] Fields(Action<BinaryWriter> action) { using var s = new MemoryStream(); using var w = new BinaryWriter(s); action(w); w.Write(0L); return s.ToArray(); }
        void Tag(BinaryWriter w, int name, int type, byte[] data) { w.Write(name); w.Write(0); w.Write(type); w.Write(0); w.Write(data.Length); w.Write(0); w.Write(data); }
        byte[] Array(params byte[][] elements) { using var s = new MemoryStream(); using var w = new BinaryWriter(s); w.Write(elements.Length); foreach (var e in elements) w.Write(e); return s.ToArray(); }
        byte[] Refs(int[] refs) { using var s = new MemoryStream(); using var w = new BinaryWriter(s); w.Write(refs.Length); foreach (int r in refs) w.Write(r); return s.ToArray(); }
        byte[] Description() { using var s = new MemoryStream(); using var w = new BinaryWriter(s); w.Write(3); w.Write("In\0"u8); return s.ToArray(); }
        byte[] input = Fields(w => { Tag(w, 8, 9, BitConverter.GetBytes(inputRef)); Tag(w, 12, 13, Description()); Tag(w, 16, 17, [9, 7, 5]); });
        byte[] variables = Fields(w => { Tag(w, 21, 9, BitConverter.GetBytes(expectedRef)); Tag(w, 20, 6, Refs(variableRefs ?? [-1, 0, 1])); Tag(w, 16, 17, [8, 6]); });
        byte[] fields = Fields(w => {
            if (!absent) { Tag(w, 18, 6, empty ? Array() : Array(input, Fields(_ => { })));
                Tag(w, 19, 6, empty ? Array() : Array(variables, Fields(w => Tag(w, 20, 6, Refs([]))))); }
        });
        return new byte[4].Concat(fields).Concat(new byte[] { 101 }).ToArray();
    }

    static void SequenceIOTests() {
        foreach (var v in new[] { (490, 9), (536, 43), (576, 21), (727, 75), (740, 26), (801, 30), (887, 41) }) {
            PropertyPackage Package(byte[] bytes) => new("Synthetic.upk", SequenceFixture(v.Item1, v.Item2, bytes));
            SequenceConnections Read(byte[] bytes) => SequenceConnectionReader.Read(Package(bytes), 1, 4);
            var package = Package(SequenceIOPayload());
            var op = SequenceConnectionReader.Read(package, 1, 4);
            Require(op.OutputLinks == null && op.InputLinks.Length == 2 && op.VariableLinks.Length == 2, "Independent optional Sequence arrays");
            Require(op.InputLinks[0].Index == 0 && op.InputLinks[1].Index == 1 && op.VariableLinks[1].Index == 1, "Native input and variable pin ordinals");
            Require(op.InputLinks[0].LinkDesc == "In" && op.InputLinks[0].LinkedOp.Index == 1 && op.InputLinks[1].LinkedOp == null && op.InputLinks[1].LinkDesc == null, "Optional input description and reference");
            Require(op.VariableLinks[0].ExpectedType.Index == -1 && op.VariableLinks[1].ExpectedType == null, "Signed ExpectedType and absent field");
            var refs = op.VariableLinks[0].LinkedVariables;
            Require(refs.Select(r => r.Index).SequenceEqual(new[] { 0, 1, 2 }) && refs.Select(r => r.Reference.Index).SequenceEqual(new[] { -1, 0, 1 }), "LinkedVariables indices and signed references including null");
            Require(refs.All(r => BinaryPrimitives.ReadInt32LittleEndian(package.ExpandedData.Span[r.Offset..]) == r.Reference.Index), "LinkedVariables offsets reproduce original bytes");
            Require(op.VariableLinks[1].LinkedVariables.Length == 0 && op.InputLinks[1].Properties.Items.Length == 0, "Explicit empty nested data");
            var missingVariables = package.ExpandedData.ToArray();
            var linkedVariablesTag = op.VariableLinks[0].Properties.Items.Single(t => t.Name.Text == "LinkedVariables");
            BinaryPrimitives.WriteInt32LittleEndian(missingVariables.AsSpan(linkedVariablesTag.Offset), 16);
            Require(SequenceConnectionReader.Read(new("MissingVariables.upk", missingVariables), 1, 4).VariableLinks[0].LinkedVariables == null, "Absent LinkedVariables is not an empty reference array");
            Require(op.InputLinks[0].Properties.Items.Single(t => t.Name.Text == "Unknown").RawValue.Span.SequenceEqual(new byte[] { 9, 7, 5 }) && op.VariableLinks[0].Properties.Items.Single(t => t.Name.Text == "Unknown").RawValue.Span.SequenceEqual(new byte[] { 8, 6 }), "Opaque input and variable fields preserved");
            Require(op.Properties.NativeTail.Span.SequenceEqual(new byte[] { 101 }) && op.VariableLinks.All(p => p.Properties.NativeTail.IsEmpty), "IO native tail ownership");
            var absent = Read(SequenceIOPayload(absent: true)); var empty = Read(SequenceIOPayload(empty: true));
            Require(absent.InputLinks == null && absent.VariableLinks == null && empty.InputLinks.Length == 0 && empty.VariableLinks.Length == 0, "Absent versus empty IO arrays");
            var old = new SequenceConnections(1, op.Properties, null); var (exportId, fields, outputs) = old;
            Require(exportId == 1 && fields == op.Properties && outputs == null && old.InputLinks == null && old.VariableLinks == null, "Original positional constructor and deconstruction remain compatible");
            string Status(int? target, int? input, SequenceConnections destination) => SequenceQuery.InputStatus(new(0, op.Properties, target.HasValue ? new(target.Value) : null, input), _ => destination.InputLinks?.Length, out _, out _);
            Require(Status(1, 0, op) == "in-range-serialized-array" && Status(1, 1, op) == "in-range-serialized-array", "Destination index inside explicit serialized array");
            Require(Status(1, 2, op) == "out-of-range-serialized-array" && Status(1, 0, empty) == "out-of-range-serialized-array", "Destination index outside explicit or empty array");
            Require(Status(1, 0, absent) == "missing-inputlinks-defaults-unobserved", "Absent target InputLinks cannot validate or reject an index");
            Require(Status(-1, 0, op) == "import-unresolved" && Status(0, 0, op) == "null-reference", "Imported and null targets stay distinct");
            Require(Status(null, 0, op) == "missing-reference" && Status(1, null, op) == "missing-index" && Status(1, -1, op) == "invalid-negative-index", "Missing and invalid wire fields stay explicit");
            Require(SequenceQuery.InputStatus(new(0, op.Properties, new(1), 0), _ => throw new InvalidDataException("Synthetic read failure"), out _, out var readError) == "target-read-failed" && readError == "Synthetic read failure", "Destination read failures remain visible");
            foreach (int r in new[] { -2, 2 }) {
                Reject(() => Read(SequenceIOPayload(inputRef: r)), "Input LinkedOp reference bounds");
                Reject(() => Read(SequenceIOPayload(expectedRef: r)), "ExpectedType reference bounds");
                Reject(() => Read(SequenceIOPayload(variableRefs: [r])), "LinkedVariables reference bounds");
            }
            foreach (var tag in new[] { op.Properties.Items[0], op.Properties.Items[1], op.VariableLinks[0].Properties.Items.Single(t => t.Name.Text == "LinkedVariables") }) {
                foreach (int count in new[] { -1, 0, int.MaxValue }) {
                    var bad = package.ExpandedData.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(tag.ValueOffset), count);
                    Reject(() => SequenceConnectionReader.Read(new("Bad.upk", bad), 1, 4), "IO malformed array count or trailing bytes");
                }
                var wrongType = package.ExpandedData.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(wrongType.AsSpan(tag.Offset + 8), 17);
                Reject(() => SequenceConnectionReader.Read(new("WrongType.upk", wrongType), 1, 4), "IO wrong recognized array type");
            }
            var expected = op.VariableLinks[0].Properties.Items.Single(t => t.Name.Text == "ExpectedType");
            var invalidExpected = package.ExpandedData.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(invalidExpected.AsSpan(expected.Offset + 8), 11);
            Reject(() => SequenceConnectionReader.Read(new("WrongExpected.upk", invalidExpected), 1, 4), "ExpectedType must use demonstrated ObjectProperty encoding");
            var top = op.Properties.Items[0];
            var duplicate = new byte[4].Concat(top.RawTag.ToArray()).Concat(top.RawTag.ToArray()).Concat(new byte[8]).ToArray();
            Reject(() => Read(duplicate), "Duplicate InputLinks rejected");
        }
        Reject(() => SequenceConnectionReader.Read(new("Unverified.upk", SequenceFixture(490, 10, SequenceIOPayload())), 1, 4), "Unverified IO variant is explicit");
    }
}
