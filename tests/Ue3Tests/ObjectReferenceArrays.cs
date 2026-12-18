using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static partial class Program {
    static byte[] ObjectArrayPayload(int[] references, int staticIndex = 0) {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write(0); w.Write(5); w.Write(0); w.Write(6); w.Write(0); w.Write(4 + references.Length * 4); w.Write(staticIndex);
        w.Write(references.Length); foreach (int reference in references) w.Write(reference);
        w.Write(0L); w.Write((byte)101); return s.ToArray();
    }
    static void ObjectReferenceArrayTests() {
        TaggedValueTests();
        foreach (var v in new[] { (490, 9), (490, 10), (536, 43), (576, 21), (727, 75), (740, 26), (801, 30), (887, 41) }) {
            var source = SequenceFixture(v.Item1, v.Item2, ObjectArrayPayload([-1, 0, 1, -1], 3));
            var package = new PropertyPackage("Synthetic.upk", source);
            var properties = package.ReadTagged(1, 4); var tag = properties.Items[0];
            var result = ObjectReferenceArrayReader.Read(package, 1, tag, ObjectReferenceArrayInterpretation.ConfirmedObjectReferences);
            Require(result.ExportId == 1 && result.Version == package.Version && ReferenceEquals(result.Property, tag), "Object array retains provenance tag and variant");
            Require(result.Property.ArrayIndex == 3 && result.Property.Type.Text == "ArrayProperty" && result.Property.Name.Text == "OutputLinks", "Native type and static property index retained");
            Require(result.Items.Select(x => x.Index).SequenceEqual(new[] { 0, 1, 2, 3 }) && result.Items.Select(x => x.Reference.Index).SequenceEqual(new[] { -1, 0, 1, -1 }), "Signed references preserve order, duplicates and zero");
            Require(result.Items.All(x => x.Offset == tag.ValueOffset + 4 + x.Index * 4 && BinaryPrimitives.ReadInt32LittleEndian(package.ExpandedData.Span[x.Offset..]) == x.Reference.Index), "Item offsets reproduce original package bytes");
            Require(properties.NativeTail.Span.SequenceEqual(new byte[] { 101 }), "Object array does not consume native tail");
            Reject(() => ObjectReferenceArrayReader.Read(package, 1, tag, ObjectReferenceArrayInterpretation.Unknown), "Unknown schema is rejected even for plausible references");
            Reject(() => ObjectReferenceArrayReader.Read(package, 1, tag, (ObjectReferenceArrayInterpretation)99), "Unknown enum value rejected");
            Reject(() => ObjectReferenceArrayReader.Read(package, 0, tag, ObjectReferenceArrayInterpretation.ConfirmedObjectReferences), "Invalid selected export");
            Reject(() => ObjectReferenceArrayReader.Read(package, 2, tag, ObjectReferenceArrayInterpretation.ConfirmedObjectReferences), "Export beyond table");
            var other = new PropertyPackage("Other.upk", source.ToArray());
            Reject(() => ObjectReferenceArrayReader.Read(other, 1, tag, ObjectReferenceArrayInterpretation.ConfirmedObjectReferences), "Copied identical package does not own original tag memory");
            Reject(() => ObjectReferenceArrayReader.Read(package, 1, tag with { RawValue = tag.RawValue.ToArray() }, ObjectReferenceArrayInterpretation.ConfirmedObjectReferences), "Detached copied raw value rejected");
            Reject(() => ObjectReferenceArrayReader.Read(package, 1, tag with { ArrayIndex = 0 }, ObjectReferenceArrayInterpretation.ConfirmedObjectReferences), "Forged tag metadata rejected");
            Reject(() => ObjectReferenceArrayReader.Read(package, 1, tag with { Offset = -1 }, ObjectReferenceArrayInterpretation.ConfirmedObjectReferences), "Out-of-export property offset rejected");
            Reject(() => ObjectReferenceArrayReader.Read(package, 1, tag with { ValueOffset = int.MaxValue }, ObjectReferenceArrayInterpretation.ConfirmedObjectReferences), "Out-of-export value offset rejected");
            foreach (int badCount in new[] { -1, 0, 3, int.MaxValue }) {
                var bad = source.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(tag.ValueOffset), badCount);
                var p = new PropertyPackage("Count.upk", bad);
                Reject(() => ObjectReferenceArrayReader.Read(p, 1, p.ReadTagged(1, 4).Items[0], ObjectReferenceArrayInterpretation.ConfirmedObjectReferences), "Invalid count, trailing bytes or oversized count rejected");
            }
            foreach (int badReference in new[] { -2, 2 }) {
                var p = new PropertyPackage("Reference.upk", SequenceFixture(v.Item1, v.Item2, ObjectArrayPayload([badReference])));
                Reject(() => ObjectReferenceArrayReader.Read(p, 1, p.ReadTagged(1, 4).Items[0], ObjectReferenceArrayInterpretation.ConfirmedObjectReferences), "Reference bounds against same native table");
            }
            var wrongType = source.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(wrongType.AsSpan(tag.Offset + 8), 17);
            var wrong = new PropertyPackage("Wrong.upk", wrongType);
            Reject(() => ObjectReferenceArrayReader.Read(wrong, 1, wrong.ReadTagged(1, 4).Items[0], ObjectReferenceArrayInterpretation.ConfirmedObjectReferences), "Opaque nonarray tag rejected");
            var empty = new PropertyPackage("Empty.upk", SequenceFixture(v.Item1, v.Item2, ObjectArrayPayload([])));
            Require(ObjectReferenceArrayReader.Read(empty, 1, empty.ReadTagged(1, 4).Items[0], ObjectReferenceArrayInterpretation.ConfirmedObjectReferences).Items.Length == 0, "Explicit empty array retained");
            var absent = new PropertyPackage("Absent.upk", SequenceFixture(v.Item1, v.Item2, new byte[12]));
            Require(absent.ReadTagged(1, 4).Items.Length == 0, "Missing property remains absent rather than synthesized array");
        }
        // Existing Kismet's independently confirmed nested reference array exercises the same decoder.
        var nested = new PropertyPackage("Nested.upk", SequenceFixture(490, 9, SequenceIOPayload()));
        var kismet = SequenceConnectionReader.Read(nested, 1, 4);
        var nestedTag = kismet.VariableLinks[0].Properties.Items.Single(t => t.Name.Text == "LinkedVariables");
        var nestedResult = ObjectReferenceArrayReader.Read(nested, 1, nestedTag, ObjectReferenceArrayInterpretation.ConfirmedObjectReferences);
        Require(nestedResult.Items.Select(x => x.Reference.Index).SequenceEqual(kismet.VariableLinks[0].LinkedVariables.Select(x => x.Reference.Index)), "Nested tags use the shared confirmed decoder contract");
    }
}
