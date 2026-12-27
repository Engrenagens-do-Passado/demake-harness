using System.Buffers.Binary;
using System.Numerics;
namespace helengine.demake.unreal3;

/// <summary>Separate 727/75 LE inspection profile. The normal StaticMeshPackage gate remains unchanged.</summary>
public sealed class StaticMesh727Inspection {
    readonly PropertyPackage Package;
    public PackageTable Table => Package.Table;
    public StaticMesh727Inspection(string file, byte[] bytes) {
        RequireVersion(PackageVersion.Read(bytes));
        Package = new(file, bytes);
    }
    internal static void RequireVersion(PackageVersion version) {
        if (version != new PackageVersion(727, 75, false))
            throw new InvalidDataException("Unverified 727 inspection variant " + version);
    }
    public StaticMesh727InspectionResult Read(int id, StaticMesh727PositionInterpretation interpretation = StaticMesh727PositionInterpretation.Unspecified) {
        if (id < 1 || id > Table.Exports.Length || Table.Exports[id - 1].Kind != "StaticMesh")
            throw new InvalidDataException("StaticMesh export required");
        var properties = Package.ReadTagged(id, 4);
        bool Body(int body) => body > 0 && body <= Table.Exports.Length && Table.Exports[body - 1].Kind == "RB_BodySetup" && Table.Exports[body - 1].Parent == id;
        var result = ReadNative(properties.NativeTail, properties.End, interpretation, Body);
        foreach (var section in result.Lod.Sections)
        if (section.Material < -Table.Imports.Length || section.Material > Table.Exports.Length)
            throw new InvalidDataException("727 material outside package tables");
        return new(new(id, Table.ObjectPath(id), properties, Package.ExportBytes(id), result.Lod), result.Evidence);
    }
    /// <summary>Requires one self-addressed empty raw-triangle header and one or two declared LODs. Only LOD0 is read; collision and further LODs remain opaque.</summary>
    internal static int Header(ReadOnlySpan<byte> data, int nativeOrigin) {
        if (nativeOrigin < 0)
            throw new InvalidDataException("Negative 727 native origin");
        int match = -1;
        for (int at = 32; at + 28 <= data.Length; at++) {
            if (Word(data, at) != 19 || Word(data, at + 4) is not (1 or 2) || Word(data, at + 8) != 0 || Word(data, at + 12) != 0 || Word(data, at + 16) != 0 || (long)Word(data, at + 20) != (long)nativeOrigin + at + 24 || Word(data, at + 24) is < 1 or > 256)
                continue;
            if (match != -1)
                throw new InvalidDataException("Ambiguous 727 self-addressed LOD header");
            match = at;
        }
        if (match < 0)
            throw new InvalidDataException("No verified 727 self-addressed revision 19 / one or two LODs / empty raw header");
        return match;
    }
    // Compatibility range for stored integer scales. Original encoder rounding is unknown.
    // Serialized bounds may be reconstructed from short positions, up to one quantum below an
    // integer source bound. Keep integer scale and require the independent extrema check below.
    internal static bool ScaleConsistent(float scale,float bound) =>
        float.IsFinite(scale) && float.IsFinite(bound) && bound >= 0 && scale > 0 &&
        scale == MathF.Truncate(scale) && scale >= Math.Ceiling(bound) &&
        scale <= Math.Ceiling((double)bound + scale / 32767d);
    static int Word(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadInt32LittleEndian(data[at..]);
    internal sealed record NativeResult(StaticMeshLod Lod, StaticMesh727Evidence Evidence);
    internal static NativeResult ReadNative(ReadOnlyMemory<byte> data, int nativeOrigin, StaticMesh727PositionInterpretation interpretation, Predicate<int> verifiedBody) {
        if (interpretation != StaticMesh727PositionInterpretation.SignedNormalized32767Hypothesis)
            throw new InvalidDataException("727 compressed position interpretation requires an explicit inspection mode");
        var r = new StaticMesh727Cursor(data);
        var boundsOrigin = new Vector3(r.Float(), r.Float(), r.Float());
        var boundsExtent = new Vector3(r.Float(), r.Float(), r.Float());
        float radius = r.Float();
        r.Require(boundsExtent.X >= 0 && boundsExtent.Y >= 0 && boundsExtent.Z >= 0 && radius >= 0, "invalid source bounds");
        int body = r.Integer();
        r.Require(body == 0 || body > 0 && verifiedBody(body), "unbound BodySetup");
        int header = Header(data.Span, nativeOrigin);
        r.Position = header + 24;
        int sectionCount = r.Count(256, "section");
        var sections = new StaticMeshSection[sectionCount];
        var minima = new int[sectionCount];
        var maxima = new int[sectionCount];
        for (int s = 0; s < sectionCount; s++) {
            int start = r.Position, material = r.Integer(), collision = r.Integer(), oldCollision = r.Integer(), shadow = r.Integer(), first = r.Integer(), triangles = r.Integer(), min = r.Integer(), max = r.Integer();
            r.Integer();
            r.Require(collision is 0 or 1 && oldCollision is 0 or 1 && shadow is 0 or 1, "section boolean flags");
            r.Require(first >= 0 && triangles >= 0 && min >= 0 && max >= min, "section ranges");
            int fragments = r.Count(4096, "fragment");
            for (int f = 0; f < fragments; f++) {
                int begin = r.Integer(), count = r.Integer();
                r.Require(begin >= first && count >= 0 && (long)begin + 3L * count <= (long)first + 3L * triangles, "fragment range");
            }
            r.OpaqueString();
            r.Require(r.Byte() == 0, "platform section data unsupported");
            minima[s] = min;
            maxima[s] = max;
            sections[s] = new(material, first, triangles, data.Slice(start, r.Position - start));
        }
        int positionStride = r.Integer();
        r.Require(positionStride is 8 or 12, "only short4 or float3 position stride verified");
        int vertices = r.Count(65536, "position vertex");
        r.Require(vertices > 0, "empty positions");
        r.Require(r.Short() == (positionStride == 8 ? 1 : 0), "position compression marker outside observed subset");
        var origin = new Vector3(r.Float(), r.Float(), r.Float());
        var extent = new Vector3(r.Float(), r.Float(), r.Float());
        if (positionStride == 8) {
            r.Require(Vector3.Distance(origin, boundsOrigin) <= 0.001f, "position origin differs from source bounds");
            r.Require(ScaleConsistent(extent.X,boundsExtent.X) && ScaleConsistent(extent.Y,boundsExtent.Y) && ScaleConsistent(extent.Z,boundsExtent.Z), "position scale outside one-quantum bound interval");
        } else r.Require(origin == Vector3.Zero && extent == Vector3.One, "float3 position metadata outside identity subset");
        int packed = r.Bulk(positionStride, vertices);
        var decoded = positionStride == 8 ? new byte[checked(vertices * 12)] : Array.Empty<byte>();
        var minPosition = new Vector3(float.PositiveInfinity);
        var maxPosition = new Vector3(float.NegativeInfinity);
        float maximumDeviation = 0;
        for (int v = 0; v < vertices; v++) {
            int at = packed + v * positionStride;
            Vector3 value;
            if(positionStride == 8) {
                r.Require(BinaryPrimitives.ReadInt16LittleEndian(data.Span[(at + 6)..]) == 32767, "packed position W outside observed subset");
                value = new Vector3(BinaryPrimitives.ReadInt16LittleEndian(data.Span[at..]), BinaryPrimitives.ReadInt16LittleEndian(data.Span[(at + 2)..]), BinaryPrimitives.ReadInt16LittleEndian(data.Span[(at + 4)..]));
                value = origin + Vector3.Max(new(-1), value / 32767f) * extent;
            } else {
                value = new(BinaryPrimitives.ReadSingleLittleEndian(data.Span[at..]), BinaryPrimitives.ReadSingleLittleEndian(data.Span[(at+4)..]), BinaryPrimitives.ReadSingleLittleEndian(data.Span[(at+8)..]));
                r.Require(float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z), "nonfinite float3 position");
            }
            minPosition = Vector3.Min(minPosition, value);
            maxPosition = Vector3.Max(maxPosition, value);
            if(positionStride == 8) {
                BinaryPrimitives.WriteSingleLittleEndian(decoded.AsSpan(v * 12), value.X);
                BinaryPrimitives.WriteSingleLittleEndian(decoded.AsSpan(v * 12 + 4), value.Y);
                BinaryPrimitives.WriteSingleLittleEndian(decoded.AsSpan(v * 12 + 8), value.Z);
            }
        }
        var low = boundsOrigin - boundsExtent;
        var high = boundsOrigin + boundsExtent;
        for (int axis = 0; axis < 3; axis++) {
            float error = Math.Max(Math.Abs(minPosition[axis] - low[axis]), Math.Abs(maxPosition[axis] - high[axis]));
            maximumDeviation = Math.Max(maximumDeviation, error);
            r.Require(error <= (positionStride == 8 ? extent[axis] / 32767f : 0) + 0.002f, "position extrema do not match bounds within tolerance");
        }
        int sets = r.Integer(), stride = r.Integer(), attributeCount = r.Integer(), full = r.Integer();
        r.Require(sets is >= 1 and <= 4 && stride == 8 + sets * 4 && attributeCount == vertices && full == 0, "only one to four half UV sets verified");
        int attributes = r.Bulk(stride, vertices);
        for (int v = 0; v < vertices; v++)
        for (int c = 0; c < sets * 2; c++)
            r.Require(Half.IsFinite(BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(data.Span[(attributes + v * stride + 8 + c * 2)..]))), "nonfinite UV");
        // Same separate FColor/bulk shape as the established 740 path. Only the
        // one-to-one 727 plane was demonstrated; do not infer a repeated-plane rule.
        int colorStride=r.Integer(),colorCount=r.Integer();
        ReadOnlyMemory<byte> colors=ReadOnlyMemory<byte>.Empty;
        if(colorCount!=0){
            r.Require(colorStride==4 && colorCount==vertices,"unverified one-to-one separate color extent");
            int colorOffset=r.Bulk(4,vertices);
            colors=data.Slice(colorOffset,checked(vertices*4));
        }else r.Require(colorStride==0,"unverified empty color stride");
        r.Require(r.Integer() == vertices, "LOD vertex count");
        r.Require(r.Integer() == 2, "primary index width");
        int indexCount = r.Count(16777215, "primary index");
        r.Require(indexCount > 0 && indexCount % 3 == 0, "primary triangle count");
        int indicesOffset = r.Position;
        r.Skip(indexCount * 2L);
        var indices = new ushort[indexCount];
        int prefix = 0;
        for (int i = 0; i < indexCount; i++) {
            ushort value = BinaryPrimitives.ReadUInt16LittleEndian(data.Span[(indicesOffset + i * 2)..]);
            r.Require(value < vertices, "index outside vertices");
            indices[i] = value;
            prefix = Math.Max(prefix, value + 1);
        }
        int covered = 0;
        foreach (int s in Enumerable.Range(0, sectionCount).OrderBy(i => sections[i].FirstIndex)) {
            var section = sections[s];
            r.Require(section.FirstIndex == covered && section.Triangles <= (indexCount - covered) / 3, "section overlap/gap/overflow");
            r.Require(maxima[s] < vertices, "section vertex extent");
            int end = checked(covered + section.Triangles * 3);
            for (int i = covered; i < end; i++)
                r.Require(indices[i] >= minima[s] && indices[i] <= maxima[s], "index outside section vertex bounds");
            covered = end;
        }
        r.Require(covered == indexCount, "section coverage");
        var lod = new StaticMeshLod(data, vertices, prefix, sets, stride, false, sections, indices, packed, attributes, indicesOffset, r.Position, 8, colors: colors, decodedPositions: positionStride == 8 ? decoded : default);
        return new(lod, new(header, body, 32, header - 32, packed, vertices * positionStride, origin, extent, minPosition, maxPosition, maximumDeviation, interpretation) { PositionStride = positionStride, DeclaredLodCount = Word(data.Span, header + 4) });
    }
}
