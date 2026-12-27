using System.Buffers.Binary;
using System.Text;

namespace helengine.demake.unreal3;

public enum TaggedStructInterpretation { Unknown, ConfirmedTaggedProperties }
public sealed record NativeDelegate(NativeObjectReference Object, NativeName Function, int ObjectOffset, int FunctionOffset);

/// <summary>Explicit typed values from original tagged buffers. No native struct layout or UI semantics are inferred.</summary>
public static class TaggedPropertyValueReader {
    public static string ReadString(PropertyPackage package, int exportId, PropertyTag tag) {
        TaggedPropertySource.Require(package, exportId, tag);
        if (tag.Type.Text != "StrProperty") throw new InvalidDataException("Expected StrProperty.");
        return DecodeString(tag.RawValue.Span);
    }

    internal static string DecodeString(ReadOnlySpan<byte> data) {
        if (data.Length < 4) throw new InvalidDataException("Truncated FString length.");
        int count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count == 0 && data.Length == 4) return "";
        long bytes = count < 0 ? -(long)count * 2 : count;
        if (bytes <= 0 || bytes != data.Length - 4) throw new InvalidDataException("Invalid FString byte extent.");
        if (count > 0) {
            if (data[^1] != 0) throw new InvalidDataException("Unterminated FString.");
            return Encoding.Latin1.GetString(data[4..^1]);
        }
        if (data[^1] != 0 || data[^2] != 0) throw new InvalidDataException("Unterminated UTF-16 FString.");
        try { return new UnicodeEncoding(false, false, true).GetString(data[4..^2]); }
        catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid FString UTF-16.", error); }
    }

    public static NativeDelegate ReadDelegate(PropertyPackage package, int exportId, PropertyTag tag) {
        TaggedPropertySource.Require(package, exportId, tag);
        if (tag.Type.Text != "DelegateProperty" || tag.RawValue.Length != 12)
            throw new InvalidDataException("Expected 12-byte DelegateProperty.");
        int reference = BinaryPrimitives.ReadInt32LittleEndian(tag.RawValue.Span);
        RequireReference(package, reference);
        int functionOffset = tag.ValueOffset + 4;
        var name = new NativeName(BinaryPrimitives.ReadInt32LittleEndian(tag.RawValue.Span[4..]),
            BinaryPrimitives.ReadInt32LittleEndian(tag.RawValue.Span[8..]),
            LeTables.ReadName(package.NameArray, package.RawBytes, functionOffset));
        return new(new(reference), name, tag.ValueOffset, functionOffset);
    }

    public static TaggedProperties ReadTaggedStruct(PropertyPackage package, int exportId, PropertyTag tag,
        TaggedStructInterpretation interpretation) {
        if (interpretation != TaggedStructInterpretation.ConfirmedTaggedProperties)
            throw new InvalidDataException("Tagged struct interpretation is unverified.");
        TaggedPropertySource.Require(package, exportId, tag);
        if (tag.Type.Text != "StructProperty" || tag.StructType == null)
            throw new InvalidDataException("Expected StructProperty with explicit struct type.");
        int end = checked(tag.ValueOffset + tag.RawValue.Length);
        var result = TaggedPropertyReader.Read(package.RawBytes, package.NameArray, package.Version, tag.ValueOffset, end);
        if (result.End != end) throw new InvalidDataException("Unconsumed bytes in explicitly tagged struct.");
        foreach (var item in result.Items) if (item.Value is NativeObjectReference reference) RequireReference(package, reference.Index);
        return result;
    }

    /// <summary>Read a verified array of tagged structs. The caller must establish the element schema separately.</summary>
    public static TaggedProperties[] ReadTaggedStructArray(PropertyPackage package,int exportId,PropertyTag tag,
        TaggedStructInterpretation interpretation) {
        if(interpretation!=TaggedStructInterpretation.ConfirmedTaggedProperties)
            throw new InvalidDataException("Tagged array element interpretation is unverified.");
        TaggedPropertySource.Require(package,exportId,tag);
        var rows=TaggedStructRows.Read(package,tag);
        foreach(var row in rows)foreach(var item in row.Items)
            if(item.Value is NativeObjectReference reference)RequireReference(package,reference.Index);
        return rows;
    }

    static void RequireReference(PropertyPackage package, int reference) {
        if (reference < -package.Table.Imports.Length || reference > package.Table.Exports.Length)
            throw new InvalidDataException("Tagged value reference out of range: " + reference);
    }
}

internal static class TaggedPropertySource {
    internal static void Require(PropertyPackage package, int exportId, PropertyTag tag) {
        ArgumentNullException.ThrowIfNull(package); ArgumentNullException.ThrowIfNull(tag);
        if (exportId <= 0 || exportId > package.Table.Exports.Length) throw new InvalidDataException("Tagged value export ID out of range.");
        var export = package.Table.Exports[exportId - 1]; long end = (long)export.Offset + export.Bytes;
        if (tag.Offset < export.Offset || tag.ValueOffset < tag.Offset || tag.Offset >= end || tag.ValueOffset > end || tag.RawValue.Length > end - tag.ValueOffset)
            throw new InvalidDataException("Tag is outside the selected export.");
        var actual = TaggedPropertyReader.Read(package.RawBytes, package.NameArray, package.Version, tag.Offset, (int)end).Items.FirstOrDefault();
        if (actual == null || actual != tag) throw new InvalidDataException("Tag does not originate from this package/export buffer.");
    }
}
