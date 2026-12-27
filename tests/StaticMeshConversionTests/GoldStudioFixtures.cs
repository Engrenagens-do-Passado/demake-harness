using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using helengine;
using helengine.demake.windows;
using helengine.skinning.runtime;
#if HELENGINE_SCENE_COOK
using helengine.files;
using System.Text.Json.Nodes;
#endif

internal static class GoldStudioFixtures
{
    const int Bones = 244, Body = 468, Models = 544, Meshes = 768, Joints = 808, Vertices = 816;
    const int Normals = 864, Strip = 912, Fan = 948, Boxes = 984, Textures = 1048, Families = 1208, Pixels = 1216;
    const string Manifest = "studio/sample/studio.json";

    static void I(byte[] b, int p, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(p),v);
    static void H(byte[] b, int p, int v) => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(p),checked((short)v));
    static void F(byte[] b, int p, float v) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(p),v);
    static void Text(byte[] b, int p, string s) => Encoding.ASCII.GetBytes(s).CopyTo(b,p);
    static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidDataException("Studio fixture: " + label);
    }

    // Two joints, one body/blank pair, a four-corner strip, a four-corner fan and reversible skins.
    static byte[] Sample()
    {
        byte[] b = new byte[Pixels + 2*772];
        Text(b,0,"IDST"); I(b,4,10); Text(b,8,"ignored/path/sample.mdl"); I(b,72,b.Length);
        I(b,140,2); I(b,144,Bones);
        Text(b,Bones,"root node"); I(b,Bones+32,-1);
        F(b,Bones+64,10); F(b,Bones+68,20); F(b,Bones+72,30); F(b,Bones+84,MathF.PI/2);
        Text(b,Bones+112,"arm/left"); I(b,Bones+112+32,0); F(b,Bones+112+64,1);
        I(b,156,2); I(b,160,Boxes);
        for (int i=0;i<2;i++)
        {
            // Two volumes on the same child. The rotated parent must not affect their local coordinates.
            int p=Boxes+32*i;
            I(b,p,1); I(b,p+4,i==0 ? 11 : 0);
            F(b,p+8,-2+i); F(b,p+12,-3); F(b,p+16,-4);
            F(b,p+20,5); F(b,p+24,6+i); F(b,p+28,7);
        }
        I(b,204,1); I(b,208,Body);
        Text(b,Body,"gear"); I(b,Body+64,2); I(b,Body+68,1); I(b,Body+72,Models);
        Text(b,Models,"cover"); Text(b,Models+112,"blank");
        I(b,Models+72,2); I(b,Models+76,Meshes);
        I(b,Models+80,4); I(b,Models+84,Joints); I(b,Models+88,Vertices);
        I(b,Models+92,4); I(b,Models+96,Joints+4); I(b,Models+100,Normals);
        b.AsSpan(Joints,8).Fill(1);
        for (int v = 0; v < 4; v++)
        {
            F(b,Vertices+12*v,v%2); F(b,Vertices+12*v+4,v/2);
            F(b,Normals+12*v+8,-1);
        }
        I(b,180,2); I(b,184,Textures); I(b,188,Pixels);
        I(b,192,2); I(b,196,2); I(b,200,Families);
        H(b,Families,0); H(b,Families+2,1); H(b,Families+4,1); H(b,Families+6,0);
        for (int j = 0; j < 2; j++)
        {
            int m = Meshes + j*20, x = Textures + j*80, block = Pixels + j*772;
            int command = j == 0 ? Strip : Fan;
            I(b,m,2); I(b,m+4,command); I(b,m+8,j); I(b,m+12,4);
            H(b,command,j == 0 ? 4 : -4);
            int[] order = j == 0 ? [0,1,2,3] : [0,1,3,2];
            for (int k = 0; k < order.Length; k++)
            {
                int at = command + 2 + k*8;
                H(b,at,order[k]); H(b,at+2,order[k]); H(b,at+4,k-1); H(b,at+6,2-k);
            }
            Text(b,x,j == 0 ? "masked.bmp" : "plain.bmp");
            I(b,x+64,j == 0 ? 64 : 0); I(b,x+68,2); I(b,x+72,2); I(b,x+76,block);
            b[block+1] = 1; b[block+2] = 2; b[block+3] = 255;
            b[block+4] = 127; b[block+8] = 63; b[block+12] = 31;
            b[block+4+255*3] = 234;
        }
        return b;
    }

    static string FileId(JsonElement e, string field) => e.GetProperty(field).GetString()!;

    static void CheckText(string directory, string id)
    {
        using var input = File.OpenRead(Path.Combine(directory,id));
        var asset = (TextAsset)PackagedAssetBinarySerializer.Deserialize(input);
        string json = Path.Combine(directory,Path.ChangeExtension(id,".json"));
        Require(asset.Id == id && asset.RuntimeAssetId != 0 && asset.Text == File.ReadAllText(json), "native metadata");
    }

