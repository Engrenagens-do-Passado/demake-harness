using System.Buffers.Binary;
namespace helengine.demake.unreal3;

public sealed partial class StaticMeshLod {
    /// <summary>Verified 740/26 LE subset. Full collision nodes, internal revision 18, one cooked LOD, fragmented sections, one to three half-UV sets and absent, one-to-one or byte-identical repeated color planes. Source bytes and trailing native data remain intact.</summary>
    internal static StaticMeshLod Read740(ReadOnlyMemory<byte> data, int nativeOrigin, Predicate<int>? verifiedBody = null) {
        int pos = 0;
        void Need(long n) {
            if (n < 0 || pos < 0 || n > data.Length - pos)
                throw new InvalidDataException("740 StaticMesh boundary at " + pos);
        }
        int I() {
            Need(4);
            int value = BinaryPrimitives.ReadInt32LittleEndian(data.Span[pos..]);
            pos += 4;
            return value;
        }
        byte B() {
            Need(1);
            return data.Span[pos++];
        }
        void Skip(long n) {
            Need(n);
            pos = checked(pos + (int)n);
        }
        void Require(bool ok, string reason) {
            if (!ok)
                throw new InvalidDataException("740 StaticMesh " + reason + " at " + pos);
        }
        int Count(int maximum, string name) {
            int n = I();
            Require(n >= 0 && n <= maximum, name + " count");
            return n;
        }
        (int Offset, int Count) Bulk(int width, int? expected = null) {
            Require(I() == width, "bulk width");
            int n = Count(10000000, "bulk");
            Require(!expected.HasValue || n == expected, "bulk count");
            int start = pos;
            Skip((long)n * width);
            return (start, n);
        }
        Require(nativeOrigin >= 0, "negative native origin");
        for (int component = 0; component < 7; component++) {
            float f = BitConverter.Int32BitsToSingle(I());
            Require(float.IsFinite(f) && (component < 3 || f >= 0), "invalid bounds");
        }
        int body = I();
        Require(body == 0 || (body > 0 && verifiedBody?.Invoke(body) == true), "invalid or unbound BodySetup reference");
        Bulk(32);
        Bulk(8);
        Require(I() == 18, "internal version");
        Require(I() == 1, "only one LOD verified");
        int rawFlags = I(), rawCount = I(), rawSize = I(), rawOffset = I();
        Require(rawFlags == 0 && rawCount == 0 && rawSize == 0, "nonempty raw triangle bulk unsupported");
        Require((long)rawOffset == (long)nativeOrigin + pos, "raw bulk absolute offset");
        int sectionCount = Count(256, "section");
        Require(sectionCount > 0, "empty sections");
        var sections = new StaticMeshSection[sectionCount];
        var ranges = new (int Min, int Max)[sectionCount];
        for (int section = 0; section < sectionCount; section++) {
            int start = pos, material = I(), collision = I(), oldCollision = I(), shadow = I(), first = I(), triangles = I(), min = I(), max = I(), marker = I();
            Require(collision is 0 or 1 && oldCollision is 0 or 1 && shadow is 0 or 1, "section flags");
            // The suffix marker is retained in RawRecord; no meaning or ordinal is assigned.
            int fragments = Count(4096, "fragment");
            for (int fragment = 0; fragment < fragments; fragment++) {
                int index = I(), count = I();
                Require(index >= first && count >= 0 && (long)index + 3L * count <= (long)first + 3L * triangles, "fragment range");
            }
            Require(B() == 0, "platform section data unsupported");
            Require(first >= 0 && triangles >= 0 && min >= 0 && max >= min, "section ranges");
            ranges[section] = (min, max);
            sections[section] = new(material, first, triangles, data.Slice(start, pos - start));
        }
        Require(I() == 12, "position stride");
        int vertices = Count(65536, "vertex");
        Require(vertices > 0, "empty vertices");
        var positions = Bulk(12, vertices);
        for (int index = 0; index < vertices * 3; index++)
            Require(float.IsFinite(BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.Span[(positions.Offset + index * 4)..]))), "nonfinite position");
        int sets = I(), stride = I(), attributeCount = I(), full = I();
        Require(sets is >= 1 and <= 3 && stride == 8 + 4 * sets && attributeCount == vertices && full == 0, $"unverified attributes UV{sets} stride{stride} count{attributeCount}/{vertices} precision{full}");
        var attributes = Bulk(stride, vertices);
        for (int vertex = 0; vertex < vertices; vertex++)
        for (int component = 0; component < 2 * sets; component++)
            Require(Half.IsFinite(BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(data.Span[(attributes.Offset + vertex * stride + 8 + component * 2)..]))), "nonfinite UV");
        int colorStride = I(), colorCount = I();
        ReadOnlyMemory<byte> colors = ReadOnlyMemory<byte>.Empty;
        if (colorCount != 0) {
            Require(colorStride == 4 && (colorCount == vertices || colorCount == 2 * vertices), $"unverified color extent stride{colorStride} count{colorCount}/{vertices}");
            var color = Bulk(4, colorCount);
            colors = data.Slice(color.Offset, color.Count * 4);
            if (colorCount != vertices) {
                // Preserve both copies. A second distinct plane needs a selection
                // rule we do not yet know, so do not expose arbitrary vertex colors.
                int plane = checked(vertices * 4);
                Require(colors.Span[..plane].SequenceEqual(colors.Span[plane..]), "distinct vertex color planes");
            }
        }
        else
            Require(colorStride is 0 or 4, "empty color stride");
        Require(I() == vertices, "LOD vertex count");
        var primary = Bulk(2);
        Require(primary.Count > 0 && primary.Count % 3 == 0, "primary triangles");
        var indices = new ushort[primary.Count];
        int prefix = 0;
        for (int index = 0; index < indices.Length; index++) {
            ushort v = BinaryPrimitives.ReadUInt16LittleEndian(data.Span[(primary.Offset + index * 2)..]);
            Require(v < vertices, "index outside vertices");
            indices[index] = v;
            prefix = Math.Max(prefix, v + 1);
        }
        int covered = 0;
        foreach (var pair in sections.Select((section, index) => (section, index)).OrderBy(pair => pair.section.FirstIndex)) {
            var section = pair.section;
            Require(section.FirstIndex == covered && section.Triangles <= (primary.Count - covered) / 3, "section coverage");
            int end = checked(covered + section.Triangles * 3);
            var range = ranges[pair.index];
            Require(range.Max < vertices, "section vertex bounds");
            for (int index = covered; index < end; index++)
                Require(indices[index] >= range.Min && indices[index] <= range.Max, "section index outside declared bounds");
            covered = end;
        }
        Require(covered == primary.Count, "sections omit primary indices");
        return new(data, vertices, prefix, sets, stride, false, sections, indices, positions.Offset, attributes.Offset, primary.Offset, pos, 8, colors);
    }
}
