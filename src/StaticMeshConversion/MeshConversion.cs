using System.Text.Json;
using helengine;
using Serializer = helengine.files.AssetSerializer;

namespace helengine.demake.unreal3.conversion;

/// <summary>HELE model and the established optional string-dictionary channel asset.</summary>
public sealed class MeshConversion : IDisposable
{
    public ModelAsset Model { get; }
    public IReadOnlyDictionary<string, string> Channels { get; }
    public int[] Materials { get; }
    public int SourceVertices { get; }
    public string Coverage { get; }
    public bool HistoricalPrefixOnly { get; }

    internal MeshConversion(ModelAsset model, Dictionary<string, string> channels, int[] materials,
        int sourceVertices, string coverage, bool historicalPrefixOnly)
    {
        Model = model;
        Channels = channels;
        Materials = materials;
        SourceVertices = sourceVertices;
        Coverage = coverage;
        HistoricalPrefixOnly = historicalPrefixOnly;
    }

    /// <summary>The explicit historical IEEE32 storage/arithmetic contract; never the host build's default.</summary>
    public byte[] ModelBytes() => Serializer.SerializeToBytes(Model, new NumericPrecisionPolicy(32, 32));

    public byte[] ChannelBytes(string key) => Serializer.SerializeToBytes(new TextAsset
    {
        Id = key,
        RuntimeAssetId = RuntimeAssetIdGenerator.Generate(key),
        Text = JsonSerializer.Serialize(Channels)
    }, new NumericPrecisionPolicy(32, 32));

    public void Dispose() => Model.Dispose();
}

/// <summary>Converts decoded LOD0 data without choosing axes, triangle order or materials for a game.</summary>
public static class StaticMeshConverter
{
    /// <summary>Converts every LOD0 source vertex and primary triangle, including unreferenced vertices.</summary>
    public static MeshConversion Convert(StaticMeshInfo source, string modelKey, MeshRules rules) =>
        Build(source, modelKey, source.RenderLod0.Vertices, false, rules);

    /// <summary>Comparison-only historical view: the old importer serialized max(primary index)+1 vertices.
    /// This method never participates in individual generation and does not claim to preserve all source vertices.</summary>
    public static MeshConversion HistoricalPrefixForComparison(StaticMeshInfo source, string historicalModelKey, MeshRules rules) =>
        Build(source, historicalModelKey, source.RenderLod0.RenderPrefixVertices, true, rules);

    static MeshConversion Build(StaticMeshInfo source, string key, int count, bool historical, MeshRules rules)
    {
        if (!PackageFiles.IsRelative(key)) throw new InvalidDataException("Expected a canonical relative model key.");
        var lod = source.RenderLod0;
        ArgumentNullException.ThrowIfNull(rules);
        bool reflected = rules.ValidateAndGetReflection();
        bool rawExtra = lod.FullPrecisionUv && lod.UvSets > 1;
        if (rawExtra && (historical || rules.ExtraUv != ExtraUvEncoding.AllowNativeFloat))
            throw new InvalidDataException("Extra float32 UVs cannot be narrowed to the legacy half channel.");
        var model = new ModelAsset
        {
            Id = key,
            RuntimeAssetId = RuntimeAssetIdGenerator.Generate(key),
            Positions = new float3[count],
            Normals = new float3[count],
            TexCoords = new float2[count],
            Indices16 = lod.Indices.ToArray(),
            Submeshes = lod.Sections.Select((s, i) => (s, i)).Where(p => p.s.Triangles > 0)
                .OrderBy(p => p.s.FirstIndex).Select(p => new ModelSubmeshAsset
                {
                    MaterialSlotName = rules.Slot(p.i, p.s.Material),
                    IndexStart = p.s.FirstIndex,
                    IndexCount = p.s.Triangles * 3
                }).ToArray()
        };
        try
        {
            byte[] tangent = new byte[count * 4];
            byte[] rgba = lod.VertexColorBytes(0).IsEmpty ? [] : new byte[count * 4];
            byte[] extra = rawExtra ? [] : new byte[count * (lod.UvSets - 1) * 4];
            for (int vertex = 0; vertex < count; vertex++)
            {
                var p = lod.Position(vertex);
                var n = lod.PackedNormalZ(vertex);
                var uv = lod.Uv(vertex);
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                    throw new InvalidDataException("Nonfinite source position; no value was substituted.");
                for (int set = 0; set < lod.UvSets; set++)
                {
                    var t = lod.Uv(vertex, set);
                    if (!float.IsFinite(t.X) || !float.IsFinite(t.Y))
                        throw new InvalidDataException("Nonfinite source UV; no value was substituted.");
                }
                float nx = MeshRules.Map(rules.X, n.X, n.Y, n.Z);
                float ny = MeshRules.Map(rules.Y, n.X, n.Y, n.Z);
                float nz = MeshRules.Map(rules.Z, n.X, n.Y, n.Z);
                float length = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                if (!float.IsFinite(length) || length == 0)
                    throw new InvalidDataException("Invalid source normal; no normal was invented.");
                model.Positions[vertex] = new(
                    Zero(MeshRules.Map(rules.X, p.X, p.Y, p.Z)),
                    Zero(MeshRules.Map(rules.Y, p.X, p.Y, p.Z)),
                    Zero(MeshRules.Map(rules.Z, p.X, p.Y, p.Z)));
                model.Normals[vertex] = new(nx / length, ny / length, nz / length);
                model.TexCoords[vertex] = new(uv.X, uv.Y);
                var raw = lod.VertexChannels(vertex).Span;
                int at = vertex * 4;
                tangent[at] = MeshRules.Map(rules.X, raw);
                tangent[at + 1] = MeshRules.Map(rules.Y, raw);
                tangent[at + 2] = MeshRules.Map(rules.Z, raw);
                tangent[at + 3] = reflected ? (byte)(255 - raw[7]) : raw[7];
                var color = lod.VertexColorBytes(vertex).Span;
                if (!color.IsEmpty)
                {
                    rgba[at] = color[2]; rgba[at + 1] = color[1]; rgba[at + 2] = color[0]; rgba[at + 3] = color[3];
                }
                for (int set = 1; !rawExtra && set < lod.UvSets; set++)
                    lod.UvBytes(vertex, set).Span.CopyTo(extra.AsSpan((vertex * (lod.UvSets - 1) + set - 1) * 4, 4));
            }
            if (rules.Order == TriangleOrder.Reversed) for (int i = 0; i < model.Indices16.Length; i += 3)
                (model.Indices16[i], model.Indices16[i + 2]) = (model.Indices16[i + 2], model.Indices16[i]);
            var channels = new Dictionary<string, string>
            {
                ["tangentUnorm8"] = System.Convert.ToBase64String(tangent),
                ["rgba8"] = System.Convert.ToBase64String(rgba),
                ["uvHalf"] = System.Convert.ToBase64String(extra),
                ["sourcePayloadBase64"] = System.Convert.ToBase64String(lod.NativeBytes.Span),
                ["sourceVertexBytesBase64"] = System.Convert.ToBase64String(lod.AttributeBytes.Span),
                ["sourceUvEncoding"] = lod.FullPrecisionUv ? "float32-le" : "float16-le"
            };
            if (rawExtra) channels.Remove("uvHalf");
            if (rgba.Length == 0) channels.Remove("rgba8");
            return new(model, channels, lod.Sections.Select(s => s.Material).ToArray(), lod.Vertices,
                source.Coverage, historical);
        }
        catch { model.Dispose(); throw; }
    }

    static float Zero(float value) => value == 0 ? 0 : value;
}