#if HELENGINE_SCENE_COOK
    static void ValidateBoxMetadata(string root)
    {
        using var core = new Core(new CoreInitializationOptions {ContentStreamSource=new HostFileSystemContentStreamSource(root)});
        core.Initialize(null,null,null,new PlatformInfo("test","1"));
        const string id="studio/sample/studio.htext";
        var actor=new AnimatedModelDefinition(core.ContentManager,id);
        Require(actor.JointBoxes.Count==2 && actor.JointBoxes[0].Joint==1 && actor.JointBoxes[0].Group==11 &&
            actor.JointBoxes[1].Group==0 && actor.JointBoxes[0].Min==new float3(-2*.0254f,-4*.0254f,-6*.0254f) &&
            actor.JointBoxes[1].Max==new float3(5*.0254f,7*.0254f,3*.0254f),"HELE joint-local bounds");
        var json = core.ContentManager.Load<TextAsset>(id,RuntimeContentProcessorIds.TextAsset).Text;
        int number=0;
        AnimatedModelDefinition Load(Action<JsonObject> modify)
        {
            var data = JsonNode.Parse(json)!.AsObject();
            modify(data);
            var key=$"studio/sample/check{++number}.htext";
            data["summary"]!["metadata"]=key;
            var asset=new TextAsset {Id=key,Text=data.ToJsonString()};
            using (var file=File.Open(Path.Combine(root,key),FileMode.CreateNew,FileAccess.Write))
                EditorAssetBinarySerializer.Serialize(file,asset);
            return new AnimatedModelDefinition(core.ContentManager,key);
        }
        void Reject(Action<JsonObject> modify)
        {
            try { Load(modify); }
            catch(InvalidDataException) { return; }
            throw new InvalidDataException("Invalid joint box metadata accepted: "+number);
        }
        Require(Load(data=>{data.Remove("hitboxes");data["summary"]!.AsObject().Remove("hitboxes");}).JointBoxes.Count==0,
            "legacy actor without joint metadata");
        Reject(data=>data.Remove("hitboxes"));
        Reject(data=>data["summary"]!["hitboxes"]=3);
        Reject(data=>data["summary"]!["joints"]=int.MaxValue);
        Reject(data=>data["hitboxes"]![0]!["joint"]=2);
        Reject(data=>data["hitboxes"]![0]!["group"]=-1);
        Reject(data=>data["hitboxes"]![0]!["min"]=new JsonArray(0,1));
        Reject(data=>data["hitboxes"]![0]!["min"]![1]="NaN");
        Reject(data=>data["hitboxes"]![1]!["max"]![2]=-9);
    }
