using helengine;
using helengine.demake.unreal3;
using Serializer = helengine.files.AssetSerializer;

/// <summary>Inspection hypothesis for cooked 887/41 materials. Their expression
/// pointers are stripped. Only consider a unique referenced _D texture on a
/// material declaring DiffuseColor. Never search the package by basename.</summary>
internal static class Ue3Diffuse887
{
    internal static Dictionary<string,string> Resolve(PropertyPackage package, string file, string root, List<object> assets)
    {
        var table = package.Table;
        var textures = new TexturePackage(package);
        var diffuse = new Dictionary<string,string>(StringComparer.Ordinal);
        var written = new HashSet<int>();
        bool Candidate(int id) => (id > 0 ? table.Exports[id - 1].Name : table.Imports[-id - 1].Name)
            .EndsWith("_D", StringComparison.OrdinalIgnoreCase);
        foreach (var material in table.Exports.Where(e => e.Kind == "Material"))
        {
            try
            {
                var tags = package.ReadTagged(material.Id, 4);
                if (!tags.Items.Any(t => t.Name.Text == "DiffuseColor" && t.StructType?.Text == "ColorMaterialInput"))
                    continue;
                int[] candidates = MaterialTextures887.Read(package, material.Id).Where(Candidate).Distinct().ToArray();
                if (candidates.Length != 1 || candidates[0] <= 0) continue;
                int export = candidates[0];
                if (table.Exports[export - 1].Kind != "Texture2D") continue;
                string id = $"tex_{table.Sha256[..12]}_{export}.texture";
                if (!written.Contains(export))
                {
                    var info = textures.Read(export);
                    // Restrict external reads to known sibling caches. Never resolve an arbitrary asset path.
                    string? cache = info.TextureCacheName is "WorldTextures" or "Textures"
                        ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, info.TextureCacheName + ".tfc") : null;
                    var mip = info.Mips.Where(m => !m.Stripped && m.Width <= 512 && m.Height <= 512 &&
                        (!m.External || File.Exists(cache))).MaxBy(m => (long)m.Width * m.Height);
                    if (mip == null) continue;
                    byte[] external = [];
                    if (mip.External)
                    {
                        using var stream = File.OpenRead(cache!);
                        if (mip.Offset < 0 || mip.StoredBytes > 4 * 1024 * 1024 ||
                            (long)mip.Offset + mip.StoredBytes > stream.Length)
                            throw new InvalidDataException("Invalid texture cache range");
                        external = new byte[mip.StoredBytes];
                        stream.Position = mip.Offset;
                        stream.ReadExactly(external);
                    }
                    using var asset = new TextureAsset
                    {
                        Id = id, RuntimeAssetId = RuntimeAssetIdGenerator.Generate(id),
                        Width = checked((ushort)mip.Width), Height = checked((ushort)mip.Height),
                        ColorFormat = TextureAssetColorFormat.Rgba32, AlphaPrecision = TextureAssetAlphaPrecision.A8,
                        Colors = textures.Decode(export, mip.Index, external)
                    };
                    byte[] bytes = Serializer.SerializeToBytes(asset, new NumericPrecisionPolicy(32,32));
                    File.WriteAllBytes(Path.Combine(root, id), bytes);
                    assets.Add(new { id, file = id, heleSha256 = PackageTable.Hash(bytes), export, name = info.Path,
                        info.Format, mip, info.TextureCacheName, cacheSha256 = mip.External ? PackageTable.Hash(external) : null,
                        hypothesis = "DiffuseColor with unique referenced _D texture. Cooked expression pointers unavailable." });
                    written.Add(export);
                }
                diffuse.Add(table.ObjectPath(material.Id), id);
            }
            catch (InvalidDataException e)
            {
                Console.WriteLine($"UE3_DIFFUSE_SKIPPED #{material.Id} {e.Message}");
            }
        }
        Console.WriteLine($"UE3_DIFFUSE_887 candidates={diffuse.Count} textures={written.Count}");
        return diffuse;
    }
}
