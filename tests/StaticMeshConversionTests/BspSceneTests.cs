using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using helengine;
using helengine.demake.windows;
using helengine.directx11;
using helengine.editor;

internal static class BspSceneTests
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidDataException("BSP scene failed: " + label);
    }

    static void Reject(Action operation, string label)
    {
        try { operation(); } catch (InvalidDataException) { return; }
        throw new InvalidDataException("BSP scene accepted " + label);
    }

    /// <summary>Exercises the engine's managed component registry and real DX11 resources.
    /// No window, swap chain, game executable or input backend is created.</summary>
    public static void Load(string root)
    {
        if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("Expected an absolute package root");
        using var index = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"scenes.json")));
        var entries = index.RootElement.GetProperty("scenes").EnumerateArray()
            .Select(item=>new RuntimeSceneCatalogEntry(item.GetProperty("map").GetString()!,
                CanonicalPackagedAssetPath.ValidateCanonical(item.GetProperty("scene").GetString()!))).ToArray();
        Check(entries.Length>0,"no scenes");
        using var catalog = new RuntimeSceneCatalog(entries);
        var textures = new HashSet<DirectX11TextureResource>();
        int count = 0;
        using (var core = new Core(new CoreInitializationOptions {
            ContentStreamSource = new HostFileSystemContentStreamSource(root),
            RuntimeComponentDeserializerFactory = new AutomaticRuntimeComponentDeserializerFactory(),
            SceneCatalog = catalog
        }))
        {
            var dx = new DirectX11Renderer3D();
            core.Initialize(dx,dx.Render2D,null,new PlatformInfo("windows","1"));
            float scale=index.RootElement.GetProperty("scale").GetSingle();
            ValidateLoads(core,entries,scale,textures,ref count);
            Console.WriteLine($"dx11 textures={textures.Count} retainedAfterUnload={textures.Count(t => t.Resource!=null)}");
            var reloaded = new HashSet<DirectX11TextureResource>();
            int reloadedCount=0;
            ValidateLoads(core,entries,scale,reloaded,ref reloadedCount);
            Check(count==reloadedCount && reloaded.Count==textures.Count && !reloaded.Overlaps(textures),
                "reload creates fresh DX11 texture resources");
            Console.WriteLine($"dx11 reloaded={reloaded.Count} retainedAfterUnload={reloaded.Count(t => t.Resource!=null)}");
        }
        Check(textures.All(t=>t.Texture==null && t.Resource==null),"texture release on Core disposal");
        Console.WriteLine($"BSP_SCENE_LOAD_OK scenes={entries.Length} meshes={count} dx11");
    }

    static void ValidateLoads(Core core, RuntimeSceneCatalogEntry[] entries, float scale,
        HashSet<DirectX11TextureResource> textures, ref int count)
    {
        var manager = core.SceneManager;
        foreach (var entry in entries)
        {
            manager.LoadScene(entry.SceneId,SceneLoadMode.Single);
            manager.CommitPendingOperationsAtFrameBoundary();
            var scene = manager.LoadedScenes.Single();
            Check(scene.SceneId==entry.SceneId,"scene replacement");
            string metadata = entry.SceneId+"/gameplay.htext";
            var gameplay = core.ContentManager.Load<TextAsset>(metadata,RuntimeContentProcessorIds.TextAsset);
            using var parsed = JsonDocument.Parse(gameplay.Text);
            var geometry = parsed.RootElement.GetProperty("geometry");
            var surfaces = geometry.GetProperty("surfaces");
            Check(parsed.RootElement.GetProperty("version").GetInt32()==2 &&
                geometry.GetProperty("anchors").GetArrayLength()==parsed.RootElement.GetProperty("entities").GetArrayLength() &&
                !parsed.RootElement.TryGetProperty("bounds",out _),"missing metric geometry");
            Check(gameplay.Id==metadata && surfaces.GetArrayLength()==scene.RootEntities.Count &&
                parsed.RootElement.GetProperty("scale").GetSingle()==scale,
                "packaged surfaces");
            for (int i=0;i<scene.RootEntities.Count;++i)
            {
                var entity = scene.RootEntities[i];
                var expected = surfaces[i];
                Check(entity.SceneEntityRuntimeId==(uint)i+1 &&
                    expected.GetProperty("id").GetUInt32()==entity.SceneEntityRuntimeId,"runtime mesh ID");
                var mesh = entity.Components.OfType<MeshComponent>().Single();
                string modelId=CanonicalPackagedAssetPath.ValidateCanonical(expected.GetProperty("model").GetString()!);
                using var raw = core.ContentManager.Load<ModelAsset>(modelId,RuntimeContentProcessorIds.ModelAsset);
                Check(raw.Id==modelId && mesh.Model is DirectX11ModelResource model &&
                    model.VertexBuffer!=null && model.IndexBuffer!=null && model.VertexCount==raw.Positions.Length &&
                    model.IndexCount==expected.GetProperty("triangles").GetInt32()*3 &&
                    model.BoundsMin==raw.Positions.Aggregate(float3.Min) &&
                    model.BoundsMax==raw.Positions.Aggregate(float3.Max),"DX11 geometry and bounds");
                string textureId=CanonicalPackagedAssetPath.ValidateCanonical(expected.GetProperty("texture").GetString()!);
                using var image = core.ContentManager.Load<TextureAsset>(
                    ShaderRuntimeMaterialLoader.ResolveImportedTexturePackagePath(textureId),RuntimeContentProcessorIds.TextureAsset);
                var material=(ShaderRuntimeMaterial)mesh.Materials.Single();
                var texture=(DirectX11TextureResource)material.ResolvePrimaryTexture();
                textures.Add(texture);
                Check(material.Id==expected.GetProperty("material").GetString() &&
                    material.Layout.ShaderAssetId=="MeshUnlit" && texture.Resource!=null && texture.Texture!=null &&
                    image.Id==textureId && image.Width==texture.Width && image.Height==texture.Height &&
                    !material.CastsShadows && !material.ReceivesShadows,"DX11 material and imported texture");
                bool masked=expected.GetProperty("name").GetString()!.StartsWith('{');
                Check(material.TryResolveConstantBufferData("AlphaMaskBuffer",out var mask) &&
                    mask.Length==16 && BinaryPrimitives.ReadSingleLittleEndian(mask)==(masked?1:0) &&
                    BinaryPrimitives.ReadSingleLittleEndian(mask.AsSpan(4))==MathF.BitIncrement(.25f),
                    "DX11 cutout selection");
                byte opacity=expected.GetProperty("opacity").GetByte();
                bool additive=expected.GetProperty("additive").GetBoolean();
                bool textureAlpha=expected.TryGetProperty("textureAlpha",out var alpha) && alpha.GetBoolean();
                var blend=additive ? MaterialBlendMode.Additive :
                    opacity<255 || textureAlpha ? MaterialBlendMode.AlphaBlend : MaterialBlendMode.Opaque;
                Check(entity.Enabled==(opacity!=0) && material.RenderState.BlendMode==blend &&
                    material.RenderState.DepthTestEnabled && material.RenderState.DepthWriteEnabled==(blend==MaterialBlendMode.Opaque) &&
                    material.TryResolveConstantBufferData("BaseColorBuffer",out var tint) && tint.Length==16 &&
                    BinaryPrimitives.ReadSingleLittleEndian(tint)==(additive ? opacity/255f : 1) &&
                    BinaryPrimitives.ReadSingleLittleEndian(tint.AsSpan(12))==(additive ? 1 : opacity/255f),
                    "DX11 opacity, visibility and depth state");
                count++;
            }
        }
        manager.UnloadScene(entries[^1].SceneId);
        manager.CommitPendingOperationsAtFrameBoundary();
        Check(manager.LoadedScenes.Count==0 && manager.ActiveOwnedModelReferenceCount==0 &&
            manager.ActiveOwnedMaterialReferenceCount==0,"engine release");
        Check(textures.Count>0 && textures.All(t=>t.IsDisposed && t.Texture==null && t.Resource==null),
            "imported texture release before Core disposal");
    }

    public static void Run(string scratch)
    {
        if (!Path.IsPathFullyQualified(scratch) || Path.Exists(scratch))
            throw new ArgumentException("Expected a fresh absolute test directory");
        string fixtures = Path.Combine(scratch,"fixtures");
        BspFixtures.Run(fixtures);
        CheckBrushSolidity(scratch,Path.Combine(fixtures,"gold","maps","sample.bsp"));
        BspSceneColliderTests.Run(scratch,Path.Combine(fixtures,"gold","maps","sample.bsp"));
        string root = Path.Combine(fixtures,"gold","valid");
        string target = Path.Combine(scratch,"content");
        string scenePath = "sample/authoring.helen";
        string asset(string path) => Path.Combine(target,path);
        string before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,"level.json"))));
        Reject(() => WindowsLibrary.WriteScenes([],target,1),"empty set");
        Reject(() => WindowsLibrary.WriteScene(root,target,float.NaN),"bad scale");
        Reject(() => WindowsLibrary.WriteScenes([root,root],target,1),"duplicate IDs");
        WindowsLibrary.WriteScene(root,target,.25f);
        Reject(() => WindowsLibrary.WriteScene(root,target,1),"existing output");
        Check(before==Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,"level.json")))),
            "source mutation");
        Check(File.Exists(asset("scenes.json")), "missing completion marker");
        using var stream = File.OpenRead(asset(scenePath));
        var scene = (SceneAsset)PackagedAssetBinarySerializer.Deserialize(stream);
        Check(scene.Id==scenePath && scene.AssetReferences.Length==2 && scene.RuntimeAssetId!=0, "scene identity");
        var entity = scene.RootEntities.Single();
        Check(entity.Enabled && entity.Name=="sample/0/1" && entity.LocalScale==float3.One &&
            entity.LocalPosition==float3.Zero && entity.LayerMask==1, "entity placement");
        var component = entity.Components.Single();
        Check(component.ComponentTypeId=="helengine.MeshComponent", "mesh type");
        using var payload = new MemoryStream(component.Payload);
        using var fieldReader = EngineBinaryReader.Create(payload,EngineBinaryEndianness.LittleEndian);
        Check(fieldReader.ReadByte()==EditorTaggedSceneComponentPayloadFormat.CurrentVersion,"tagged mesh version");
        Check(RealBinaryCodec.ReadPolicy(fieldReader).Identity==EditorTaggedSceneComponentPayloadFormat.AuthoringNumericPolicy.Identity,
            "tagged mesh numeric profile");
        Check(fieldReader.ReadInt32()==3,"mesh field count");
        var fields = new Dictionary<string,byte[]>();
        for (int i=0;i<3;++i) fields.Add(fieldReader.ReadString(),fieldReader.ReadByteArray());
        Check(payload.Position==payload.Length && fields["RenderOrder3D"].SequenceEqual(new byte[]{0}),
            "tagged mesh payload");
        SceneAssetReference Resolve(string field)
        {
            using var data = new MemoryStream(fields[field]);
            using var reader = EngineBinaryReader.Create(data,EngineBinaryEndianness.LittleEndian);
            if (field=="Materials") Check(reader.ReadInt32()==1,"material slots");
            var reference = SceneAssetReferenceFactory.ReadOptionalReference(reader);
            var expected = scene.AssetReferences.Single(r=>r.RelativePath==reference.RelativePath);
            string digest = "sha256:"+Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(asset(reference.RelativePath))));
            Check(data.Position==data.Length && reference.AssetId==expected.AssetId &&
                reference.ContentHash==digest && expected.ContentHash==digest, "asset reference " + field);
            return reference;
        }

        var mesh = Resolve("Model");
        using var meshFile = File.OpenRead(asset(mesh.RelativePath));
        using var model = (ModelAsset)PackagedAssetBinarySerializer.Deserialize(meshFile);
        Check(model.Id==mesh.RelativePath && model.Positions[1]==new float3(4,0,0) &&
            model.Positions[2]==new float3(0,0,-4) && model.Normals[0]==float3.UnitY &&
            model.Positions.Aggregate(float3.Min)==new float3(0,0,-4) &&
            model.Positions.Aggregate(float3.Max)==new float3(4,0,0), "axis, scale and bounds");
        var mat = Resolve("Materials");
        using var materialFile = File.OpenRead(asset(mat.RelativePath));
        using var material = ShaderMaterialAssetBinarySerializer.Deserialize(materialFile);
        Check(material.Id==mat.RelativePath && material.RenderState.CullMode==MaterialCullMode.None &&
            !material.CastsShadows && !material.ReceivesShadows, "material flags");
        string textureId = material.DiffuseTextureAssetId;
        using var imageFile = File.OpenRead(asset(ShaderRuntimeMaterialLoader.ResolveImportedTexturePackagePath(textureId)));
        using var image = (TextureAsset)PackagedAssetBinarySerializer.Deserialize(imageFile);
        Check(image.Id==textureId && image.Id.StartsWith("sample/htex/", StringComparison.Ordinal) &&
            image.Colors.AsSpan(0,4).SequenceEqual(new byte[]{255,0,0,255}), "texture");
        using var shaderFile = File.OpenRead(asset(ShaderRuntimeMaterialLoader.ResolveShaderPackagePath(
            material.ShaderAssetId,ShaderCompileTarget.DirectX11)));
        using var shader = ShaderAssetBinarySerializer.Deserialize(shaderFile);
        using var layout = MaterialLayoutBuilder.Build(material,shader);
        Check(shader.Binaries.Any(b=>b.ProgramName==material.VertexProgram) &&
            shader.Binaries.Any(b=>b.ProgramName==material.PixelProgram), "DX11 programs");
        using var cutout = WindowsLibrary.Unlit("test.hasset",textureId,true);
        using var glass = WindowsLibrary.Unlit("glass.hasset",textureId,false,40);
        using var pane = WindowsLibrary.Unlit("pane.hasset",textureId,false,textureAlpha:true);
        Check(pane.RenderState.BlendMode==MaterialBlendMode.AlphaBlend && pane.RenderState.DepthTestEnabled &&
            !pane.RenderState.DepthWriteEnabled &&
            BinaryPrimitives.ReadSingleLittleEndian(pane.ConstantBuffers[0].Data.AsSpan(12))==1,
            "per-pixel alpha leaves the authored opacity intact");
        using var beam = WindowsLibrary.Unlit("beam.hasset",textureId,false,50,true);
        Check(glass.RenderState.BlendMode==MaterialBlendMode.AlphaBlend && !glass.RenderState.DepthWriteEnabled &&
            glass.RenderState.DepthTestEnabled && BinaryPrimitives.ReadSingleLittleEndian(glass.ConstantBuffers[0].Data.AsSpan(12))==40/255f &&
            beam.RenderState.BlendMode==MaterialBlendMode.Additive && !beam.RenderState.DepthWriteEnabled &&
            beam.RenderState.DepthTestEnabled && BinaryPrimitives.ReadSingleLittleEndian(beam.ConstantBuffers[0].Data)==50/255f,
            "glass and additive states");
        Check(BinaryPrimitives.ReadSingleLittleEndian(cutout.ConstantBuffers[1].Data)==1 &&
            BinaryPrimitives.ReadSingleLittleEndian(material.ConstantBuffers[1].Data)==0, "alpha mask split");
        using var gameplayFile = File.OpenRead(asset("sample/gameplay.htext"));
        var gameplay = (TextAsset)PackagedAssetBinarySerializer.Deserialize(gameplayFile);
        using var parsed = JsonDocument.Parse(gameplay.Text);
        Check(gameplay.Id=="sample/gameplay.htext" && parsed.RootElement.GetProperty("entities")[0][2]
            .GetProperty("Value").GetString()=="second", "ordered outputs");
        var geometry=parsed.RootElement.GetProperty("geometry");
        var volume=geometry.GetProperty("volumes")[1];
        Check(volume[0].GetDouble()==-3 && volume[4].GetDouble()==3.75 &&
            geometry.GetProperty("surfaces")[0].GetProperty("solid").GetBoolean(),"metric volume and world solidity");
        Load(target);
        CheckPackage(scratch,target,parsed.RootElement.GetProperty("inputs").GetProperty("sample.bsp").GetString()!);
        Console.WriteLine("BSP_SCENE_OK");
    }

    static void CheckBrushSolidity(string scratch,string sample)
    {
        (string Kind,int Flags,int Skin,bool Solid)[] cases=[
            ("func_rotating",81,0,false), ("func_rotating",17,0,true),
            ("func_rotating",8,0,true), ("func_door_rotating",64,0,true),
            ("func_water",0,-3,false), ("func_water",0,-1,false),
            ("func_door",0,0,true), ("func_door",0,-3,false),
            ("func_train",8,-3,false), ("func_train",0,0,true)
        ];
        // Extend the synthetic world with one independent triangle per brush.
        byte[] source=File.ReadAllBytes(sample);
        int triangle=BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(4+7*8));
        int count=cases.Length+1;
        var entities=new System.Text.StringBuilder("{\"classname\" \"worldspawn\"}\n");
        var poses=new WindowsLibrary.BrushPose[cases.Length];
        for(int i=0;i<cases.Length;i++)
        {
            var c=cases[i];
            entities.Append($"{{\"classname\" \"{c.Kind}\" \"model\" \"*{i+1}\" \"spawnflags\" \"{c.Flags}\" " +
                $"\"skin\" \"{c.Skin}\" \"rendermode\" \"2\" \"renderamt\" \"40\"}}\n");
            poses[i]=new(i+1,32*(i+1),0,0,true);
        }
        byte[] text=System.Text.Encoding.ASCII.GetBytes(entities.Append('\0').ToString());
        int faces=source.Length, models=faces+20*count, strings=models+64*count;
        var bytes=new byte[strings+text.Length];
        source.CopyTo(bytes,0);
        void Put(int at,int value)=>BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at),value);
        void Lump(int id,int start,int size){ Put(4+8*id,start); Put(8+8*id,size); }
        Lump(0,strings,text.Length);
        Lump(7,faces,20*count);
        Lump(14,models,64*count);
        text.CopyTo(bytes,strings);
        for(int i=0;i<count;i++)
        {
            source.AsSpan(triangle,20).CopyTo(bytes.AsSpan(faces+i*20));
            Put(models+i*64+56,i);
            Put(models+i*64+60,1);
        }
        string path=Path.Combine(Path.GetDirectoryName(sample)!,"solids.bsp");
        File.WriteAllBytes(path,bytes);
        string export=Path.Combine(scratch,"solids-export"), package=Path.Combine(scratch,"solids-content");
        WindowsLibrary.ConvertBsp(path,export,poses);
        WindowsLibrary.WriteScene(export,package,.25f);
        using var input=File.OpenRead(Path.Combine(package,"solids","gameplay.htext"));
        var data=(TextAsset)PackagedAssetBinarySerializer.Deserialize(input);
        using var parsed=JsonDocument.Parse(data.Text);
        var surfaces=parsed.RootElement.GetProperty("geometry").GetProperty("surfaces")
            .EnumerateArray().ToDictionary(row=>row.GetProperty("group").GetInt32());
        Check(surfaces.Count==count && surfaces[0].GetProperty("solid").GetBoolean(),"brush world");
        for(int i=0;i<cases.Length;i++)
        {
            var s=surfaces[i+1];
            Check(s.GetProperty("solid").GetBoolean()==cases[i].Solid &&
                s.GetProperty("opacity").GetInt32()==40 && !s.GetProperty("additive").GetBoolean(),
                $"brush {cases[i]}");
        }
    }

    static void CheckPackage(string scratch,string target,string hash)
    {
        string profile=Directory.CreateDirectory(Path.Combine(scratch,"profile")).FullName;
        string runtime=Path.Combine(scratch,"runtime");
        string Build()=>WindowsLibrary.PackageScenes(profile,target,null,runtime);
        void Write(string path,object data)=>File.WriteAllBytes(Path.Combine(profile,path),JsonSerializer.SerializeToUtf8Bytes(data));
        void Controls(string key)=>Write("input.json",new { Context=10, Bindings=new[]{ new { Id=11,Name="test",Key=key } } });
        void Map(string revision)=>Write("maps.json",new[]{new WindowsLibrary.BspMapPlan("sample",revision,[],[])});
        Write("scene.json",new { Scale=.25f });
        Controls("W");
        Map(new string('0',64));
        Reject(()=>Build(),"unmatched scene revision");
        Map(hash);
        Controls("BogusKey");
        Reject(()=>Build(),"unknown keyboard control");
        Reject(()=>WindowsLibrary.BuildActionMap(Path.Combine(profile,"input.json")),"invalid standalone input");
        Controls("Pointer.0");
        Reject(()=>Build(),"numeric pointer control");
        Controls("Pointer.Primary");
        Check(!Directory.Exists(runtime),"invalid package published");
        Build();
        var savedMap=File.ReadAllBytes(Path.Combine(runtime,helengine.files.InputActionMapFile.RelativePath));
        Check(WindowsLibrary.BuildActionMap(Path.Combine(profile,"input.json")).AsSpan().SequenceEqual(savedMap),
            "standalone action mapping differs from scene package");
        var files=Directory.EnumerateFiles(runtime,"*",SearchOption.AllDirectories).ToArray();
        Check(files.All(p=>Path.GetExtension(p)!=".json" && Path.GetFileName(p)!="authoring.helen" &&
            File.ReadAllBytes(p).AsSpan().StartsWith("HELE"u8)),"non-runtime content");
        var map=helengine.files.InputActionMapFile.Read(File.ReadAllBytes(
            Path.Combine(runtime,helengine.files.InputActionMapFile.RelativePath)));
        Check(map.Count==1 && map.Require("test").Id.Value==11 && map.GetAction(0).GetBinding(0).Control==
            new InputControlId(InputDeviceKind.Pointer,InputControlKind.Button,0,(int)InputPointerButton.Primary),"input context lost");
        using var input=File.OpenRead(Path.Combine(runtime,"settings/startup.htext"));
        var boot=(TextAsset)PackagedAssetBinarySerializer.Deserialize(input);
        using var json=JsonDocument.Parse(boot.Text);
        Check(json.RootElement.GetProperty("Revisions")[0].GetProperty("Sha256").GetString()==hash,"startup revision lost");
        Reject(()=>Build(),"overwrite runtime");
        runtime=Path.Combine(scratch,"invalid-package");
        File.WriteAllBytes(Path.Combine(target,"unexpected.mdl"),"IDST"u8.ToArray());
        Reject(()=>Build(),"source file mixed with package");
        Check(!Directory.Exists(runtime),"partial invalid package");
        Console.WriteLine("HELE_PACKAGE_OK startup inputs revision no-sidecars no-overwrite");
    }
}