#endif

    static void ValidateSet(string scratch)
    {
        var main = Directory.CreateDirectory(Path.Combine(scratch,"main")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(scratch,"other")).FullName;
        string list = Path.Combine(scratch,"models.json");
        string first = Path.Combine(main,"first.mdl"), second = Path.Combine(other,"second.mdl");
        File.WriteAllBytes(first,Sample());
        File.WriteAllBytes(second,Sample());
        var package = Path.Combine(scratch,"selection");
        File.WriteAllText(list,"[\"FIRST.mdl\",\"second.mdl\"]");
        WindowsLibrary.ConvertStudioSet(main,package,list,other);
        CheckText(package,"studio-set.htext");
        var runtime = Path.Combine(scratch,"runtime-only");
        foreach (var source in Directory.EnumerateFiles(package,"*",SearchOption.AllDirectories))
        {
            if (Path.GetExtension(source) == ".json") continue;
            string target = Path.Combine(runtime,Path.GetRelativePath(package,source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source,target);
        }
        GoldStudioPackageChecks.Run(runtime);
        string pixelFile = Directory.EnumerateFiles(runtime,"*.htex",SearchOption.AllDirectories).First();
        using (var stream = File.Open(pixelFile,FileMode.Append,FileAccess.Write)) stream.WriteByte(0);
        bool corrupted = false;
        try { GoldStudioPackageChecks.Run(runtime); }
        catch (InvalidDataException e) when (e.Message.Contains("content mismatch",StringComparison.Ordinal))
        {
            corrupted = true;
        }
        Require(corrupted,"tampered texture detection");
        using (var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(package,"studio-set.json"))))
        {
            var summary = json.RootElement.GetProperty("summary");
            Require(summary.GetProperty("complete").GetBoolean() && summary.GetProperty("converted").GetInt32() == 2 &&
                    summary.GetProperty("fromFallback").GetInt32() == 1 && summary.GetProperty("triangles").GetInt32() == 8,
                    "primary and secondary selection");
        }

        void RejectSet(string path, string profile, bool report)
        {
            string where = Path.Combine(scratch,path);
            File.WriteAllText(list,profile);
            try { WindowsLibrary.ConvertStudioSet(main,where,list,other); }
            catch (InvalidDataException)
            {
                Require(File.Exists(Path.Combine(where,"studio-set.json")) == report, "incomplete set state");
                Require(!File.Exists(Path.Combine(where,"studio-set.htext")), "incomplete runtime set published");
                return;
            }
            throw new InvalidDataException("Studio accepted profile: " + profile);
        }
        RejectSet("duplicate","[\"First.mdl\",\"first.mdl\"]",false);
        RejectSet("traversal","[\"../other/second.mdl\"]",false);
        var obsolete = Sample();
        I(obsolete,4,9);
        File.WriteAllBytes(Path.Combine(main,"second.mdl"),obsolete);
        RejectSet("rejected","[\"second.mdl\",\"missing.mdl\",\"first.mdl\"]",true);
        using (var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(scratch,"rejected","studio-set.json"))))
        {
            var report = json.RootElement.GetProperty("summary");
            Require(!report.GetProperty("complete").GetBoolean() && report.GetProperty("missing").GetInt32() == 1 &&
                    report.GetProperty("rejected").GetInt32() == 1 && report.GetProperty("converted").GetInt32() == 1 &&
                    report.GetProperty("fromFallback").GetInt32() == 0, "rejected override cannot use secondary input");
        }
        var textureOnly = Sample();
        textureOnly.AsSpan(140,40).Clear();
        textureOnly.AsSpan(204,40).Clear();
        File.WriteAllBytes(Path.Combine(other,"secondt.mdl"),textureOnly);
        var group = new byte[76];
        Text(group,0,"IDSQ"); I(group,4,10); I(group,72,group.Length);
        File.WriteAllBytes(Path.Combine(other,"second01.mdl"),group);
        string all = Path.Combine(scratch,"all-models");
        WindowsLibrary.ConvertStudioSet(other,all,"--all");
        using var coverage = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(all,"studio-set.json")));
        var inventory = coverage.RootElement.GetProperty("summary");
        Require(inventory.GetProperty("companions").GetInt32() == 2 && inventory.GetProperty("selected").GetInt32() == 1,
                "companion discovery");
    }

    static void Validate(string directory, int sources)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory,Manifest)));
        var doc = json.RootElement;
        CheckText(directory,"studio/sample/studio.htext");
        var boxes=doc.GetProperty("hitboxes");
        Require(doc.GetProperty("summary").GetProperty("hitboxes").GetInt32()==2 &&
            boxes.GetArrayLength()==2 && boxes[0].GetProperty("group").GetInt32()==11 &&
            boxes[1].GetProperty("group").GetInt32()==0,"authored group order");
        for (int i=0;i<2;i++)
        {
            var min=boxes[i].GetProperty("min");
            var max=boxes[i].GetProperty("max");
            Require(boxes[i].GetProperty("joint").GetInt32()==1 &&
                min[0].GetSingle()==(-2+i)*.0254f && min[1].GetSingle()==-4*.0254f &&
                min[2].GetSingle()==(-6-i)*.0254f && max[0].GetSingle()==5*.0254f &&
                max[1].GetSingle()==7*.0254f && max[2].GetSingle()==3*.0254f,"local box axes and scale");
        }
        Require(doc.GetProperty("inputs").EnumerateObject().Count() == sources, "source count");
        Require(doc.GetProperty("clips").ValueKind == JsonValueKind.Null, "unexpected clip conversion");
        var models = doc.GetProperty("models");
        Require(models.GetArrayLength() == 2 && models[1].GetProperty("model").ValueKind == JsonValueKind.Null &&
                models[1].GetProperty("skin").ValueKind == JsonValueKind.Null, "blank body selection");
        var entry = models[0];
        Require(entry.GetProperty("base").GetInt32() == 1 && entry.GetProperty("index").GetInt32() == 0 &&
                FileId(entry,"bodyPart") == "gear" && FileId(entry,"name") == "cover", "body metadata");
        foreach (var path in Directory.EnumerateFiles(directory,"*",SearchOption.AllDirectories))
            CanonicalPackagedAssetPath.ValidateCanonical(Path.GetRelativePath(directory,path).Replace('\\','/'));
        var id = FileId(entry,"model");
        using var file = File.OpenRead(Path.Combine(directory,id));
        using var model = (ModelAsset)PackagedAssetBinarySerializer.Deserialize(file);
        Require(model.Id == id && model.RuntimeAssetId != 0 && model.Positions.Length == 8 &&
                model.Indices32.SequenceEqual(new uint[]{0,2,1,2,3,1,4,6,5,4,7,6}), "strip and fan parity");
        Require(model.Submeshes[0].IndexCount == 6 && model.Submeshes[1].IndexStart == 6 &&
                model.TexCoords[0] == new float2(-.5f,1), "UVs and material spans");
        Require((model.Positions[0] - new float3(10,30,-21)*.0254f).Length() < 1e-6 &&
                (model.Positions[1] - new float3(10,30,-22)*.0254f).Length() < 1e-6 &&
                (model.Positions[2] - new float3(9,30,-21)*.0254f).Length() < 1e-6 &&
                (model.Normals[0]+float3.UnitY).Length() < 1e-6, "joint transform, scale and handedness");
        using var skinFile = File.OpenRead(Path.Combine(directory,FileId(entry,"skin")));
        var skin = SkinBinding.Read(skinFile,model);
        using var release = (object)skin as IDisposable;
        Require(skin.Joints.Length == 2 && skin.Joints[1].Path == "root%20node/arm%2Fleft" &&
                skin.Joints[1].Parent == 0 && skin.Offsets.SequenceEqual(Enumerable.Range(0,9)) &&
                skin.Points.All(p => p.Joint == 1 && p.Weight == 1), "skin hierarchy and weights");
        var families = doc.GetProperty("families");
        var materials = entry.GetProperty("materials");
        for (int j = 0; j < 2; j++)
        {
            var slot = materials[j];
            Require(FileId(slot,"slot") == model.Submeshes[j].MaterialSlotName &&
                    slot.GetProperty("skinRef").GetInt32() == j && families[1][j].GetInt32() == 1-j,
                    "material binding and alternate family");
            var texture = FileId(slot,"texture");
            using var pixels = File.OpenRead(Path.Combine(directory,"cooked","imported",texture));
            using var image = (TextureAsset)PackagedAssetBinarySerializer.Deserialize(pixels);
            Require(image.Id == texture && image.Width == 2 && image.Height == 2 &&
                    image.Colors.SequenceEqual(new byte[]{127,0,0,255,0,63,0,255,0,0,31,255,234,0,0,j==0?(byte)0:(byte)255}),
                    "indexed texture palette and alpha mask");
            using var state = File.OpenRead(Path.Combine(directory,FileId(slot,"material")));
            using var material = (ShaderMaterialAsset)ShaderMaterialAssetBinarySerializer.Deserialize(state);
            var mask = material.ConstantBuffers.Single(c => c.Name == "AlphaMaskBuffer");
            Require(material.Id == FileId(slot,"material") && material.DiffuseTextureAssetId == image.Id &&
                    BinaryPrimitives.ReadSingleLittleEndian(mask.Data) == 1-j, "unlit material linkage");
        }
    }

    public static void Run(string scratch)
    {
        Require(Path.IsPathFullyQualified(scratch) && !Path.Exists(scratch), "expected fresh scratch directory");
        Directory.CreateDirectory(scratch);
        string path = Path.Combine(scratch,"sample.mdl");
        string output = Path.Combine(scratch,"embedded");
        var original = Sample();
        File.WriteAllBytes(path,original);
        WindowsLibrary.ConvertStudio(path,output,false);
        Validate(output,1);
        Require(File.ReadAllBytes(path).SequenceEqual(original), "input mutation");
        int rejected = 0;
        void Reject(Action<byte[]> change, string label)
        {
            var input = Sample();
            change(input);
            File.WriteAllBytes(path,input);
            string broken = Path.Combine(scratch,$"broken-{rejected}");
            try { WindowsLibrary.ConvertStudio(path,broken,false); }
            catch (InvalidDataException)
            {
                Require(!File.Exists(Path.Combine(broken,Manifest)), "incomplete library published");
                rejected++;
                return;
            }
            throw new InvalidDataException("Studio accepted: " + label);
        }
        Reject(b => Text(b,0,"IDSQ"),"sequence group as primary");
        Reject(b => I(b,4,11),"newer version");
        Reject(b => I(b,72,b.Length-1),"declared size");
        Reject(b => I(b,144,int.MaxValue),"bone offset");
        Reject(b => I(b,Bones+112+32,1),"joint cycle");
        Reject(b => I(b,156,-1),"negative box count");
        Reject(b => I(b,156,int.MaxValue),"oversized box table");
        Reject(b => I(b,160,b.Length-32),"truncated box table");
        Reject(b => I(b,160,Bones),"box table over skeleton");
        Reject(b => I(b,Boxes,2),"unknown box joint");
        Reject(b => I(b,Boxes+4,-1),"negative box group");
        Reject(b => F(b,Boxes+8,float.NaN),"non-finite box");
        Reject(b => F(b,Boxes+12,7),"reversed box");
        Reject(b => F(b,Boxes+16,7),"empty box");
        Reject(b => I(b,Body+68,0),"body selector base");
        Reject(b => I(b,Models+88,int.MaxValue),"vertex extent");
        Reject(b => F(b,Vertices,float.NaN),"non-finite vertex");
        Reject(b => b[Joints+4] = 0,"mismatched normal joint");
        Reject(b => H(b,Strip,2),"short strip");
        Reject(b => H(b,Fan,-5),"excess triangles");
        Reject(b => H(b,Strip+2,4),"bad vertex");
        Reject(b => H(b,Fan+4,4),"bad normal");
        Reject(b => H(b,Strip+34,3),"missing terminator");
        Reject(b => I(b,Meshes+20,3),"missing triangle");
        Reject(b => F(b,Normals+8,-2),"non-unit normal");
        Reject(b => H(b,Families+4,2),"bad alternate texture");
        Reject(b => I(b,Textures+76,b.Length-1),"truncated palette");
        Reject(b => I(b,Textures+80+76,Pixels),"overlapping textures");
        Reject(b => I(b,Textures+80+68,1),"incompatible skin dimensions");
        Reject(b => I(b,Textures+64,32),"unsupported additive material");
        Reject(b => I(b,180,0),"missing texture companion");

        var unnamed = Sample();
        unnamed[Bones+112] = 0;
        I(unnamed,156,0); I(unnamed,160,0);
        F(unnamed,Normals+8,0);
        var item = Path.Combine(scratch,"thing(large).mdl");
        File.WriteAllBytes(item,unnamed);
        var itemOutput = Path.Combine(scratch,"unnamed");
        WindowsLibrary.ConvertStudio(item,itemOutput,false);
        using (var itemJson = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(itemOutput,"studio/thing(large)/studio.json"))))
        {
            var part = itemJson.RootElement.GetProperty("models")[0];
            Require(itemJson.RootElement.GetProperty("hitboxes").GetArrayLength()==0,"absent source boxes");
            using var stream = File.OpenRead(Path.Combine(itemOutput,FileId(part,"model")));
            using var mesh = (ModelAsset)PackagedAssetBinarySerializer.Deserialize(stream);
            using var file = File.OpenRead(Path.Combine(itemOutput,FileId(part,"skin")));
            var skin = SkinBinding.Read(file,mesh);
            using var release = (object)skin as IDisposable;
            Require(skin.Joints[1].Path == "root%20node/$joint1" && mesh.Normals[0] == float3.Zero,
                    "unnamed joints and stored zero normals");
        }
        byte[] split = original[..Textures], companion = original.ToArray();
        I(split,72,split.Length); split.AsSpan(180,24).Clear();
        companion.AsSpan(140,40).Clear(); companion.AsSpan(204,40).Clear();
        File.WriteAllBytes(path,split);
        File.WriteAllBytes(Path.Combine(scratch,"samplet.mdl"),companion);
        var external = Path.Combine(scratch,"external");
        WindowsLibrary.ConvertStudio(path,external,false);
        Validate(external,2);
        foreach (var packed in Directory.EnumerateFiles(output,"*",SearchOption.AllDirectories))
        {
            if (Path.GetExtension(packed) is ".json" or ".htext") continue;
            var other = Path.Combine(external,Path.GetRelativePath(output,packed));
            Require(File.ReadAllBytes(other).SequenceEqual(File.ReadAllBytes(packed)), "embedded / external mismatch");
        }
        ValidateSet(scratch);
#if HELENGINE_SCENE_COOK
        ValidateBoxMetadata(output);
#endif
        Console.WriteLine($"GOLD_STUDIO_OK embedded=1 external=1 rejected={rejected} set=OK");
    }
}
