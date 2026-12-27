using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using helengine.directx11;
using helengine.editor;
using helengine.files;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    /// <summary>Cook and validate the shared MeshUnlit shader package for an offline HELE content root.</summary>
    public static ShaderAsset CompileUnlitShader(string target) => BspSceneSource.CompileShader(target);

    /// <summary>Converts one verified BSP export to a self-contained Helengine content root.</summary>
    public static string WriteScene(string root, string target, float scale) => WriteScenes([root], target, scale);

    /// <summary>Stages a set of maps sharing one native shader package. All material, model
    /// and texture IDs are map-qualified so a scene change cannot hit a different map's cache entry.</summary>
    public static string WriteScenes(string[] roots, string target, float scale)
    {
        ArgumentNullException.ThrowIfNull(roots);
        Check(roots.Length > 0 && float.IsFinite(scale) && scale > 0, "Expected maps and a positive finite scale");
        Check(Path.IsPathFullyQualified(target) && !Path.Exists(target), "Use a fresh absolute content directory");
        var maps = roots.Select(path => new BspSceneSource(path)).ToArray();
        Check(maps.Select(map => map.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == maps.Length,
            "Duplicate BSP name in scene set");
        using var shader = BspSceneSource.CompileShader(target);
        var scenes = maps.Select(map => map.Write(target, scale, shader)).ToArray();
        var result = JsonSerializer.Serialize(new { shader = shader.Id, target = shader.TargetName, scale, scenes });
        using var index = File.Open(Path.Combine(target,"scenes.json"), FileMode.CreateNew, FileAccess.Write);
        index.Write(Encoding.UTF8.GetBytes(result));
        return result;
    }

    sealed class BspSceneSource
    {
        readonly string source;
        readonly JsonElement level;
        readonly Dictionary<string,string> hashes = new(StringComparer.Ordinal);
        public string Name { get; }

        public BspSceneSource(string source)
        {
            Check(Path.IsPathFullyQualified(source), "Expected an absolute BSP export directory");
            this.source = source;
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(source,"level.json")));
            level = document.RootElement.Clone();
            var inputs = level.GetProperty("inputs").EnumerateObject()
                .Where(i => i.Name.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase)).ToArray();
            Check(inputs.Length == 1 && Regex.IsMatch(inputs[0].Name, @"\A[a-zA-Z0-9][a-zA-Z0-9_-]{0,95}\.[bB][sS][pP]\z"),
                "Expected one simple BSP file name");
            Name = inputs[0].Name[..^4].ToLowerInvariant();
            Check(Name is not ("cooked" or "studio") && !Regex.IsMatch(Name, @"\A(con|prn|aux|nul|com[0-9]|lpt[0-9])\z"),
                "Reserved BSP map name");
            Check(level.GetProperty("summary").GetProperty("game").GetString() is "bsp30" or "vbsp20",
                "Expected BSP 30 or VBSP 20");
            Check(level.TryGetProperty("metadata",out var metadata) && metadata.GetString()=="gameplay.htext",
                "This BSP export lacks HELE gameplay data. Convert the BSP with the current harness first.");
            foreach (var record in level.GetProperty("records").EnumerateArray())
            {
                if (record.GetProperty("state").GetString() is not ("model" or "texture" or "gameplay")) continue;
                var detail = record.GetProperty("detail");
                Check(hashes.TryAdd(detail.GetProperty("Id").GetString()!, detail.GetProperty("sha256").GetString()!),
                    "Duplicate HELE identity in BSP export");
            }
        }

        static string AuthorId(string id) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..32];

        static void Identify(Asset asset, string id)
        {
            asset.Id = id;
            asset.AuthoringAssetId = AuthorId(id);
            asset.RuntimeAssetId = RuntimeAssetIdGenerator.Generate(id);
        }

        static FileStream Create(string target, string relative)
        {
            var path = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite);
        }

        T Read<T>(string id) where T:Asset
        {
            Check(id == "gameplay.htext" || Regex.IsMatch(id,@"\A(htex|hmodel)/[0-9A-F]{24}\.\1\z"),
                "Bad HELE path in BSP export");
            using var file = File.OpenRead(Path.Combine(source, id));
            Check(hashes.TryGetValue(id, out var expected) && Hash(file)==expected, "BSP export hash mismatch for " + id);
            file.Position = 0;
            if (PackagedAssetBinarySerializer.Deserialize(file) is not T asset || asset.Id != id)
                throw new InvalidDataException("BSP export type or identity mismatch for " + id);
            return asset;
        }

        static SceneAssetReference Reference(FileStream file, Asset asset)
        {
            file.Position = 0;
            return SceneAssetReferenceFactory.CreateFileSystemReference(
                asset.AuthoringAssetId, asset.Id, "sha256:" + Hash(file).ToLowerInvariant());
        }

        public static ShaderAsset CompileShader(string target)
        {
            var shaderPath = Path.Combine(AppContext.BaseDirectory, UnlitShaderId + ".hlsl");
            var builder = new DirectX11ShaderAssetBuilder(AppContext.BaseDirectory, new ShaderModel(5,0));
            using var shader = builder.BuildFromFile(shaderPath, UnlitShaderId);
            string id = ShaderRuntimeMaterialLoader.ResolveShaderPackagePath(shader.Id, ShaderCompileTarget.DirectX11);
            using var file = Create(target,id);
            EditorAssetBinarySerializer.Serialize(file,shader);
            file.Position = 0;
            var read = ShaderAssetBinarySerializer.Deserialize(file);
            Check(read.Id == UnlitShaderId && read.TargetName == "dx11" && read.Binaries.Length == 2 &&
                read.Binaries.All(b => b.Bytecode.AsSpan().StartsWith("DXBC"u8)) &&
                read.Programs.SelectMany(p => p.Bindings).Any(b => b.Name=="TransformBuffer" && b.Slot==0 && b.Size==64) &&
                read.Programs.SelectMany(p => p.Bindings).Any(b => b.Name=="BaseColorBuffer" && b.Slot==3 && b.Size==16) &&
                read.Programs.SelectMany(p => p.Bindings).Any(b => b.Name=="AlphaMaskBuffer" && b.Slot==4 && b.Size==16) &&
                read.Programs.SelectMany(p => p.Bindings).Any(b => b.Name=="DiffuseTexture"),
                "DX11 unlit shader package failed validation");
            return read;
        }

        SceneAssetReference WriteModel(string target, string local, int triangles, string name, float scale)
        {
            using var model = Read<ModelAsset>(local);
            int vertices = model.Positions.Length;
            Check(vertices > 0 && model.Normals.Length==vertices && model.TexCoords.Length==vertices &&
                model.Indices32.Length == checked(triangles*3) && model.Indices32.All(i=>i<vertices) &&
                model.Submeshes.Length == 1 && model.Submeshes[0].MaterialSlotName == name,
                "Invalid BSP batch " + local);
            Identify(model, CanonicalPackagedAssetPath.Normalize(Name+"/"+local));
            for (int i = 0; i < vertices; ++i)
            {
                var p = model.Positions[i];
                var n = model.Normals[i];
                model.Positions[i] = new(p.X*scale, p.Z*scale, -p.Y*scale);
                model.Normals[i] = new(n.X, n.Z, -n.Y);
                Check(double.IsFinite((double)model.Positions[i].Length()), "Invalid scaled BSP vertex");
            }
            using var file = Create(target,model.Id);
            EditorAssetBinarySerializer.Serialize(file,model);
            file.Position = 0;
            using var read = (ModelAsset)PackagedAssetBinarySerializer.Deserialize(file);
            Check(read.Id == model.Id && read.RuntimeAssetId == model.RuntimeAssetId &&
                read.Positions.SequenceEqual(model.Positions) && read.Normals.SequenceEqual(model.Normals) &&
                read.Indices32.SequenceEqual(model.Indices32) && read.TexCoords.SequenceEqual(model.TexCoords) &&
                read.Submeshes.Single().MaterialSlotName==name, "Converted BSP mesh changed");
            return Reference(file, model);
        }

        (string Id,bool Alpha) WriteTexture(string target, string local)
        {
            using var image = Read<TextureAsset>(local);
            Identify(image, CanonicalPackagedAssetPath.Normalize(Name+"/"+local));
            string path = ShaderRuntimeMaterialLoader.ResolveImportedTexturePackagePath(image.Id);
            using var file = Create(target,path);
            EditorAssetBinarySerializer.Serialize(file,image);
            file.Position = 0;
            using var read = (TextureAsset)PackagedAssetBinarySerializer.Deserialize(file);
            Check(read.Id==image.Id && read.RuntimeAssetId==image.RuntimeAssetId &&
                read.Width==image.Width && read.Height==image.Height && read.Colors.SequenceEqual(image.Colors),
                "Converted BSP texture changed");
            bool alpha=false;
            for(int i=3;i<image.Colors.Length;i+=4)
                if(image.Colors[i]!=255) { alpha=true; break; }
            return (image.Id,alpha);
        }

        static SceneAssetReference WriteMaterial(string target, string id, string texture, bool masked, ShaderAsset shader,
            BspSceneLayout.Style style,bool textureAlpha)
        {
            using var material = Unlit(id,texture,masked,style.Opacity,style.Additive,MathF.BitIncrement(.25f),textureAlpha);
            Identify(material,id);
            using var file = Create(target,id);
            ShaderMaterialAssetBinarySerializer.Serialize(file,material);
            file.Position = 0;
            using var read = ShaderMaterialAssetBinarySerializer.Deserialize(file);
            using var layout = MaterialLayoutBuilder.Build(read,shader);
            Check(read.Id==id && read.RuntimeAssetId==material.RuntimeAssetId && read.DiffuseTextureAssetId==texture &&
                read.ShaderAssetId==shader.Id && !read.CastsShadows && !read.ReceivesShadows &&
                read.RenderState.BlendMode==material.RenderState.BlendMode && read.RenderState.DepthTestEnabled &&
                read.RenderState.DepthWriteEnabled==material.RenderState.DepthWriteEnabled &&
                layout.FindTextureBindingIndex("DiffuseTexture")>=0 &&
                read.ConstantBuffers.All(buffer=>layout.FindConstantBufferBindingIndex(buffer.Name)>=0) &&
                read.ConstantBuffers.Length==material.ConstantBuffers.Length &&
                read.ConstantBuffers.Zip(material.ConstantBuffers).All(pair =>
                    pair.First.Name==pair.Second.Name && pair.First.Data.SequenceEqual(pair.Second.Data)),
                "Converted BSP material changed");
            return Reference(file, material);
        }

        // Same tagged field layout used by GeneratedSceneComponentAuthoringService.CreateMeshPayload.
        // Individual reference bodies are serialized by helengine.files.
        static byte[] MeshComponentPayload(SceneAssetReference model, SceneAssetReference material)
        {
            static void WriteReference(EngineBinaryWriter output, SceneAssetReference reference)
            {
                // The editor's tagged-field API uses core's binary writer. The file serializer
                // uses its own writer type. Preserve its exact reference bytes without a length prefix.
                using var bytes = new MemoryStream();
                using (var writer = files.EngineBinaryWriter.Create(bytes, EngineBinaryEndianness.LittleEndian))
                    SceneEntityPayloadFormat.WriteSceneAssetReference(writer, reference);
                output.WriteByte(1);
                foreach (byte value in bytes.GetBuffer().AsSpan(0, (int)bytes.Length)) output.WriteByte(value);
            }
            var fields = new EditorTaggedSceneComponentFieldWriter();
            fields.WriteField("Model", writer => WriteReference(writer,model));
            fields.WriteField("Materials", writer => {
                writer.WriteInt32(1);
                WriteReference(writer,material);
            });
            fields.WriteField("RenderOrder3D", writer => writer.WriteByte(0));
            return fields.BuildPayload();
        }

        // Use exactly the schema selected by the managed reader. These three field bodies are
        // asset references and a byte, so they need no numeric or platform-specific rewriting.
        static readonly MemberInfo[] MeshMembers = ScenePersistenceMemberOrdering.OrderMembers(
            typeof(MeshComponent).GetMembers(BindingFlags.Instance|BindingFlags.Public)
                .Where(ScenePersistenceValueWalker.IsSerializableMember));

        static byte[] PackageMesh(byte[] tagged)
        {
            using var input = new MemoryStream(tagged,false);
            using var reader = EngineBinaryReader.Create(input,EngineBinaryEndianness.LittleEndian);
            Check(reader.ReadByte()==EditorTaggedSceneComponentPayloadFormat.CurrentVersion,
                "Unsupported editor mesh component version");
            reader.NumericPolicy = RealBinaryCodec.ReadAndValidatePolicy(reader,
                EditorTaggedSceneComponentPayloadFormat.AuthoringNumericPolicy);
            Check(reader.ReadInt32()==MeshMembers.Length, "The engine's mesh component schema has changed");
            var fields = new Dictionary<string,byte[]>(StringComparer.Ordinal);
            for (int i=0;i<MeshMembers.Length;++i)
                Check(fields.TryAdd(reader.ReadString(),reader.ReadByteArray()), "Duplicate editor mesh field");
            Check(input.Position==input.Length,"Trailing editor mesh data");

            using var output = new MemoryStream();
            using var writer = EngineBinaryWriter.Create(output,EngineBinaryEndianness.LittleEndian);
            writer.NumericPolicy = RealRepresentation.Policy;
            writer.WriteByte(AutomaticScriptComponentRuntimeDeserializer.CurrentVersion);
            RealBinaryCodec.WritePolicy(writer,writer.NumericPolicy);
            writer.WriteInt32(MeshMembers.Length);
            foreach (var member in MeshMembers)
            {
                Type expected = member.Name switch {
                    nameof(MeshComponent.Model) => typeof(RuntimeModel),
                    nameof(MeshComponent.Materials) => typeof(RuntimeMaterial[]),
                    nameof(MeshComponent.RenderOrder3D) => typeof(byte),
                    _ => throw new InvalidDataException("Unsupported mesh member " + member.Name)
                };
                if (ScenePersistenceValueWalker.GetMemberValueType(member)!=expected ||
                    !fields.TryGetValue(member.Name,out var data))
                    throw new InvalidDataException("Mismatched mesh member " + member.Name);
                foreach (byte value in data) writer.WriteByte(value);
            }
            return output.ToArray();
        }

        static SceneAsset SaveScene(string target,SceneAsset scene)
        {
            using var file = Create(target,scene.Id);
            EditorAssetBinarySerializer.Serialize(file,scene);
            file.Position = 0;
            var read = (SceneAsset)PackagedAssetBinarySerializer.Deserialize(file);
            Check(read.Id == scene.Id && read.RuntimeAssetId==scene.RuntimeAssetId &&
                read.RootEntities.Length == scene.RootEntities.Length &&
                read.AssetReferences.Length == scene.AssetReferences.Length &&
                read.RootEntities.Zip(scene.RootEntities).All(pair =>
                    pair.First.Id==pair.Second.Id && pair.First.Name==pair.Second.Name &&
                    pair.First.Components.Single().Payload.SequenceEqual(pair.Second.Components.Single().Payload)),
                "Converted BSP scene or component changed");
            return read;
        }

        JsonElement ReadGameplay()
        {
            var metadata = Read<TextAsset>("gameplay.htext");
            using var json = JsonDocument.Parse(metadata.Text);
            var data = json.RootElement;
            Check(data.GetProperty("version").GetInt32()==1 &&
                data.GetProperty("game").GetString()==level.GetProperty("summary").GetProperty("game").GetString() &&
                JsonElement.DeepEquals(data.GetProperty("inputs"),level.GetProperty("inputs")),
                "BSP gameplay source does not match the render models");
            return data.Clone();
        }

        string WriteGameplay(string target, float scale, JsonElement data, BspSceneLayout geometry, List<object> surfaces)
        {
            // Entity pair arrays keep duplicate outputs in their original order. The runtime
            // consumes only metric volumes, anchors and the collision decision for each group.
            var metadata=new TextAsset();
            var payload = data.EnumerateObject().ToDictionary(property => property.Name,
                property => (object)property.Value, StringComparer.Ordinal);
            payload.Remove("bounds");
            payload.Remove("liquids");
            payload["version"]=2;
            payload.Add("scale",scale);
            payload.Add("geometry",geometry.Package(surfaces));
            if (data.TryGetProperty("visibility",out var tree) && tree.ValueKind!=JsonValueKind.Null)
            {
                Check(data.GetProperty("game").GetString()=="bsp30","Unexpected visibility format");
                var visibility=tree.Deserialize<GoldVisibility>() ?? throw new InvalidDataException("Invalid visibility");
                payload["visibility"]=visibility.Metric(scale);
            }
            if (data.TryGetProperty("collisionHulls",out var hullData))
            {
                Check(data.GetProperty("game").GetString()=="bsp30","Unexpected collision hull format");
                var hulls=hullData.Deserialize<GoldCollisionHulls>() ?? throw new InvalidDataException("Invalid collision hulls");
                payload["collisionHulls"]=hulls.Metric(scale,data.GetProperty("bounds").GetArrayLength());
            }
            if (data.TryGetProperty("navigation",out var graph) && graph.ValueKind!=JsonValueKind.Null)
            {
                var nav=graph.Deserialize<GoldNavigation.Graph>() ?? throw new InvalidDataException("Invalid navigation graph");
                Check(data.GetProperty("inputs").GetProperty("graphs/"+Name+".nod").GetString()==nav.Sha256,
                    "Mismatched navigation revision");
                payload["navigation"]=new GoldNavigation.Graph(nav.Sha256,
                    nav.Nodes.Select(n=>new GoldNavigation.Node(n.X*scale,n.Y*scale,n.Z*scale,n.Type)).ToArray(),
                    nav.Links.Select(l=>l with { Cost=l.Cost*scale }).ToArray());
            }
            metadata.Text = JsonSerializer.Serialize(payload);
            Identify(metadata, Name+"/gameplay.htext");
            using var file = Create(target,metadata.Id);
            EditorAssetBinarySerializer.Serialize(file,metadata);
            file.Position = 0;
            var read = (TextAsset)PackagedAssetBinarySerializer.Deserialize(file);
            Check(read.Id == metadata.Id && read.Text == metadata.Text, "Converted BSP gameplay data changed");
            using var entities = Create(target,Name+"/entities.json");
            JsonSerializer.Serialize(entities,data.GetProperty("entities"));
            return metadata.Id;
        }

        public object Write(string target, float scale, ShaderAsset shader)
        {
            var scene = new SceneAsset();
            string authoring = Name+"/authoring.helen";
            Identify(scene,authoring);
            var meshes = new List<SceneEntityAsset>();
            var references = new List<SceneAssetReference>();
            var textures = new Dictionary<string,(string Id,bool Alpha)>(StringComparer.Ordinal);
            var materials = new Dictionary<(string, bool, byte, bool, bool), SceneAssetReference>();
            var gameplay=ReadGameplay();
            bool vbsp=gameplay.GetProperty("game").GetString()=="vbsp20";
            var geometry=new BspSceneLayout(gameplay,level.GetProperty("poses"),scale);
            if(level.TryGetProperty("collisionCandidates",out var candidates))
            {
                foreach(var row in candidates.EnumerateArray())
                {
                    int group=row.GetProperty("brush").GetInt32();
                    if(!geometry.AcceptHidden(group))continue;
                    int count=row.GetProperty("triangles").GetInt32();
                    string local=row.GetProperty("model").GetString()!;
                    var modelRef=WriteModel(target,local,count,"aaatrigger",scale);
                    geometry.AddCollider(group,modelRef.RelativePath,count);
                }
            }
            var surfaces = new List<object>();
            int total = 0, refractive = 0, refractiveTriangles = 0;
            foreach (var row in level.GetProperty("surfaces").EnumerateArray())
            {
                string name = row.GetProperty("name").GetString()!;
                int brush = row.GetProperty("brush").GetInt32();
                int triangles = row.GetProperty("triangles").GetInt32();
                string model = row.GetProperty("model").GetString()!;
                string? localTexture = row.GetProperty("texture").GetString();
                Check(brush>=0 && triangles>0 && !string.IsNullOrWhiteSpace(name),"Invalid brush or material in BSP scene");
                var modelRef = WriteModel(target,model,triangles,name,scale);
                if(localTexture==null)
                {
                    // Only the verified map-local refraction material has no base map.
                    // Keep its solid triangles without submitting an opaque fallback.
                    Check(vbsp && Regex.IsMatch(name,
                        $@"\Amaps/{Regex.Escape(Name)}/glass/glasswindow_refract01(_-?[0-9]+){{3}}\z"),
                        $"Missing required texture for {Name}/{name}");
                    geometry.AddGlassCollider(brush,modelRef.RelativePath,triangles);
                    refractive++;
                    refractiveTriangles=checked(refractiveTriangles+triangles);
                    continue;
                }
                references.Add(modelRef);
                if (!textures.TryGetValue(localTexture, out var image))
                    textures.Add(localTexture, image = WriteTexture(target,localTexture));
                string texture=image.Id;
                bool textureAlpha=vbsp && image.Alpha &&
                    (name.Contains("glass") || name.Contains("grate") || name.Contains("fence"));
                bool masked = name.StartsWith('{');
                var style=geometry.Surface(brush,name);
                var key=(texture,masked,style.Opacity,style.Additive,textureAlpha);
                if (!materials.TryGetValue(key,out var materialRef))
                {
                    string path = $"{Name}/hmat/{materials.Count:D5}.hasset";
                    materialRef = WriteMaterial(target,path,texture,masked,shader,style,textureAlpha);
                    references.Add(materialRef);
                    materials.Add(key,materialRef);
                }
                uint id = checked((uint)meshes.Count + 1);
                meshes.Add(new SceneEntityAsset {
                    Id=id, Name=$"{Name}/{brush}/{id}", LayerMask=1, IsStatic=brush==0, Enabled=style.Opacity!=0,
                    LocalScale=float3.One, LocalOrientation=float4.Identity,
                    Components=[new SceneComponentAssetRecord {
                        ComponentKey=$"mesh-{id}", ComponentTypeId="helengine.MeshComponent",
                        Payload=MeshComponentPayload(modelRef,materialRef)
                    }]
                });
                surfaces.Add(new { id, group=brush, name, model=modelRef.RelativePath, material=materialRef.RelativePath,
                    texture, triangles, solid=style.Solid, opacity=style.Opacity, additive=style.Additive, textureAlpha });
                total = checked(total+triangles);
            }
            var summary = level.GetProperty("summary");
            Check(meshes.Count > 0 && meshes.Count+refractive==summary.GetProperty("materials").GetInt32() &&
                total+refractiveTriangles==summary.GetProperty("triangles").GetInt32(),"Incomplete BSP scene");
            string metadata = WriteGameplay(target,scale,gameplay,geometry,surfaces);
            scene.RootEntities = meshes.ToArray();
            scene.AssetReferences = references.ToArray();
            scene = SaveScene(target,scene);
            foreach (var entity in scene.RootEntities)
            {
                var component = entity.Components.Single();
                Check(component.ComponentTypeId==typeof(MeshComponent).FullName,"Unexpected component during packaging");
                component.Payload = PackageMesh(component.Payload);
            }
            Identify(scene,Name+"/scene.helen");
            SaveScene(target,scene);
            using (var file = Create(target,Name+"/level.json"))
            {
                JsonSerializer.Serialize(file,new { summary, inputs=level.GetProperty("inputs"),
                    poses=level.GetProperty("poses"), metadata, scale, authoring, scene=scene.Id, surfaces },
                    new JsonSerializerOptions { WriteIndented=true });
            }
            return new { map=Name, authoring, scene=scene.Id, metadata, models=meshes.Count, materials=materials.Count,
                textures=textures.Count, triangles=total, refractive, refractiveTriangles };
        }
    }
}
