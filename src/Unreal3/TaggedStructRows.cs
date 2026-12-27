using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>Only for arrays whose element type is already known to be a tagged struct.</summary>
internal static class TaggedStructRows {
    internal static TaggedProperties[] Read(PropertyPackage package, PropertyTag tag) =>
        Read(package.RawBytes, package.NameArray, package.Version, tag);

    internal static TaggedProperties[] Read(byte[] buffer, string[] names, PackageVersion version, PropertyTag tag) {
        if(tag.ValueOffset<0 || tag.RawValue.Length>buffer.Length-tag.ValueOffset ||
           !tag.RawValue.Equals(buffer.AsMemory(tag.ValueOffset,tag.RawValue.Length)))
            throw new InvalidDataException("Array is not a slice of this buffer.");
        if (tag.Type.Text != "ArrayProperty" || tag.RawValue.Length < 4)
            throw new InvalidDataException("Invalid tagged struct array " + tag.Name.Text);
        int count = BinaryPrimitives.ReadInt32LittleEndian(tag.RawValue.Span);
        int pos = checked(tag.ValueOffset + 4), end = checked(tag.ValueOffset + tag.RawValue.Length);
        if (count < 0 || count > (end - pos) / 8)
            throw new InvalidDataException("Invalid tagged struct array count " + tag.Name.Text);
        var result = new TaggedProperties[count];
        for (int index = 0; index < count; index++) {
            var fields = TaggedPropertyReader.Read(buffer, names, version, pos, end);
            result[index] = fields with { NativeTail = ReadOnlyMemory<byte>.Empty };
            pos = fields.End;
        }
        if (pos != end) throw new InvalidDataException("Unconsumed tagged struct array bytes " + tag.Name.Text);
        return result;
    }
}
