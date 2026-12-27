#if HELENGINE_CAMERA_TESTS
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using helengine;
using helengine.desktop.runtime;
using helengine.demake.windows;
using helengine.files;

/// <summary>Inspection footage of converted HELE surfaces or placed world meshes.
/// The only time source is the explicit camera track. No game behaviours are inferred.</summary>
internal sealed class SceneFootage(Core core,HelengineFrameProbe renderer,string root,string output,float scale) : IDisposable
{
    sealed record Point(float[] Position,float[] Target,double Seconds);
    sealed record Track(string Space,Point[] Points);
    sealed record Entry(string Id,string File,string HeleSha256,float UTiling=1,float VTiling=1,bool? Masked=null);
    sealed record Manifest(Entry[] Assets);
    sealed record Placement(string Model,float[] Matrix,string[]? Materials=null);
    sealed record Binding(string Model,int Part,string Material,int? Bitmap,float U,float V,bool DiffuseTiling=false);
    sealed record World(Placement[] Placements,Binding[] Bindings,bool InspectionColors=false,bool YRight=false,
        Dictionary<string,string>? Diffuse=null);
    sealed record Surface(string Name,string Model,string? Texture,int Triangles);
    sealed record Level(Surface[] Surfaces);
    const int Width=960,Height=540,Fps=25;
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

    T Load<T>(Entry entry) where T:Asset,IDisposable
    {
        bool indexed=entry.HeleSha256.Length!=0;
        if(Path.IsPathRooted(entry.File) || (indexed
            ? !Regex.IsMatch(entry.File,@"\A[a-zA-Z0-9_-]+\.(texture|model)\z")
            : !Regex.IsMatch(entry.File,@"\A(htex|hmodel)/[0-9A-F]{24}\.\1\z")))
            throw new InvalidDataException("Unexpected HELE file name "+entry.File);
        using var file=File.OpenRead(Path.Combine(root,entry.File));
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

    RuntimeMaterial Material(Entry? entry,string label,bool inspectionColors=false)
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
        var key=(skip?"hidden":entry?.Id??(diagnostic?"inspection:"+label:"missing"),cut,blend);
        if(materials.TryGetValue(key,out var existing)) return existing;
        using var image=entry==null || skip ? new TextureAsset {
            Width=1,Height=1,ColorFormat=TextureAssetColorFormat.Rgba32,
            AlphaPrecision=TextureAssetAlphaPrecision.A8,
            Colors=diagnostic ? InspectionColor(label) : [143,148,153,skip?(byte)0:(byte)255]
        } : Load<TextureAsset>(entry);
        string name="survey/m"+materials.Count.ToString("D5",System.Globalization.CultureInfo.InvariantCulture);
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
        materials.Add(key,material);
        return material;
    }

    RuntimeModel Mesh(ModelAsset raw)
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

