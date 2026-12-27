using System.Buffers.Binary;
using System.Text.Json;
using helengine;
using helengine.demake.windows;
using helengine.files;

internal static class BspFixtures
{
    public static void Run(string scratch)
    {
        if (!Path.IsPathFullyQualified(scratch) || Path.Exists(scratch))
            throw new ArgumentException("Fresh absolute test directory required.");
        Triangle(Path.Combine(scratch, "gold"), false);
        Triangle(Path.Combine(scratch, "source"), true);
        GoldVisibilityChecks.Run(scratch);
        GoldCollisionHullChecks.Run(scratch);
        Console.WriteLine("BSP_FIXTURES_OK");
    }

    static void Put(byte[] b, int pos, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(pos), value);

    static void Triangle(string root, bool source)
    {
        string map = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "maps")).FullName, "sample.bsp");
        var b = new byte[4096];
        int cursor = source ? 1036 : 124;
        if (source) "VBSP"u8.CopyTo(b);
        Put(b, source ? 4 : 0, source ? 20 : 30);
        int Section(int id, int size)
        {
            int header = source ? 8 + 16 * id : 4 + 8 * id;
            int at = cursor;
            Put(b, header, at);
            Put(b, header + 4, size);
            if (source && id == 7) Put(b, header + 8, 1);
            cursor = (cursor + size + 3) & ~3;
            return at;
        }
        void Float(int at, float v) => Put(b, at, BitConverter.SingleToInt32Bits(v));
        var entity = "{\n\"classname\" \"worldspawn\"\n\"OnStart\" \"first\"\n\"OnStart\" \"second\"\n}\0"u8;
        entity.CopyTo(b.AsSpan(Section(0, entity.Length)));
        Float(Section(1, 20) + 8, 1);
        int side = source ? 4 : 16;
        if (source)
        {
            int data = Section(2, 32);
            Put(b, data + 16, side);
            Put(b, data + 20, side);
            "test\0"u8.CopyTo(b.AsSpan(Section(43, 5)));
            Section(44, 4);
            string dir = Directory.CreateDirectory(Path.Combine(root, "materials")).FullName;
            File.WriteAllText(Path.Combine(dir, "test.vmt"), "UnlitGeneric { \"$basetexture\" \"red\" }");
            var vtf = new byte[72];
            "VTF\0"u8.CopyTo(vtf);
            Put(vtf, 4, 7);
            Put(vtf, 8, 1);
            Put(vtf, 12, 64);
            vtf[16] = vtf[18] = (byte)side;
            vtf[24] = vtf[56] = 1;
            Put(vtf, 52, 13); // DXT1, one block with a red first endpoint.
            vtf[65] = 0xf8;
            File.WriteAllBytes(Path.Combine(dir, "red.vtf"), vtf);
        }
        else
        {
            int lump = Section(2, 8 + 40 + 340 + 2 + 768);
            Put(b, lump, 1);
            Put(b, lump + 4, 8);
            int mip = lump + 8;
            "test"u8.CopyTo(b.AsSpan(mip));
            Put(b, mip + 16, side);
            Put(b, mip + 20, side);
            int end = 40;
            for (int k = 0; k < 4; k++)
            {
                Put(b, mip + 24 + k * 4, end);
                end += (side * side) >> (2 * k);
            }
            b[mip + end + 1] = 1; // 256 colours, palette entry zero is red.
            b[mip + end + 2] = 255;
        }
        int vertices = Section(3, 36);
        Float(vertices + 12, side);
        Float(vertices + 28, side);
        int axes = Section(6, source ? 72 : 40);
        Float(axes, 1);
        Float(axes + 20, 1);
        int face = Section(7, source ? 56 : 20);
        b[face + 8] = 3;
        if (source) b[face + 12] = b[face + 13] = 255;
        int edges = Section(12, 16);
        // 0->1, 2->1 (reversed), 2->0. Edge zero is unused.
        b[edges + 6] = 1;
        b[edges + 8] = 2;
        b[edges + 10] = 1;
        b[edges + 12] = 2;
        int refs = Section(13, 12);
        Put(b, refs, 1);
        Put(b, refs + 4, -2);
        Put(b, refs + 8, 3);
        int stride = source ? 48 : 64;
        int model=Section(14, 2*stride);
        Put(b, model + stride - 4, 1);
        Float(model+stride,-12);
        Float(model+stride+20,15);
        File.WriteAllBytes(map, b[..cursor]);
        string output = Path.Combine(root, "valid");
        WindowsLibrary.ConvertBsp(map, output, []);
        using var level = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(output, "level.json")));
        using var gameplay=File.OpenRead(Path.Combine(output,level.RootElement.GetProperty("metadata").GetString()!));
        var text=(TextAsset)PackagedAssetBinarySerializer.Deserialize(gameplay);
        using var payload=JsonDocument.Parse(text.Text);
        var mapData=payload.RootElement;
        if (mapData.TryGetProperty("visibility",out var visibility) && visibility.ValueKind!=JsonValueKind.Null)
            throw new InvalidDataException("Unexpected visibility in an unpartitioned fixture");
        if (mapData.TryGetProperty("collisionHulls",out _))
            throw new InvalidDataException("Unexpected collision hulls in an unpartitioned fixture");
        if(text.Id!="gameplay.htext" || mapData.GetProperty("version").GetInt32()!=1 ||
            mapData.GetProperty("bounds")[1][0].GetSingle()!=-12 || mapData.GetProperty("bounds")[1][5].GetSingle()!=15 ||
            mapData.GetProperty("entities")[0][2].GetProperty("Value").GetString()!="second")
            throw new InvalidDataException("Lost trigger or ordered outputs in HELE metadata");
        var surface = level.RootElement.GetProperty("surfaces").EnumerateArray().Single();
        using var textureStream = File.OpenRead(Path.Combine(output, surface.GetProperty("texture").GetString()!));
        using var texture = (TextureAsset)PackagedAssetBinarySerializer.Deserialize(textureStream);
        if (texture.Width != side || texture.Height != side || texture.Colors.Length != side * side * 4 ||
            !texture.Colors.AsSpan(0, 4).SequenceEqual(new byte[] { 255, 0, 0, 255 }))
            throw new InvalidDataException("BSP texture mismatch");
        using var meshStream = File.OpenRead(Path.Combine(output, surface.GetProperty("model").GetString()!));
        using var mesh = (ModelAsset)PackagedAssetBinarySerializer.Deserialize(meshStream);
        if (!mesh.Indices32.SequenceEqual(new uint[] { 0, 1, 2 }) || mesh.Positions.Length != 3 ||
            (double)mesh.TexCoords[1].X != 1 || (double)mesh.TexCoords[2].Y != 1)
            throw new InvalidDataException("BSP triangle mismatch");
        var fields = JsonSerializer.Deserialize<KeyValuePair<string, string>[][]>(
            File.ReadAllBytes(Path.Combine(output, "entities.json")))!.Single();
        if (!fields.Where(x => x.Key == "OnStart").Select(x => x.Value).SequenceEqual(new[] { "first", "second" }))
            throw new InvalidDataException("Repeated BSP output lost");

        string plan=Path.Combine(root,"set.json");
        string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b.AsSpan(0,cursor)));
        var item=new WindowsLibrary.BspMapPlan("sample",hash,[],[1]);
        void Write(params WindowsLibrary.BspMapPlan[] entries) => File.WriteAllBytes(plan,JsonSerializer.SerializeToUtf8Bytes(entries));
        string Import(string dir) => WindowsLibrary.ConvertBspSet(Path.GetDirectoryName(map)!,Path.Combine(root,dir),plan);
        Write(item);
        Import("set");
        if(!File.Exists(Path.Combine(root,"set","sample","gameplay.htext")) ||
           !File.Exists(Path.Combine(root,"set","maps.json")))throw new InvalidDataException("Missing map set");
        void InvalidSet(string label,params WindowsLibrary.BspMapPlan[] entries)
        {
            Write(entries);
            try { Import(label); }
            catch(InvalidDataException) when (!Path.Exists(Path.Combine(root,label,"maps.json"))) { return; }
            throw new InvalidDataException("Accepted invalid set "+label);
        }
        InvalidSet("bad-name",item with { Name="../sample" });
        InvalidSet("wrong-hash",item with { Sha256=new string('0',64) });
        InvalidSet("duplicate",item,item with { Name="Sample" });
        InvalidSet("brush-repeat",item with { Merged=[1] });
        InvalidSet("empty");

        void Reject(string label, int at, int value)
        {
            byte[] damaged = b[..cursor];
            Put(damaged, at, value);
            string invalid = Path.Combine(Path.GetDirectoryName(map)!, "invalid.bsp");
            File.WriteAllBytes(invalid, damaged);
            try { WindowsLibrary.ConvertBsp(invalid, Path.Combine(root, label), []); }
            catch (InvalidDataException) { return; }
            throw new InvalidDataException("Accepted invalid BSP " + label);
        }
        Reject("disconnected", refs + 4, 2);
        Reject("open", edges + 12, (1 << 16) | 2);
        Reject("edge-index", refs, 4);
        Reject("edge-min", refs, int.MinValue);
        Reject("vertex-nan", vertices, BitConverter.SingleToInt32Bits(float.NaN));
        Reject("face-span", face + 4, 1);
        Reject("nonfinite-trigger",model+stride,BitConverter.SingleToInt32Bits(float.NaN));
        Reject("inverted-trigger",model+stride,BitConverter.SingleToInt32Bits(1));
    }
}
