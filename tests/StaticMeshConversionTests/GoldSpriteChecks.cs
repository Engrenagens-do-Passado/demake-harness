#if HELENGINE_SCENE_COOK
using System.Text.Json;
using helengine;
using helengine.files;
using helengine.demake.windows;

internal static class GoldSpriteChecks
{
    static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException("Sprite check failed: " + reason);
    }

    static JsonDocument Read(Core core,string id)
    {
        var text = core.ContentManager.Load<TextAsset>(id,RuntimeContentProcessorIds.TextAsset);
        Require(text.Id==id && text.RuntimeAssetId!=0,id);
        return JsonDocument.Parse(text.Text);
    }

    public static void Load(string root, bool fixture = false)
    {
        using var core = new Core(new CoreInitializationOptions { ContentStreamSource=new HostFileSystemContentStreamSource(root) });
        core.Initialize(null,null,null,new PlatformInfo("test","1"));
        ShaderRuntimeContentRegistration.Register(core.ContentManager);
        using var set = Read(core,"sprites/sprite-set.htext");
        var manifest = set.RootElement;
        var summary = manifest.GetProperty("summary");
        float scale = manifest.GetProperty("scale").GetSingle();
        int total = 0, sprites = 0;
        foreach (var row in manifest.GetProperty("sprites").EnumerateArray())
        {
            string id = CanonicalPackagedAssetPath.ValidateCanonical(row.GetProperty("metadata").GetString()!);
            string prefix = row.GetProperty("source").GetString()![..^4] + "/";
            Require(id==prefix+"sprite.htext","metadata path");
            using var sprite = Read(core,id);
            var data = sprite.RootElement;
            int format = data.GetProperty("textureFormat").GetInt32();
            Require(data.GetProperty("version").GetInt32()==1 &&
                data.GetProperty("sha256").GetString()==row.GetProperty("sha256").GetString() &&
                data.GetProperty("facing").GetString() is "camera" or "cameraUpright" or "viewerUpright" or "fixed" or "cameraRoll",
                "sprite identity");
            int count = 0;
            foreach (var frame in data.GetProperty("frames").EnumerateArray())
            {
                var size = frame.GetProperty("size");
                var pivot = frame.GetProperty("pivot");
                string state = prefix+$"hmat/{count:D4}.hasset", texture = prefix+$"htex/{count:D4}.htex";
                Require(state==frame.GetProperty("material").GetString() && frame.GetProperty("duration").GetSingle()>0,"frame/path");
                using var material = core.ContentManager.Load<ShaderMaterialAsset>(state,ShaderRuntimeContentProcessorIds.ShaderMaterialAsset);
                var blend = format switch {1=>MaterialBlendMode.Additive,2=>MaterialBlendMode.AlphaBlend,_=>MaterialBlendMode.Opaque};
                Require(material.Id==state && material.RuntimeAssetId!=0 && material.DiffuseTextureAssetId==texture &&
                    material.ShaderAssetId=="MeshUnlit" && material.RenderState.BlendMode==blend &&
                    material.RenderState.DepthWriteEnabled==(blend==MaterialBlendMode.Opaque) &&
                    (BitConverter.ToSingle(material.ConstantBuffers.Single(x=>x.Name=="AlphaMaskBuffer").Data)==1)==(format==3),
                    "material state");
                using var image = core.ContentManager.Load<TextureAsset>(
                    ShaderRuntimeMaterialLoader.ResolveImportedTexturePackagePath(texture),RuntimeContentProcessorIds.TextureAsset);
                Require(image.Id==texture && image.RuntimeAssetId!=0 && image.Width*scale==size[0].GetSingle() &&
                    image.Height*scale==size[1].GetSingle() && float.IsFinite(pivot[0].GetSingle()) &&
                    float.IsFinite(pivot[1].GetSingle()), "texture and pivot");
                if (fixture)
                {
                    Require(pivot[0].GetSingle()==(count+1)*scale && pivot[1].GetSingle()==-scale,"signed fixture origin");
                    byte[] colors = image.Colors;
                    Require(colors[0]==(format==2?83:19) && colors[3]==(format==2?7:255) &&
                        colors[4]==83 && colors[7]==(format==3?0:255),"palette conversion");
                }
                count++;
            }
            Require(count>0 && count==row.GetProperty("frames").GetInt32(),"frame count");
            total += count;
            sprites++;
        }
        Require(total==summary.GetProperty("frames").GetInt32() && sprites==summary.GetProperty("sprites").GetInt32() &&
            summary.GetProperty("files").GetInt32()==1+sprites+total*2,"index totals");
        Console.WriteLine($"GOLD_SPRITE_OK sprites={sprites} textures={total} materials={total}");
    }

    static byte[] Sample(int format)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("IDSP"u8);
        writer.Write(2); writer.Write(4); writer.Write(format); writer.Write(3f);
        writer.Write(2); writer.Write(1); writer.Write(2); writer.Write(0f); writer.Write(1);
        writer.Write((ushort)256);
        byte[] palette = new byte[768];
        palette[21]=19; palette[765]=83;
        writer.Write(palette);
        for(int i=0;i<2;++i)
        {
            writer.Write(0); writer.Write(-i-1); writer.Write(-1);
            writer.Write(2); writer.Write(1);
            writer.Write((byte)7); writer.Write((byte)255);
        }
        return stream.ToArray();
    }

    public static void Run(string scratch)
    {
        Require(Path.IsPathFullyQualified(scratch) && !Path.Exists(scratch),"fresh absolute test directory required");
        string sprites = Directory.CreateDirectory(Path.Combine(scratch,"raw")).FullName;
        string scenes = Directory.CreateDirectory(Path.Combine(scratch,"scenes")).FullName;
        string output = Path.Combine(scratch,"content");
        for (int i=0;i<4;++i) File.WriteAllBytes(Path.Combine(sprites,$"f{i}.spr"),Sample(i));
        var fields = new[] {
            new { Key="model",Value="SPRITES\\F0.SPR" }, new { Key="EndSprite",Value="sprites/f1.spr" },
            new { Key="texture",Value="sprites/f2.spr" }, new { Key="shootmodel",Value="sprites/f3.spr" }
        };
        const float scale = .0254f;
        var data = new TextAsset {Id="mock/gameplay.htext",Text=JsonSerializer.Serialize(new {game="bsp30",scale,entities=new[]{fields}})};
        Directory.CreateDirectory(Path.Combine(scenes,"mock"));
        using (var file = File.Create(Path.Combine(scenes,data.Id))) EditorAssetBinarySerializer.Serialize(file,data);
        File.WriteAllText(Path.Combine(scenes,"scenes.json"), JsonSerializer.Serialize(new { scale, scenes = new[]{new { map="mock" }} }));
        using var result = JsonDocument.Parse(WindowsLibrary.PackageSprites(sprites,scenes,output,scale,["sprites/f1.spr"]));
        Require(result.RootElement.GetProperty("references").GetInt32()==4 &&
            result.RootElement.GetProperty("files").GetInt32()==21,"selection and deduplication");
        Load(output,true);

        int serial = 0;
        void Reject(byte[] input,string source="sprites/bad.spr")
        {
            File.WriteAllBytes(Path.Combine(sprites,"bad.spr"),input);
            try { WindowsLibrary.PackageSprites(sprites,null,Path.Combine(scratch,$"reject-{++serial}"),scale,[source]); }
            catch (InvalidDataException) { return; }
            throw new InvalidDataException("Accepted malformed sprite case "+serial);
        }
        Reject(Sample(1),"sprites/../raw/bad.spr");
        Reject(Sample(1),"sprites/unknown.spr");
        Reject(Sample(1)[..^1]);
        Reject([..Sample(1),0]);
        foreach (int at in new[]{0,4,8,12,20,24,28,36,40,810,822,826})
        {
            var bad=Sample(1);
            bad[at]=at is 20 or 24 ? (byte)0 : (byte)0xff;
            Reject(bad);
        }
    }
}
#endif
