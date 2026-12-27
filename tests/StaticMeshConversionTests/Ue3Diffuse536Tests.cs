using System.Text;
using System.Text.Json;
using helengine;
using helengine.files;
using helengine.demake.unreal3;

internal static class Ue3Diffuse536Tests
{
    // No installed game, loose caches or external material references.
    static byte[] Fixture(bool ambiguous = false, int colorOwner = 1, float tile = 30)
    {
        string[] classes = ["Material", "MaterialExpressionTextureSample", "MaterialExpressionTextureCoordinate",
            "Texture2D", "MaterialExpressionLinearInterpolate", "MaterialInstanceConstant"];
        string[] names = ["None", "Core", "Class", .. classes, "ColorMaterialInput", "ScalarMaterialInput",
            "ExpressionInput", "StructProperty", "ObjectProperty", "IntProperty", "FloatProperty",
            "ByteProperty", "BoolProperty", "DiffuseColor", "Opacity", "Expression", "Mask", "MaskG", "Texture",
            "Coordinates", "CoordinateIndex", "UTiling", "VTiling", "Format", "PF_DXT1", "A", "B", "Parent",
            "bHasStaticPermutationResource", "Test", "Color", "UV", "Cutout", "Paint_D", "Paint_A", "Blend",
            "Other", "Other_D", "Permutation"];
        int Index(string s) => Array.IndexOf(names, s) switch { -1 => throw new ArgumentException(s), var i => i };
        void Name(BinaryWriter w, string s) { w.Write(Index(s)); w.Write(0); }
        void Tag(BinaryWriter w, string key, string type, int count = 4)
        {
            Name(w, key); Name(w, type); w.Write(count); w.Write(0);
        }
        void Input(BinaryWriter w, string key, int target, string kind = "ExpressionInput", bool green = false)
        {
            Tag(w, key, "StructProperty", green ? 92 : 36); Name(w, kind);
            Tag(w, "Expression", "ObjectProperty"); w.Write(target);
            if (green)
            {
                Tag(w, "Mask", "IntProperty"); w.Write(1);
                Tag(w, "MaskG", "IntProperty"); w.Write(1);
            }
            Name(w, "None");
        }
        byte[] Fields(Action<BinaryWriter> fields)
        {
            using var s = new MemoryStream(); using var w = new BinaryWriter(s);
            w.Write(0); fields(w); Name(w, "None"); return s.ToArray();
        }
        byte[] Texture(byte[] dxt)
        {
            using var s = new MemoryStream(); using var w = new BinaryWriter(s);
            w.Write(Fields(p => { Tag(p, "Format", "ByteProperty", 8); Name(p, "PF_DXT1"); }));
            foreach (int word in new[] { 0, 0, 0, 0, 1, 0, 8, 8, 0 }) w.Write(word);
            w.Write(dxt); w.Write(4); w.Write(4); w.Write(new byte[16]);
            return s.ToArray();
        }
        byte[] Sample(int texture) => Fields(w => {
            Tag(w, "Texture", "ObjectProperty"); w.Write(texture); Input(w, "Coordinates", 3);
        });

        (int kind,int owner,string name,byte[] bytes)[] rows = [
            (-1,0,"Test",Fields(w => {
                Input(w, "DiffuseColor", ambiguous ? 7 : 2, "ColorMaterialInput");
                Input(w, "Opacity", 4, "ScalarMaterialInput", true);
            })),
            (-2,colorOwner,"Color",Sample(5)),
            (-3,1,"UV",Fields(w => {
                Tag(w, "CoordinateIndex", "IntProperty"); w.Write(1);
                Tag(w, "UTiling", "FloatProperty"); w.Write(tile);
                Tag(w, "VTiling", "FloatProperty"); w.Write(15f);
            })),
            (-2,1,"Cutout",Sample(6)),
            (-4,0,"Paint_D",Texture([0,248,0,0,0,0,0,0])),
            (-4,0,"Paint_A",Texture([224,7,0,0,4,0,0,0])),
            (-5,1,"Blend",Fields(w => { Input(w, "A", 2); Input(w, "B", 8); })),
            (-2,1,"Other",Sample(9)),
            (-4,0,"Other_D",Texture([31,0,0,0,0,0,0,0])),
            (-6,0,"Permutation",Fields(w => {
                Tag(w, "Parent", "ObjectProperty"); w.Write(1);
                Tag(w, "bHasStaticPermutationResource", "BoolProperty", 0); w.Write(1);
            }))];
        using var file = new MemoryStream(); using var writer = new BinaryWriter(file);
        writer.Write(new byte[109]);
        foreach (var name in names)
        {
            writer.Write(name.Length + 1); writer.Write(Encoding.Latin1.GetBytes(name + "\0")); writer.Write(0L);
        }
        int imports = (int)file.Position;
        foreach (var kind in classes)
        {
            Name(writer, "Core"); Name(writer, "Class"); writer.Write(0); Name(writer, kind);
        }
        int exports = (int)file.Position, body = exports + 72 * rows.Length, cursor = body;
        foreach (var row in rows)
        {
            writer.Write(row.kind); writer.Write(0); writer.Write(row.owner); Name(writer, row.name);
            writer.Write(new byte[12]); writer.Write(row.bytes.Length); writer.Write(cursor);
            writer.Write(new byte[32]); cursor += row.bytes.Length;
        }
        foreach (var row in rows) writer.Write(row.bytes);
        file.Position = 0; writer.Write(PackageVersion.Tag); writer.Write(43 << 16 | 536);
        writer.Write(body); writer.Write(5); writer.Write("None\0"u8); writer.Write(0);
        foreach (int word in new[] { names.Length, 109, rows.Length, exports, classes.Length, imports, body }) writer.Write(word);
        file.Position = 69; writer.Write(1);
        return file.ToArray();
    }

    public static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("ue3-536-material-").FullName;
        var assets = new List<object>();
        Ue3Diffuse536 Reader(byte[] data) => new(new PropertyPackage("Sample.me1", data), folder, assets);
        var reader = Reader(Fixture());
        var map = reader.Resolve([1, 1, 10]);
        if (map.Count != 1 || reader.UvSet(1) != 1 || assets.Count != 1)
            throw new InvalidDataException("Expected one linked material with its explicit UV channel");
        var item = JsonSerializer.SerializeToElement(assets[0]);
        string key = map["Sample.Test"];
        if (item.GetProperty("id").GetString() != key || item.GetProperty("uTiling").GetSingle() != 30 ||
            item.GetProperty("vTiling").GetSingle() != 15 || !item.GetProperty("masked").GetBoolean())
            throw new InvalidDataException("Lost source channel, mask or tiling");
        using var input = File.OpenRead(Path.Combine(folder, key));
        using var image = (TextureAsset)PackagedAssetBinarySerializer.Deserialize(input, new NumericPrecisionPolicy(32,32));
        if (image.Id != key || input.Position != input.Length || image.Width != 4 || image.Height != 4 ||
            image.Colors[0] != 255 || image.Colors[3] != 255 || image.Colors[4] != 255 || image.Colors[7] != 0)
            throw new InvalidDataException("HELE lost colour or opacity from the green channel");
        if (Reader(Fixture(ambiguous: true)).Resolve([1]).Count != 0 ||
            Reader(Fixture(colorOwner: 10)).Resolve([1]).Count != 0)
            throw new InvalidDataException("Unrelated or ambiguous color accepted");
        try { Reader(Fixture(tile: float.NaN)).Resolve([1]); }
        catch (InvalidDataException error) when (error.Message == "Non-finite UV tiling") { return; }
        throw new InvalidDataException("Nonfinite texture tile accepted");
    }
}
