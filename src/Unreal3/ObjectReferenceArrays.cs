using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>A caller-supplied schema assertion, never inferred from ArrayProperty or plausible integers.</summary>
public enum ObjectReferenceArrayInterpretation { Unknown, ConfirmedObjectReferences }

/// <summary>Ordinal and absolute expanded-package offset of one native signed reference. Zero remains zero.</summary>
public sealed record ObjectReferenceArrayItem(int Index, NativeObjectReference Reference, int Offset);

/// <summary>One explicitly interpreted tag. Property preserves its native names, type, static index and byte ranges.</summary>
public sealed record ObjectReferenceArray(PackageVersion Version, int ExportId, PropertyTag Property, ObjectReferenceArrayItem[] Items);

/// <summary>Decode an already tagged array only after the consumer has independently established its element schema.</summary>
public static class ObjectReferenceArrayReader {
    public static ObjectReferenceArray Read(PropertyPackage package, int exportId, PropertyTag tag,
        ObjectReferenceArrayInterpretation interpretation) {
        if (interpretation != ObjectReferenceArrayInterpretation.ConfirmedObjectReferences)
            throw new InvalidDataException("Object-reference array interpretation is unverified.");
        TaggedPropertySource.Require(package, exportId, tag);
        if (tag.Type.Text != "ArrayProperty" || tag.RawValue.Length < 4)
            throw new InvalidDataException("Expected a counted ArrayProperty for object references.");
        int count = BinaryPrimitives.ReadInt32LittleEndian(tag.RawValue.Span);
        if (count < 0 || 4L + 4L * count != tag.RawValue.Length)
            throw new InvalidDataException("Object-reference array count or byte extent is invalid.");
        var items = new ObjectReferenceArrayItem[count];
        for (int index = 0; index < count; index++) {
            int offset = checked(tag.ValueOffset + 4 + index * 4);
            int reference = BinaryPrimitives.ReadInt32LittleEndian(package.RawBytes.AsSpan(offset));
            if (reference < -package.Table.Imports.Length || reference > package.Table.Exports.Length)
                throw new InvalidDataException("Object-reference array reference out of range: " + reference);
            items[index] = new(index, new(reference), offset);
        }
        return new(package.Version, exportId, tag, items);
    }
}
