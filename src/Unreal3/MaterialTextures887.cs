using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>Observed cooked 887/41 Material payload. Exposes signed texture
/// references only. Neither texture roles nor the stripped shader graph are inferred.</summary>
public static class MaterialTextures887
{
    public static int[] Read(PropertyPackage package, int id)
    {
        if (package.Version is not (887,41,false) || id <= 0 || id > package.Table.Exports.Length ||
            package.Table.Exports[id - 1].Kind != "Material")
            throw new InvalidDataException("Expected a local 887/41 Material");
        int[] references = Decode(package.ReadTagged(id, 4).NativeTail.Span);
        var table = package.Table;
        foreach (int reference in references)
        {
            if (reference == 0 || reference > table.Exports.Length || reference < -table.Imports.Length)
                throw new InvalidDataException("Invalid texture reference");
            string kind = reference > 0 ? table.Exports[reference - 1].Kind : table.Imports[-reference - 1].Kind;
            if (kind is not ("Texture2D" or "TextureCube"))
                throw new InvalidDataException($"Unsupported texture type {kind}");
        }
        return references;
    }

    internal static int[] Decode(ReadOnlySpan<byte> data)
    {
        static int Word(ReadOnlySpan<byte> bytes, int index) =>
            BinaryPrimitives.ReadInt32LittleEndian(bytes[(index * 4)..]);
        // 36/36 Material exports in SP_Crash_M3 share this prefix, counted reference
        // list, six flags, another count of 16-byte records and four-word trailer.
        // Its first trailer word differs between SP_Crash_M1, M3 and WallWalking_M.
        // Treat it as opaque. The last word may be set for masked geometry.
        int words = data.Length / 4;
        if (data.Length % 4 != 0 || words < 21 || Word(data, 0) != 1 || Word(data, 1) != 0 ||
            Word(data, 2) != 0 || Word(data, 3) is not (1 or 2) || Word(data, 8) is not (1 or 2) ||
            Word(data, words - 3) is < 0 or > 3 || Word(data, words - 2) != 0 ||
            Word(data, words - 1) is not (0 or 1))
            throw new InvalidDataException("Unsupported cooked material layout");
        int count = Word(data, 9);
        if (count < 0 || count > words - 21)
            throw new InvalidDataException("Invalid texture count");
        for (int i = 0; i < 6; i++)
            if (Word(data, 10 + count + i) is not (0 or 1))
                throw new InvalidDataException("Unexpected material flag");
        if (21L + count + 4L * Word(data, 16 + count) != words)
            throw new InvalidDataException("Invalid trailing material record count");
        int[] ids = new int[count];
        for (int i = 0; i < count; i++) ids[i] = Word(data, 10 + i);
        return ids;
    }
}
