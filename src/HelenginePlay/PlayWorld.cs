using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using helengine.desktop.runtime;
using helengine.demake.windows;
using helengine.files;

namespace helengine.demake.play;

/// <summary>One triangle after the instance and source-to-Helengine basis transforms.</summary>
public readonly record struct PlayTriangle(Vector3 A,Vector3 B,Vector3 C,string Model,string Material)
{
    /// <summary>Source component of the placement. Zero for scenes without per-component identifiers.</summary>
    public int Component {get;init;}
}

/// <summary>Checked HELE placement, rendering and capture for a game-owned simulation.
/// Loading geometry alone does not start a renderer, encoder or simulation.</summary>
public sealed partial class PlayWorld : IDisposable
{
    readonly string root,output;
    readonly float scale;
    readonly Action<PlayTriangle>? triangle;
    readonly bool graphics;
    readonly Core core=null!;
    readonly HelengineFrameProbe renderer=null!;
    readonly List<Entity> nodes=[];
    readonly Dictionary<string,(RuntimeModel Model,RuntimeMaterial[] Palette)> models=[];
    HelengineVideo? video;
    Entity eye=null!;
    CameraComponent camera=null!;
    int fps,materialCount;
    public Core Core=>core;
    public IReadOnlyList<Entity> Nodes=>nodes;
    public int MaterialCount=>materialCount;
    public int MeshCount=>meshes;
    public int MissingBindings=>missing;
    public int HiddenBindings=>hidden;
    public int Draws=>renderer.Submitted;
    public long Frames=>video?.FrameCount??0;
    public CameraComponent Camera=>camera;
    public Entity Eye=>eye;

    PlayWorld(string root,string? scratch,float scale,Action<PlayTriangle>? triangle,double stepSeconds)
    {
        if(!Path.IsPathFullyQualified(root) || !Directory.Exists(root))throw new DirectoryNotFoundException(root);
        if(!float.IsFinite(scale) || scale<=0)throw new ArgumentOutOfRangeException(nameof(scale));
        this.root=root;
        this.triangle=triangle;
        this.scale=scale;
        graphics=scratch!=null;
        output=scratch??"";
        if(scratch==null)return;
        if(!Path.IsPathFullyQualified(output))throw new ArgumentException("Expected an absolute scratch path");
        Directory.CreateDirectory(output);
        try
        {
            var shader=WindowsLibrary.CompileUnlitShader(output);
            release.Push(shader.Dispose);
            core=new Core(new CoreInitializationOptions {
                ContentStreamSource=new HostFileSystemContentStreamSource(output),
                PhysicsFixedStepSeconds=stepSeconds
            });
            release.Push(core.Dispose);
            renderer=new HelengineFrameProbe();
            core.Initialize(renderer,renderer.Render2D,null,new PlatformInfo("windows","1"));
        }
        catch { Dispose();throw; }
    }

    public static PlayWorld Create(string scratch,double stepSeconds=1d/60)
    {
        if(!Path.IsPathFullyQualified(scratch))throw new ArgumentException("Expected an absolute scratch path");
        Directory.CreateDirectory(scratch);
        return new PlayWorld(scratch,scratch,1,null,stepSeconds);
    }

    public static PlayWorld Load(string root,string scratch,float scale=1,Action<PlayTriangle>? triangle=null,
        double stepSeconds=1d/60)
    {
        var world=new PlayWorld(root,scratch,scale,triangle,stepSeconds);
        try { world.LoadWorld();return world; }
        catch { world.Dispose();throw; }
    }

    public static void ReadGeometry(string root,float scale,Action<PlayTriangle> triangle)
    {
        ArgumentNullException.ThrowIfNull(triangle);
        using var world=new PlayWorld(root,null,scale,triangle,1d/60);
        world.LoadWorld();
    }

    void LoadWorld()
    {
        bool instances=File.Exists(Path.Combine(root,"world.json"));
        if(instances==File.Exists(Path.Combine(root,"level.json")))
            throw new InvalidDataException("Expected exactly one world.json or level.json");
        if(instances)Instances(Read<World>(Path.Combine(root,"world.json")));
        else Surfaces();
        if(graphics && placed==0)throw new InvalidDataException("No renderable placements");
    }

