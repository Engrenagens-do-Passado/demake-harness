using helengine;
using helengine.demake.unreal3;
using Serializer = helengine.files.AssetSerializer;

/// <summary>
/// Inspection of local 536/43 material graphs. Bind exactly one diffuse texture
/// reached from the typed colour input, preserving a matching opacity channel where
/// available. No execution of arbitrary material code, external cache lookup or lighting.
/// </summary>
internal sealed class Ue3Diffuse536(PropertyPackage package, string folder, List<object> assets)
{
    readonly TexturePackage textures = new(package);
    readonly Dictionary<int,TaggedProperties> tags = [];
    readonly Dictionary<string,string> resolved = new(StringComparer.Ordinal);
    readonly Dictionary<(int Color,int Mask,int Channel,float U,float V,int Set),string> saved = [];
    readonly Dictionary<int,int> coordinates = [];
    readonly HashSet<int> attempted = [];
    readonly record struct Sample(int Texture, int Expression, int Channel, float U, float V, int Set, string? Parameter);

    static PropertyTag? Tag(TaggedProperties fields, string key)
    {
        PropertyTag? match = null;
        foreach (var field in fields.Items)
        {
            if (field.Name.Text != key) continue;
            if (match != null || field.ArrayIndex != 0)
                throw new InvalidDataException("Duplicate material field " + key);
            match = field;
        }
        return match;
    }

    TaggedProperties Fields(int id)
    {
        if (!tags.TryGetValue(id, out var fields)) tags[id] = fields = package.ReadTagged(id, 4);
        return fields;
    }

    static int Reference(TaggedProperties fields, string key) =>
        (Tag(fields, key)?.Value as NativeObjectReference)?.Index ?? 0;

    (int Id, int Channel) Input(int owner, string key)
    {
        var tag = Tag(Fields(owner), key);
        if (tag?.StructType?.Text is not ("ExpressionInput" or "ColorMaterialInput" or "ScalarMaterialInput"))
            return (0, -1);
        var input = TaggedPropertyValueReader.ReadTaggedStruct(package, owner, tag,
            TaggedStructInterpretation.ConfirmedTaggedProperties);
        int channel = -1;
        if (Tag(input, "Mask")?.Value is 1)
        {
            var names = new[] { "MaskR", "MaskG", "MaskB", "MaskA" };
            var selected = Enumerable.Range(0, 4).Where(i => Tag(input, names[i])?.Value is 1).ToArray();
            if (selected.Length == 1) channel = selected[0];
        }
        return (Reference(input, "Expression"), channel);
    }

    string Branch(int id) => Tag(Fields(id), "DefaultValue")?.Value is true ? "A" : "B";

    (float U, float V, int Set) Tiling(int material, int sample)
    {
        int id = Input(sample, "Coordinates").Id;
        float multiplier = 1;
        var visited = new HashSet<int>();
        while (id > 0 && visited.Add(id) && package.Table.Exports[id - 1].Parent == material)
        {
            string kind = package.Table.Exports[id - 1].Kind;
            if (kind == "MaterialExpressionStaticSwitchParameter") id = Input(id, Branch(id)).Id;
            else if (kind == "MaterialExpressionMultiply")
            {
                int a = Input(id, "A").Id, b = Input(id, "B").Id;
                bool Scalar(int node) => node > 0 && package.Table.Exports[node - 1].Parent == material &&
                    package.Table.Exports[node - 1].Kind == "MaterialExpressionScalarParameter";
                if (Scalar(a) == Scalar(b)) break;
                int factor = Scalar(a) ? a : b;
                multiplier *= (float?)Tag(Fields(factor), "DefaultValue")?.Value ?? 0;
                id = factor == a ? b : a;
            }
            else break;
        }
        if (id <= 0 || package.Table.Exports[id - 1] is not { Kind: "MaterialExpressionTextureCoordinate" } entry ||
            entry.Parent != material) return (1, 1, 0);
        var fields = Fields(id);
        float u = ((float?)Tag(fields, "UTiling")?.Value ?? 1) * multiplier;
        float v = ((float?)Tag(fields, "VTiling")?.Value ?? 1) * multiplier;
        if (!float.IsFinite(u) || !float.IsFinite(v)) throw new InvalidDataException("Non-finite UV tiling");
        return (u, v, (int?)Tag(fields, "CoordinateIndex")?.Value ?? 0);
    }

    IEnumerable<Sample> Samples(int material, string input)
    {
        var seen = new HashSet<(int Id, int Channel)>();
        var pending = new Stack<(int Id, int Channel)>();
        pending.Push(Input(material, input));
        while (pending.TryPop(out var edge))
        {
            if (edge.Id <= 0 || !seen.Add(edge)) continue;
            var expression = package.Table.Exports[edge.Id - 1];
            if (expression.Parent != material) continue;
            switch (expression.Kind)
            {
                case "MaterialExpressionTextureSample":
                case "MaterialExpressionTextureSampleParameter2D":
                    int texture = Reference(Fields(edge.Id), "Texture");
                    if (texture <= 0 || package.Table.Exports[texture - 1].Kind != "Texture2D") break;
                    var (u, v, set) = Tiling(material, edge.Id);
                    string? parameter = (Tag(Fields(edge.Id), "ParameterName")?.Value as NativeName)?.Text;
                    yield return new(texture, edge.Id, edge.Channel, u, v, set, parameter);
                    break;
                case "MaterialExpressionStaticSwitchParameter":
                    pending.Push(Input(edge.Id, Branch(edge.Id)));
                    break;
                case "MaterialExpressionLinearInterpolate":
                case "MaterialExpressionAdd":
                case "MaterialExpressionSubtract":
                case "MaterialExpressionMultiply":
                    // Visit A first. The inspection shows the near branch of depth fades.
                    pending.Push(Input(edge.Id, "B")); pending.Push(Input(edge.Id, "A"));
                    break;
                case "MaterialExpressionConstantClamp":
                case "MaterialExpressionDesaturation":
                case "MaterialExpressionOneMinus":
                    pending.Push(Input(edge.Id, "Input"));
                    break;
            }
        }
    }

