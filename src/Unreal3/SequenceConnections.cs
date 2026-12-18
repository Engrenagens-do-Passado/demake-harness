using System.Buffers.Binary;
using System.Text;

namespace helengine.demake.unreal3;

/// <summary>Serialized connection only. Null denotes an absent tag, never an inferred default.</summary>
public sealed record SequenceLink(int Index, TaggedProperties Properties, NativeObjectReference? LinkedOp, int? InputLinkIdx);
/// <summary>Array order is retained as a native pin index, not an execution order.</summary>
public sealed record SequenceOutputLink(int Index, TaggedProperties Properties, string? LinkDesc,
    NativeObjectReference? LinkedOp, int? InputLinkIdx, SequenceLink[]? Links);
public sealed record SequenceConnections(int ExportId, TaggedProperties Properties, SequenceOutputLink[]? OutputLinks);

/// <summary>Reads only explicitly selected tagged Sequence/Kismet fields. Does not identify classes or infer prefixes.</summary>
public static class SequenceConnectionReader {
    public static SequenceConnections Read(PropertyPackage package, int exportId, int propertyStartOffset) {
        RequireVariant(package.Version);
        var properties = package.ReadTagged(exportId, propertyStartOffset);
        var output = Single(properties, "OutputLinks");
        return new(exportId, properties, output == null ? null : ReadOutputs(package, output));
    }

    static void RequireVariant(PackageVersion version) {
        if (version is not ((490,9,false) or (536,43,false) or (576,21,false) or (727,75,false) or (740,26,false) or (801,30,false) or (887,41,false)))
            throw new InvalidDataException("Unverified Sequence connection layout " + version);
    }

    static PropertyTag? Single(TaggedProperties fields, string name) {
        var matches = fields.Items.Where(t => t.Name.Text == name).ToArray();
        if (matches.Length > 1 || matches.Any(t => t.ArrayIndex != 0))
            throw new InvalidDataException("Ambiguous Sequence field " + name);
        return matches.SingleOrDefault();
    }

    static T? Scalar<T>(TaggedProperties fields, string name, string type) where T : class {
        var tag = Single(fields, name);
        if (tag == null) return null;
        if (tag.Type.Text != type || tag.Value is not T value)
            throw new InvalidDataException("Invalid Sequence field " + name + " type " + tag.Type.Text);
        return value;
    }

    static int? Input(TaggedProperties fields) {
        var tag = Single(fields, "InputLinkIdx");
        if (tag == null) return null;
        if (tag.Type.Text != "IntProperty" || tag.Value is not int value || value < 0)
            throw new InvalidDataException("Invalid Sequence InputLinkIdx");
        return value;
    }

    static NativeObjectReference? Reference(PropertyPackage package, TaggedProperties fields) {
        var value = Scalar<NativeObjectReference>(fields, "LinkedOp", "ObjectProperty");
        if (value != null && (value.Index < -package.Table.Imports.Length || value.Index > package.Table.Exports.Length))
            throw new InvalidDataException("Sequence LinkedOp reference out of range: " + value.Index);
        return value;
    }

    static TaggedProperties[] StructArray(PropertyPackage package, PropertyTag tag) {
        if (tag.Type.Text != "ArrayProperty" || tag.RawValue.Length < 4)
            throw new InvalidDataException("Invalid Sequence array " + tag.Name.Text);
        int count = BinaryPrimitives.ReadInt32LittleEndian(tag.RawValue.Span);
        int pos = checked(tag.ValueOffset + 4), end = checked(tag.ValueOffset + tag.RawValue.Length);
        if (count < 0 || count > (end - pos) / 8)
            throw new InvalidDataException("Invalid Sequence array count " + tag.Name.Text);
        var result = new TaggedProperties[count];
        for (int index = 0; index < count; index++) {
            var fields = TaggedPropertyReader.Read(package.RawBytes, package.NameArray, package.Version, pos, end);
            result[index] = fields with { NativeTail = ReadOnlyMemory<byte>.Empty };
            pos = fields.End;
        }
        if (pos != end) throw new InvalidDataException("Unconsumed Sequence array bytes " + tag.Name.Text);
        return result;
    }

    static string? Description(TaggedProperties fields) {
        var tag = Single(fields, "LinkDesc");
        if (tag == null) return null;
        var data = tag.RawValue.Span;
        if (tag.Type.Text != "StrProperty" || data.Length < 4)
            throw new InvalidDataException("Invalid Sequence LinkDesc");
        int count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count == 0 && data.Length == 4) return "";
        long bytes = count < 0 ? -(long)count * 2 : count;
        if (bytes <= 0 || bytes != data.Length - 4)
            throw new InvalidDataException("Invalid Sequence LinkDesc string length");
        if (count > 0) {
            if (data[^1] != 0) throw new InvalidDataException("Unterminated Sequence LinkDesc");
            return Encoding.Latin1.GetString(data[4..^1]);
        }
        if (data[^1] != 0 || data[^2] != 0) throw new InvalidDataException("Unterminated Sequence LinkDesc");
        try { return new UnicodeEncoding(false, false, true).GetString(data[4..^2]); }
        catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid Sequence LinkDesc UTF-16", error); }
    }

    static SequenceOutputLink[] ReadOutputs(PropertyPackage package, PropertyTag tag) =>
        StructArray(package, tag).Select((fields, index) => {
            var links = Single(fields, "Links");
            return new SequenceOutputLink(index, fields, Description(fields), Reference(package, fields), Input(fields),
                links == null ? null : StructArray(package, links).Select((wire, wireIndex) =>
                    new SequenceLink(wireIndex, wire, Reference(package, wire), Input(wire))).ToArray());
        }).ToArray();
}
