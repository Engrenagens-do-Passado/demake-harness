using helengine.files;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    sealed record StudioTexture(string name, string texture, string material, int flags, int width, int height);
    sealed record StudioSlot(string slot, string texture, string material, int flags, int skinRef);

    StudioTexture[] StudioTextures(byte[] b, string prefix, out int[][] families)
    {
        int count = I(b,180), refs = I(b,192), rows = I(b,196);
        int at = StudioTable(b,I(b,184),count,80,1024);
        Check(refs is > 0 and <= 1024, "Invalid Studio skin reference count");
        int row = StudioTable(b,I(b,200),rows,2*refs,256);
        int next = I(b,188);
        Check(at + 80 * count <= row && row + 2 * refs * rows <= next && next == I(b,at+76),
              "Overlapping Studio texture tables");

        var imported = new WindowsLibrary(Path.Combine(root,"cooked","imported"));
        Directory.CreateDirectory(Path.Combine(imported.root,prefix,"htex"));
        var textures = new StudioTexture[count];
        for (int index = 0; index < count; index++, at += 80)
        {
            string name = StudioName(b,at,64);
            int flags = I(b,at+64), width = I(b,at+68), height = I(b,at+72), start = I(b,at+76);
            // Flat-shading, chrome and fullbright flags are metadata under the unlit profile.
            const int maskedFlag = 0x40;
            Check((flags & ~(1 | 2 | 4 | 8 | maskedFlag)) == 0, "Unsupported Studio texture flags");
            Check(width is > 0 and <= 4096 && height is > 0 and <= 4096 &&
                  start >= next && start <= b.Length - width * height - 768, "Invalid Studio palette block");
            int palette = start + width * height;
            next = palette + 768;
            bool masked = (flags & maskedFlag) != 0;
            byte[] rgba = new byte[width * height * 4];
            for (int j = 0; j < width * height; j++)
            {
                int color = b[start+j];
                b.AsSpan(palette + 3 * color,3).CopyTo(rgba.AsSpan(4*j,3));
                rgba[4*j+3] = masked && color == 255 ? (byte)0 : (byte)255;
            }
            string source = $"{prefix}texture/{index}";
            string id = CanonicalPackagedAssetPath.Normalize(prefix + Key(source,"htex"));
            using var image = new TextureAsset {
                Id = id, Width = (ushort)width, Height = (ushort)height,
                ColorFormat = TextureAssetColorFormat.Rgba32,
                AlphaPrecision = TextureAssetAlphaPrecision.A8, Colors = rgba
            };
            imported.Write(image,name);
            string material = prefix + "hmat/" + Path.GetFileNameWithoutExtension(id) + ".hasset";
            StudioMaterial(material,id,masked,name);
            textures[index] = new(name,id,material,flags,width,height);
        }
        records.AddRange(imported.records);
        families = new int[rows][];
        for (int j = 0; j < rows; j++)
        {
            var indices = families[j] = new int[refs];
            for (int k = 0; k < refs; k++, row += 2)
            {
                int id = U(b,row);
                Check(id < count, "Skin family refers to a missing Studio texture");
                indices[k] = id;
                var basis = textures[families[0][k]];
                Check(basis.width == textures[id].width && basis.height == textures[id].height,
                      "Studio skin families require compatible texture dimensions");
            }
        }
        return textures;
    }

    void StudioMaterial(string id, string texture, bool masked, string source)
    {
        using var material = Unlit(id,texture,masked);
        using var data = new MemoryStream();
        ShaderMaterialAssetBinarySerializer.Serialize(data,material);
        data.Position = 0;
        using var check = (ShaderMaterialAsset)ShaderMaterialAssetBinarySerializer.Deserialize(data);
        Check(check.Id == id && check.DiffuseTextureAssetId == texture &&
              check.ShaderAssetId == material.ShaderAssetId && check.Variant == material.Variant &&
              check.ConstantBuffers.Length == material.ConstantBuffers.Length &&
              check.ConstantBuffers.Zip(material.ConstantBuffers).All(pair =>
                  pair.First.Name == pair.Second.Name && pair.First.Data.SequenceEqual(pair.Second.Data)),
              "Studio shader material roundtrip mismatch");
        data.Position = 0;
        string sha256 = Hash(data);
        using var file = File.Open(Path.Combine(root,id),FileMode.CreateNew,FileAccess.Write);
        data.WriteTo(file);
        Record(source,"material",new {Id=id,sha256,texture,masked});
    }
}