    void Emit(ModelAsset raw,Matrix4x4 transform,string label,Func<int,string> material,int component=0)
    {
        if(triangle==null)return;
        var vertices=new Vector3[raw.Positions.Length];
        for(int i=0;i<vertices.Length;i++)
        {
            var p=raw.Positions[i];
            vertices[i]=Vector3.Transform(new Vector3((float)p.X,(float)p.Y,(float)p.Z),transform);
        }
        Vector3 At(int index)=>vertices[raw.Indices32 is {Length:>0} ? raw.Indices32[index] : raw.Indices16[index]];
        for(int i=0;i<raw.Submeshes.Length;i++)
        {
            var part=raw.Submeshes[i];
            if(part.IndexCount%3!=0)throw new InvalidDataException("Expected triangles in "+label);
            string surface=material(i);
            for(int j=part.IndexStart;j<part.IndexStart+part.IndexCount;j+=3)
                triangle(new PlayTriangle(At(j),At(j+1),At(j+2),label,surface){Component=component});
        }
    }

    // Mirrors SceneFootage's checked material and model import. All inputs stay read-only.
    sealed record Entry(string Id,string File,string HeleSha256,float UTiling=1,float VTiling=1,bool? Masked=null);
    sealed record Manifest(Entry[] Assets);
    sealed record Placement(string Model,float[] Matrix,string[]? Materials=null,int Component=0);
    sealed record Binding(string Model,int Part,string Material,int? Bitmap,float U,float V,bool DiffuseTiling=false);
    sealed record World(Placement[] Placements,Binding[] Bindings,bool InspectionColors=false,bool YRight=false,
        Dictionary<string,string>? Diffuse=null);
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive=true };
    readonly Dictionary<(string,bool,bool),RuntimeMaterial> materials=[];
    readonly Stack<Action> release=[];
    int placed,meshes,missing,masked,transparent,hidden,bindings;
    static T Read<T>(string path) where T:class =>
        JsonSerializer.Deserialize<T>(File.ReadAllBytes(path),Json) ?? throw new InvalidDataException(path);
    static float3 V(Vector3 v)=>new(v.X,v.Y,v.Z);

    Entity Node(string name)
    {
        var n=core.EntityFactory.Create(name);
        n.InitChildren();
        n.InitComponents();
        n.LayerMask=1;
        n.LocalScale=float3.One;
        n.LocalOrientation=float4.Identity;
        release.Push(n.Dispose);
        return n;
    }

    T Load<T>(Entry entry,string? sourceDirectory=null) where T:Asset,IDisposable
        => ReadAsset<T>(sourceDirectory??root,entry);

    /// <summary>Read a single asset from a checked HELE index. Caller owns the returned asset.</summary>
    public static T OpenAsset<T>(string directory,string id) where T:Asset,IDisposable
    {
        if(!Path.IsPathFullyQualified(directory))throw new ArgumentException("Expected absolute asset directory.");
        var entry=Read<Manifest>(Path.Combine(directory,"assets.json")).Assets.Single(a=>a.Id==id);
        if(string.IsNullOrEmpty(entry.HeleSha256))throw new InvalidDataException("Missing HELE hash "+id);
        return ReadAsset<T>(directory,entry);
    }

    static T ReadAsset<T>(string directory,Entry entry) where T:Asset,IDisposable
    {
        bool indexed=entry.HeleSha256.Length!=0;
        if(Path.IsPathRooted(entry.File) || (indexed
            ? !Regex.IsMatch(entry.File,@"\A[a-zA-Z0-9_-]+\.(texture|model)\z")
            : !Regex.IsMatch(entry.File,@"\A(htex|hmodel)/[0-9A-F]{24}\.\1\z")))
            throw new InvalidDataException("Unexpected HELE file name "+entry.File);
        using var file=File.OpenRead(Path.Combine(directory,entry.File));
        if(indexed)
        {
            if(!Convert.ToHexString(SHA256.HashData(file)).Equals(entry.HeleSha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("HELE checksum "+entry.Id);
            file.Position=0;
        }
        var precision=indexed ? new NumericPrecisionPolicy(32,32) : new NumericPrecisionPolicy(64,64);
        using var rejected = new CheckedAsset<T>(PackagedAssetBinarySerializer.Deserialize(file,precision));
        return rejected.Take(entry.Id,file,indexed);
    }

    sealed class CheckedAsset<T>(object raw):IDisposable where T:Asset,IDisposable
    {
        bool taken;
        public T Take(string id,Stream file,bool indexed)
        {
            if(raw is not T asset || file.Position!=file.Length || id!=asset.Id ||
                (indexed && asset.RuntimeAssetId!=RuntimeAssetIdGenerator.Generate(id)))
                throw new InvalidDataException("HELE identity or length "+id);
            taken=true;
            return asset;
        }
        public void Dispose(){if(!taken && raw is IDisposable disposable)disposable.Dispose();}
    }

    // Stable pseudocolor for untextured slots, explicitly opted into by the scene.
    static byte[] InspectionColor(string label)
    {
        byte[] hash=SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(label));
        int value=62+hash[0]/2;
        return [(byte)(value+hash[1]/6),(byte)(value+hash[2]/7),(byte)(value+hash[3]/5),255];
    }

    RuntimeMaterial Material(Entry? entry,string label,bool inspectionColors=false,string? sourceDirectory=null)
    {
        bindings++;
        if(entry==null) missing++;
        bool skip=Regex.IsMatch(label,@"god_?rays?|utility_light_hotspot|light_volume_a_warm",RegexOptions.IgnoreCase)
            || inspectionColors && entry==null && label.Contains("volumetrics_lightbeam",StringComparison.OrdinalIgnoreCase);
        bool cut=entry?.Masked ?? (entry!=null && Regex.IsMatch(label,@"foliage|tree_leaves|fence|chainlink|grate|leaf_|leaves_|(?:^|_)leaf$",RegexOptions.IgnoreCase));
        bool blend=entry!=null && !cut && Regex.IsMatch(label,@"decal|_dec$|_blend$|teleporter_shield|cap_moss01b$",RegexOptions.IgnoreCase);
        if(skip) {hidden++; cut=true;blend=false;}
        if(cut && !skip) masked++;
        if(blend) transparent++;
        bool diagnostic=inspectionColors && !skip && entry==null;
        var key=((sourceDirectory??root)+"|"+(skip?"hidden":entry?.Id??(diagnostic?"inspection:"+label:"missing")),cut,blend);
        if(materials.TryGetValue(key,out var existing)) return existing;
        using var image=entry==null || skip ? new TextureAsset {
            Width=1,Height=1,ColorFormat=TextureAssetColorFormat.Rgba32,
            AlphaPrecision=TextureAssetAlphaPrecision.A8,
            Colors=diagnostic ? InspectionColor(label) : [143,148,153,skip?(byte)0:(byte)255]
        } : Load<TextureAsset>(entry,sourceDirectory);
        var material=Material(image,cut,blend);
        materials.Add(key,material);
        return material;
    }

    /// <summary>Upload a borrowed texture. The returned unlit material belongs to the world.</summary>
    public RuntimeMaterial Material(TextureAsset image,bool cut=false,bool blend=false)
    {
        string name="play/m"+(materialCount++).ToString("D5",System.Globalization.CultureInfo.InvariantCulture);
        var originalId=image.Id;
        var originalRuntimeId=image.RuntimeAssetId;
        try
        {
            image.Id=name+".htex";
            image.RuntimeAssetId=RuntimeAssetIdGenerator.Generate(image.Id);
            string package=Path.Combine(output,ShaderRuntimeMaterialLoader.ResolveImportedTexturePackagePath(image.Id));
            Directory.CreateDirectory(Path.GetDirectoryName(package)!);
            using(var file=File.Open(package,FileMode.CreateNew,FileAccess.Write))
                EditorAssetBinarySerializer.Serialize(file,image);
            string id=name+".hasset";
            using var asset=WindowsLibrary.Unlit(id,image.Id,cut,textureAlpha:blend);
            string path=Path.Combine(output,id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using(var file=File.Open(path,FileMode.CreateNew,FileAccess.Write))
                ShaderMaterialAssetBinarySerializer.Serialize(file,asset);
            var material=core.RenderManager3D.BuildMaterialFromRawAsset(core.ContentManager,id);
            release.Push(()=>core.RenderManager3D.ReleaseMaterial(material));
            return material;
        }
        finally { image.Id=originalId;image.RuntimeAssetId=originalRuntimeId; }
    }

    public RuntimeModel Mesh(ModelAsset raw)
    {
        if(raw.Positions.Length==0 || raw.Submeshes.Length==0)throw new InvalidDataException(raw.Id);
        var lo=raw.Positions[0];var hi=lo;
        foreach(var p in raw.Positions){lo=float3.Min(lo,p);hi=float3.Max(hi,p);}
        raw.BoundsMin=lo;raw.BoundsMax=hi;
        raw.Normals??=Enumerable.Repeat(new float3(0,1,0),raw.Positions.Length).ToArray();
        raw.TexCoords??=new float2[raw.Positions.Length];
        var mesh=renderer.BuildModelFromRaw(raw);
        release.Push(()=>renderer.ReleaseModel(mesh));
        meshes++;
        return mesh;
    }

    public Entity Place(string label,RuntimeModel model,RuntimeMaterial[] palette,Matrix4x4 transform)
    {
        if(!Matrix4x4.Decompose(transform,out var size,out var rotation,out var position))
            throw new InvalidDataException("Unsupported transform "+label);
        var n=Node(label);
        n.LocalPosition=V(position);
        n.LocalScale=V(size);
        n.LocalOrientation=new(rotation.X,rotation.Y,rotation.Z,rotation.W);
        n.AddComponent(new MeshComponent { Model=model,Materials=palette });
        n.InitializeHierarchy();
        placed++;
        nodes.Add(n);
        models.TryAdd(label,(model,palette));
        return n;
    }

    /// <summary>Append a package at the same scale. The supplied triangle collector
    /// must still be open. Existing resources and placements remain valid.</summary>
    public void LoadAddition(string root)
    {
        if(!Path.IsPathFullyQualified(root))throw new ArgumentException("Expected absolute asset directory");
        Instances(Read<World>(Path.Combine(root,"world.json")),root);
    }

    void Instances(World world,string? sourceDirectory=null)
    {
        var assets=Read<Manifest>(Path.Combine(sourceDirectory??root,"assets.json")).Assets.ToDictionary(a=>a.Id);
        var links=world.Bindings.ToDictionary(b=>(b.Model,b.Part));
        var basis=world.YRight
            ? new Matrix4x4(scale,0,0,0, 0,0,scale,0, 0,scale,0,0, 0,0,0,1)
            : Matrix4x4.CreateRotationX(-MathF.PI/2)*Matrix4x4.CreateScale(scale);
        // Different component materials can give the same mesh different UV scales.
        bool tiled=world.Diffuse!=null && assets.Values.Any(a=>a.UTiling!=1 || a.VTiling!=1);
        foreach(var group in world.Placements.GroupBy(p=>(p.Model,
            overrides:tiled && p.Materials!=null ? JsonSerializer.Serialize(p.Materials) : "")))
        {
            string model=group.Key.Model;
            using var raw=Load<ModelAsset>(assets[model+".model"],sourceDirectory);
            var parts=Enumerable.Range(0,raw.Submeshes.Length).Select(i=>links[(model,i)]).ToArray();
            Entry? Diffuse(string label)
            {
                if (world.Diffuse==null || !world.Diffuse.TryGetValue(label,out string? texture)) return null;
                if(!assets.TryGetValue(texture,out var image))
                    throw new InvalidDataException("Unlisted diffuse texture "+texture);
                return image;
            }
            RuntimeMaterial[] Palette(string[]? overrides)
            {
                if(overrides!=null && overrides.Length!=parts.Length)
                    throw new InvalidDataException("Expected one material override per part "+group.Key);
                return parts.Select(b=>{
                    string label=overrides?[b.Part]??b.Material??"";
                    Entry? image=Diffuse(label);
                    if(image==null && b.Bitmap is int id) image=assets.GetValueOrDefault($"bitm-{id}.texture");
                    return Material(image,label,world.InspectionColors,sourceDirectory);
                }).ToArray();
            }
            RuntimeMaterial[]? shared=null;
            var names=group.First().Materials;
            if(names!=null && names.Length!=parts.Length)
                throw new InvalidDataException("Expected one material override per part "+model);
            if(graphics)ApplyTiling(raw,tiled ? parts.Select(b=>Diffuse(names?[b.Part]??b.Material??"") is {} texture
                ? b with { U=texture.UTiling,V=texture.VTiling,DiffuseTiling=true } : b).ToArray() : parts);
            var mesh=graphics?Mesh(raw):null;
            foreach(var item in group)
            {
                var a=item.Matrix;
                if(a.Length!=16 || !a.All(float.IsFinite)) throw new InvalidDataException(item.Model);
                var matrix=new Matrix4x4(a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7],
                    a[8],a[9],a[10],a[11],a[12],a[13],a[14],a[15]);
                if(item.Materials!=null && item.Materials.Length!=parts.Length)
                    throw new InvalidDataException("Expected one material override per part "+model);
                Emit(raw,matrix*basis,model,i=>item.Materials?[i]??parts[i].Material??"",item.Component);
                if(!graphics)continue;
                var palette=(world.InspectionColors || world.Diffuse!=null) && item.Materials!=null
                    ? Palette(item.Materials) : (shared??=Palette(null));
                Place(item.Model,mesh!,palette,matrix*basis);
            }
        }
    }

    static void ApplyTiling(ModelAsset mesh,Binding[] links)
    {
        if(links.All(b=>(b.Bitmap==null && !b.DiffuseTiling) || (b.U==1 && b.V==1))) return;
        if(mesh.Indices32 is not {Length:>0} && mesh.Indices16 is {Length:>0})
        {
            mesh.Indices32=Array.ConvertAll(mesh.Indices16,i=>(uint)i);
            mesh.Indices16=[];
        }
        var uv=mesh.TexCoords;
        var pos=mesh.Positions.ToList();
        var normal=mesh.Normals?.ToList();
        var scaled=uv.ToList();
        Dictionary<(uint,float,float),uint> seen=[];
        foreach(var link in links)
        {
            var part=mesh.Submeshes[link.Part];
            if((link.Bitmap==null && !link.DiffuseTiling) || (link.U==1 && link.V==1)) continue;
            if(!float.IsFinite(link.U) || !float.IsFinite(link.V))
                throw new InvalidDataException("Non-finite material tiling");
            for(int k=part.IndexStart;k<part.IndexStart+part.IndexCount;k++)
            {
                uint index=mesh.Indices32[k];
                var key=(index,link.U,link.V);
                if(!seen.TryGetValue(key,out uint replacement))
                {
                    replacement=(uint)pos.Count;
                    seen.Add(key,replacement);
                    pos.Add(mesh.Positions[index]);
                    normal?.Add(mesh.Normals![index]);
                    scaled.Add(new float2((float)uv[index].X*link.U,(float)uv[index].Y*link.V));
                }
                mesh.Indices32[k]=replacement;
            }
        }
        mesh.Positions=pos.ToArray(); mesh.Normals=normal?.ToArray(); mesh.TexCoords=scaled.ToArray();
    }


    public Entity CreateInstance(string model,Matrix4x4 transform)
    {
        var item=models[model];
        return Place(model,item.Model,item.Palette,transform);
    }

    public void StartVideo(string mp4,int width,int height,int fps,bool useExistingCamera=false)
    {
        if(video!=null)throw new InvalidOperationException("Video already started");
        this.fps=fps;
        if(!useExistingCamera)
        {
            eye=Node("PlayerView");
            camera=new CameraComponent {
                LayerMask=1,Viewport=new float4(0,0,1,1),NearPlaneDistance=.035f,FarPlaneDistance=1800,
                FieldOfView=1.16f,
                ClearSettings=new CameraClearSettings(true,new float4(.31f,.54f,.68f,1),true,1,false,0)
            };
            eye.AddComponent(camera);
            eye.InitializeHierarchy();
        }
        video=new HelengineVideo(core,renderer,mp4,width,height,fps);
    }

    /// <summary>Use update=false when the game has already advanced Core for this frame.</summary>
    public void Capture(Vector3 eye,Vector3 direction,float verticalFovRadians,bool update=true,float roll=0)
    {
        if(video==null)throw new InvalidOperationException("Video not started");
        if(camera==null)throw new InvalidOperationException("Use CaptureAttached with game-owned cameras");
        direction=Vector3.Normalize(direction);
        if(!float.IsFinite(direction.X) || !float.IsFinite(eye.LengthSquared()) ||
           !(verticalFovRadians>0 && verticalFovRadians<MathF.PI) || !float.IsFinite(roll))
            throw new ArgumentException("Invalid viewpoint");
        float4.CreateFromYawPitchRoll(MathF.Atan2(-direction.X,-direction.Z),MathF.Asin(direction.Y),roll,out var q);
        this.eye.LocalPosition=V(eye);
        this.eye.LocalOrientation=q;
        camera.FieldOfView=verticalFovRadians;
        CaptureAttached(update);
    }

    /// <summary>Capture the Core's active cameras, including a game-owned FirstPersonView.</summary>
    public void CaptureAttached(bool update=true)
    {
        if(video==null)throw new InvalidOperationException("Video not started");
        if(update)core.Update(1d/fps);
        video.Capture();
        if(Draws==0)throw new InvalidDataException("Empty render at frame "+Frames);
    }

    public void Complete()
    {
        if(video==null)throw new InvalidOperationException("Video not started");
        video.Complete();
    }

    public void Dispose()
    {
        video?.Dispose();
        while(release.TryPop(out var action))action();
    }
}