    static bool DiffuseName(string name) => name.EndsWith("_D", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("_DA", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("_Diffuse", StringComparison.OrdinalIgnoreCase);

    static TextureMip? Inline(TextureInfo info) => info.Mips
        .Where(m => !m.Stripped && !m.External && m.Width <= 512 && m.Height <= 512)
        .MaxBy(m => (long)m.Width * m.Height);

    void Bind(int id)
    {
        if (id <= 0) return;
        var table = package.Table;
        string path = table.ObjectPath(id);
        int material = id;
        if (table.Exports[id - 1].Kind == "MaterialInstanceConstant")
        {
            var instance = Fields(id);
            // Unknown parameter and static-switch overrides are not plain parent material lookups.
            if (Tag(instance, "TextureParameterValues") != null ||
                Tag(instance, "bHasStaticPermutationResource")?.Value is true) return;
            material = Reference(instance, "Parent");
        }
        if (material <= 0 || table.Exports[material - 1].Kind != "Material") return;
        var colors = Samples(material, "DiffuseColor")
            .Where(s => DiffuseName(table.Exports[s.Texture - 1].Name)).ToArray();
        // A named diffuse parameter is the base layer when a dirt overlay is also sampled.
        var primary = colors.Where(c => c.Parameter == "DiffuseMap").ToArray();
        if (primary.Length != 0) colors = primary;
        if (colors.Select(c => c.Texture).Distinct().Count() != 1) return;
        var color = colors[0];
        var masks = Samples(material, "Opacity").Concat(Samples(material, "OpacityMask"))
            .Where(s => s.Channel >= 0 && s.U == color.U && s.V == color.V && s.Set == color.Set &&
                (s.Texture == color.Texture || table.Exports[s.Texture - 1].Name.EndsWith("_A", StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(s => (s.Texture, s.Channel)).ToArray();
        Sample? mask = masks.Length == 1 ? masks[0] : null;
        coordinates.Add(id, color.Set);
        var key = (color.Texture, mask?.Texture ?? 0, mask?.Channel ?? -1, color.U, color.V, color.Set);
        if (saved.TryGetValue(key, out string? known))
        {
            resolved.Add(path, known);
            return;
        }

        var info = textures.Read(color.Texture);
        var mip = Inline(info);
        if (mip == null) return;
        byte[] rgba = textures.Decode(color.Texture, mip.Index);
        TextureMip? opacityMip = null;
        if (mask is { } opacity)
        {
            var alpha = textures.Read(opacity.Texture);
            opacityMip = alpha.Mips.FirstOrDefault(m => !m.External && !m.Stripped &&
                m.Width == mip.Width && m.Height == mip.Height);
            if (opacityMip == null) return;
            byte[] pixels = opacity.Texture == color.Texture ? rgba : textures.Decode(opacity.Texture, opacityMip.Index);
            if (pixels.Length != rgba.Length) throw new InvalidDataException("Mismatched material plane sizes");
            for (int i = 0; i < rgba.Length; i += 4) rgba[i + 3] = pixels[i + opacity.Channel];
        }

        string assetId = $"mat_{table.Sha256[..12]}_{id}.texture";
        using var image = new TextureAsset {
            Id = assetId, RuntimeAssetId = RuntimeAssetIdGenerator.Generate(assetId),
            Width = checked((ushort)mip.Width), Height = checked((ushort)mip.Height),
            ColorFormat = TextureAssetColorFormat.Rgba32,
            AlphaPrecision = TextureAssetAlphaPrecision.A8, Colors = rgba
        };
        byte[] data = Serializer.SerializeToBytes(image, new NumericPrecisionPolicy(32, 32));
        using (var output = File.Open(Path.Combine(folder, assetId), FileMode.CreateNew, FileAccess.Write))
            output.Write(data);
        assets.Add(new {
            id = assetId, file = assetId, heleSha256 = PackageTable.Hash(data), name = info.Path,
            material, color, mip, mask, opacityMip, masked = mask.HasValue,
            uTiling = color.U, vTiling = color.V
        });
        saved.Add(key, assetId);
        resolved.Add(path, assetId);
    }

    public int UvSet(int material)
    {
        if (material > 0 && attempted.Add(material)) Bind(material);
        return coordinates.GetValueOrDefault(material);
    }

    public Dictionary<string,string> Resolve(IEnumerable<int> references)
    {
        if (package.Version is not (536,43,false)) throw new InvalidDataException("Expected cooked 536/43 materials");
        foreach (int id in references.Where(r => r > 0).Distinct().Order()) UvSet(id);
        Console.WriteLine($"UE3_DIFFUSE {package.Table.File} materials={resolved.Count} textures={saved.Count}");
        return resolved;
    }
}