    void Place(string label,RuntimeModel model,RuntimeMaterial[] palette,Matrix4x4 transform)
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
    }

    void Surfaces()
    {
        var level=Read<Level>(Path.Combine(root,"level.json"));
        foreach(var row in level.Surfaces)
        {
            if(Regex.IsMatch(row.Name,@"^(wc/)?sky_",RegexOptions.IgnoreCase)) {hidden++;continue;}
            using var raw=Load<ModelAsset>(new(row.Model,row.Model,""));
            if(raw.Indices32.Length!=checked(3*row.Triangles)) throw new InvalidDataException(row.Model);
            // CoD4 helper surfaces still belong to the checked HELE level. Their
            // shadow and exposure passes have no visible color in an unlit survey.
            if(row.Name is "wc/caulk_shadow" or "wc/shadowcaster" or "wc/hdrportal_darken" or "wc/hdrportal_lighten")
            {
                hidden++;
                continue;
            }
            for(int i=0;i<raw.Positions.Length;i++)
            {
                var p=raw.Positions[i];
                raw.Positions[i]=new(p.X*scale,p.Z*scale,-p.Y*scale);
                if(raw.Normals!=null)
                {
                    var n=raw.Normals[i];raw.Normals[i]=new(n.X,n.Z,-n.Y);
                }
            }
            var material=Material(row.Texture==null?null:new(row.Texture,row.Texture,""),row.Name);
            Place(row.Model,Mesh(raw),Enumerable.Repeat(material,raw.Submeshes.Length).ToArray(),Matrix4x4.Identity);
        }
    }

    void Instances(World world)
    {
        var assets=Read<Manifest>(Path.Combine(root,"assets.json")).Assets.ToDictionary(a=>a.Id);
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
            using var raw=Load<ModelAsset>(assets[model+".model"]);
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
                    return Material(image,label,world.InspectionColors);
                }).ToArray();
            }
            RuntimeMaterial[]? shared=null;
            var names=group.First().Materials;
            if(names!=null && names.Length!=parts.Length)
                throw new InvalidDataException("Expected one material override per part "+model);
            ApplyTiling(raw,tiled ? parts.Select(b=>Diffuse(names?[b.Part]??b.Material??"") is {} texture
                ? b with { U=texture.UTiling,V=texture.VTiling,DiffuseTiling=true } : b).ToArray() : parts);
            var mesh=Mesh(raw);
            foreach(var item in group)
            {
                var a=item.Matrix;
                if(a.Length!=16 || !a.All(float.IsFinite)) throw new InvalidDataException(item.Model);
                var matrix=new Matrix4x4(a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7],
                    a[8],a[9],a[10],a[11],a[12],a[13],a[14],a[15]);
                var palette=(world.InspectionColors || world.Diffuse!=null) && item.Materials!=null
                    ? Palette(item.Materials) : (shared??=Palette(null));
                Place(item.Model,mesh,palette,matrix*basis);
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

    static Vector3 ConvertPoint(float[] a,bool source,float scale,bool yRight)
    {
        if(a.Length!=3 || !a.All(float.IsFinite))throw new InvalidDataException("Invalid camera vector");
        return source?new Vector3(a[0],a[2],yRight?a[1]:-a[1])*scale:new Vector3(a);
    }

    static (Vector3 Position,Vector3 Target,int End)[] Validate(Track track,float scale,bool yRight)
    {
        if(track.Space is not ("source" or "hele") || track.Points is not { Length:>0 } ||
            !float.IsFinite(scale) || scale<=0)
            throw new InvalidDataException("Expected a finite scale, camera space and points");
        double seconds=0;
        int prior=0;
        var result=new (Vector3,Vector3,int)[track.Points.Length];
        for(int i=0;i<result.Length;i++)
        {
            var key=track.Points[i];
            var position=ConvertPoint(key.Position,track.Space=="source",scale,yRight);
            var target=ConvertPoint(key.Target,track.Space=="source",scale,yRight);
            seconds+=key.Seconds;
            if(!double.IsFinite(seconds) || seconds>7200 || key.Seconds<0 ||
                Vector3.DistanceSquared(position,target)<1e-10f)
                throw new InvalidDataException($"Invalid camera key {i}");
            int end=checked((int)Math.Round(seconds*Fps,MidpointRounding.AwayFromZero));
            if(end<=prior && (i+1!=result.Length || key.Seconds!=0))
                throw new InvalidDataException($"Camera samples must be at least one frame apart at {i}");
            result[i]=(position,target,end);
            prior=end;
        }
        if(prior<1)throw new InvalidDataException("No video frames");
        return result;
    }

    void Record((Vector3 Position,Vector3 Target,int End)[] track)
    {
        var eye=Node("SurveyCamera");
        eye.AddComponent(new CameraComponent {
            LayerMask=1,Viewport=new float4(0,0,1,1),NearPlaneDistance=.035f,FarPlaneDistance=1800,FieldOfView=1.16f,
            ClearSettings=new CameraClearSettings(true,new float4(.31f,.54f,.68f,1),true,1,false,0)
        });
        eye.InitializeHierarchy();
        using var video=new HelengineVideo(core,renderer,Path.Combine(output,"scene.mp4"),Width,Height,Fps);
        int frame=0,submitted=0;
        for(int i=0;i<track.Length;i++)
        {
            var from=track[i];
            var to=track[Math.Min(i+1,track.Length-1)];
            int start=frame;
            for(;frame<from.End;frame++)
            {
                float u=(float)(frame-start)/(from.End-start);
                var position=Vector3.Lerp(from.Position,to.Position,u);
                var direction=Vector3.Normalize(Vector3.Lerp(from.Target,to.Target,u)-position);
                if(!float.IsFinite(direction.X)) throw new InvalidDataException($"Camera target intersects eye at {frame}");
                float4.CreateFromYawPitchRoll(MathF.Atan2(-direction.X,-direction.Z),MathF.Asin(direction.Y),0,out var q);
                eye.LocalPosition=V(position);
                eye.LocalOrientation=q;
                core.Update(1d/Fps);
                video.Capture();
                if(renderer.Submitted>0)submitted++;
            }
        }
        if(submitted!=frame || video.FrameCount!=frame)throw new InvalidDataException($"Frames with draws {submitted}/{frame}");
        video.Complete();
        Console.WriteLine($"HELE_SURVEY_OK source={Path.GetFileName(root)} frames={frame} fps={Fps} " +
            $"instances={placed} meshes={meshes} materials={materials.Count} slots={bindings} missing={missing} " +
            $"masked={masked} alpha={transparent} hidden={hidden} unlit=1");
    }

    public static void Run(string root,string track,string output,float scale)
    {
        if(!new[]{root,track,output}.All(Path.IsPathFullyQualified) || Path.Exists(output))
            throw new ArgumentException("Expected absolute scene, camera and new output directory");
        bool world=File.Exists(Path.Combine(root,"world.json"));
        if(world==File.Exists(Path.Combine(root,"level.json")))
            throw new InvalidDataException("Expected exactly one world.json or level.json");
        var instances=world ? Read<World>(Path.Combine(root,"world.json")) : null;
        var points=Validate(Read<Track>(track),scale,instances?.YRight??false);
        Directory.CreateDirectory(output);
        using var shader=WindowsLibrary.CompileUnlitShader(output);
        using var core=new Core(new CoreInitializationOptions {
            ContentStreamSource=new HostFileSystemContentStreamSource(output)
        });
        var renderer=new HelengineFrameProbe();
        core.Initialize(renderer,renderer.Render2D,null,new PlatformInfo("windows","1"));
        using var scene=new SceneFootage(core,renderer,root,output,scale);
        if(instances!=null)scene.Instances(instances);else scene.Surfaces();
        if(scene.placed==0)throw new InvalidDataException("No geometry");
        scene.Record(points);
    }

    public void Dispose()
    {
        while(release.TryPop(out var action))action();
    }
}
#endif
