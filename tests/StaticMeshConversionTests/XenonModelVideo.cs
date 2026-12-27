#if HELENGINE_CAMERA_TESTS
using System.Security.Cryptography;
using System.Text.Json;
using helengine;
using helengine.demake.windows;
using helengine.desktop.runtime;
using helengine.files;

/// <summary>Offline inspection of standalone HELE geometry. The turntable and palette are
/// diagnostic. No source material, game object hierarchy or game behaviour is inferred.</summary>
/// <remarks>
/// xenon-model-video &lt;content root&gt; &lt;profile.json&gt; &lt;new.mp4&gt; takes absolute paths.
/// The profile selects a source and an ordered array of model IDs named "models".
/// Metadata comes from recursos.tsv in the content root or the profile's optional "assets"
/// array with fields id, file (relative to the content root), sha256 and optional name.
/// </remarks>
internal static class XenonModelVideo
{
    const int Width=960,Height=540,Fps=24,Frames=4*Fps;
    const string Palette="inspection.htex",Material="inspection.hasset";

    sealed record Entry(string Id,string File,string Digest,string Name);

    static string Field(JsonElement row,string key) =>
        row.GetProperty(key).GetString() is string value && !string.IsNullOrWhiteSpace(value)
            ? value : throw new InvalidDataException("Missing model field "+key);

    static IEnumerable<Entry> ReadIndex(string root,string source,JsonElement profile)
    {
        if (profile.TryGetProperty("assets",out var assets))
        {
            foreach (var row in assets.EnumerateArray())
            {
                var id=Field(row,"id");
                yield return new Entry(id,Field(row,"file"),Field(row,"sha256"),
                    row.TryGetProperty("name",out var name) ? name.GetString()??id : id);
            }
            yield break;
        }
        foreach (var line in File.ReadLines(Path.Combine(root,"recursos.tsv")).Skip(1))
        {
            var row=line.Split('\t');
            if (row[0]!=source) continue;
            if (row.Length!=10) throw new InvalidDataException("Bad resource index for "+source);
            yield return new Entry(row[3],row[4],row[9],row[2]);
        }
    }

    static ModelAsset Load(string root,Entry entry)
    {
        string path=Path.GetFullPath(entry.File,root);
        if (Path.IsPathRooted(entry.File) || !path.StartsWith(root,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Model path escapes source folder");
        using var stream=File.OpenRead(path);
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(stream)),entry.Digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("HELE digest mismatch for "+entry.Id);
        stream.Position=0;
        var asset=PackagedAssetBinarySerializer.Deserialize(stream,NumericPrecisionPolicy.Default);
        if (asset is not ModelAsset model)
        {
            (asset as IDisposable)?.Dispose();
            throw new InvalidDataException("Expected a packaged model for "+entry.Id);
        }
        if (stream.Position==stream.Length && model.Id==entry.Id &&
            model.RuntimeAssetId==RuntimeAssetIdGenerator.Generate(entry.Id)) return model;
        model.Dispose();
        throw new InvalidDataException("Invalid HELE identity or trailing data for "+entry.Id);
    }

    static void CookInspectionMaterial(string target)
    {
        using var shader=WindowsLibrary.CompileUnlitShader(target);
        using var material=WindowsLibrary.Unlit(Material,Palette,false);
        using var image=new TextureAsset {
            Id=Palette,RuntimeAssetId=RuntimeAssetIdGenerator.Generate(Palette),
            Width=256,Height=1,ColorFormat=TextureAssetColorFormat.Rgba32,
            AlphaPrecision=TextureAssetAlphaPrecision.A8,Colors=new byte[256*4]
        };
        for (int i=0;i<256;i++)
        {
            image.Colors[i*4]=(byte)(30+i*208/255);
            image.Colors[i*4+1]=(byte)(66+i*180/255);
            image.Colors[i*4+2]=(byte)(84+i*159/255);
            image.Colors[i*4+3]=255;
        }
        var texture=Path.Combine(target,ShaderRuntimeMaterialLoader.ResolveImportedTexturePackagePath(Palette));
        Directory.CreateDirectory(Path.GetDirectoryName(texture)!);
        using (var file=File.Open(texture,FileMode.CreateNew,FileAccess.Write))
            EditorAssetBinarySerializer.Serialize(file,image);
        using (var file=File.Open(Path.Combine(target,Material),FileMode.CreateNew,FileAccess.Write))
            ShaderMaterialAssetBinarySerializer.Serialize(file,material);
    }

    static Entity Node(Core core,string name)
    {
        var entity=core.EntityFactory.Create(name);
        entity.InitChildren();
        entity.InitComponents();
        entity.LayerMask=1;
        entity.LocalScale=float3.One;
        entity.LocalOrientation=float4.Identity;
        return entity;
    }

    // The preview copy retains the original indexed triangles. Encode surface direction
    // and height in a neutral lookup ramp so disconnected parts remain visible without lights.
    static (float3 Center,float Scale,int Triangles) Inspect(ModelAsset model)
    {
        var vertices=model.Positions;
        if (vertices is not {Length:>=3} || model.Submeshes is not {Length:>0})
            throw new InvalidDataException("Missing mesh geometry in "+model.Id);
        int count=vertices.Length;
        if (model.Normals is {Length:>0} && model.Normals.Length!=count ||
            model.TexCoords is {Length:>0} && model.TexCoords.Length!=count)
            throw new InvalidDataException("Inconsistent vertex streams in "+model.Id);
        int total=model.Indices32?.Length??0;
        bool wide=total>0;
        if (!wide) total=model.Indices16?.Length??0;
        if (total==0 || total%3!=0 || wide && model.Indices16 is {Length:>0})
            throw new InvalidDataException("Expected one triangle index buffer in "+model.Id);
        foreach (var range in model.Submeshes)
            if (range.IndexStart<0 || range.IndexCount<=0 || range.IndexCount%3!=0 ||
                (long)range.IndexStart+range.IndexCount>total)
                throw new InvalidDataException("Bad submesh bounds in "+model.Id);
        float3 lo=vertices[0],hi=lo;
        foreach (var p in vertices)
        {
            if (!double.IsFinite((double)p.Length())) throw new InvalidDataException("Nonfinite vertex in "+model.Id);
            lo=float3.Min(lo,p);
            hi=float3.Max(hi,p);
        }
        model.BoundsMin=lo;
        model.BoundsMax=hi;
        var center=(lo+hi)*.5f;
        float radius=vertices.Max(p=>(float)(p-center).Length());
        if (!float.IsFinite(radius) || radius<=0) throw new InvalidDataException("Empty bounds in "+model.Id);
        int Index(int i)
        {
            uint v=wide ? model.Indices32![i] : model.Indices16![i];
            return v<count ? (int)v : throw new InvalidDataException("Bad index in "+model.Id);
        }
        var normals=new float3[count];
        for (int i=0;i<total;i+=3)
        {
            int a=Index(i),b=Index(i+1),c=Index(i+2);
            var n=float3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);
            normals[a]+=n;
            normals[b]+=n;
            normals[c]+=n;
        }
        if (model.Normals is not {Length:>0}) model.Normals=new float3[count];
        if (model.TexCoords is not {Length:>0}) model.TexCoords=new float2[count];
        for (int i=0;i<count;i++)
        {
            float length=(float)normals[i].Length();
            var n=length>0 ? normals[i]/length : float3.UnitY;
            model.Normals[i]=n;
            float height=(float)(vertices[i].Y-center.Y)/radius;
            float value=.5f+.11f*height+(float)(.19f*n.X+.29f*n.Y+.16f*n.Z);
            model.TexCoords[i]=new float2(Math.Clamp(value,.01f,.99f),.5f);
        }
        return (center,1/radius,total/3);
    }

    static void Record(Core core,HelengineFrameProbe renderer,HelengineVideo video,RuntimeMaterial material,
        ModelAsset model,Entry entry)
    {
        var (center,scale,triangles)=Inspect(model);
        var mesh=renderer.BuildModelFromRaw(model);
        try
        {
            using var node=Node(core,entry.Id);
            node.LocalScale=float3.One*scale;
            node.AddComponent(new MeshComponent {
                Model=mesh, Materials=Enumerable.Repeat(material,mesh.Submeshes.Length).ToArray()
            });
            node.InitializeHierarchy();
            int best=0,changed=0;
            byte[]? first=null;
            for (int i=0;i<Frames;i++)
            {
                float yaw=MathF.Tau*i/Frames-.5f;
                float4.CreateFromYawPitchRoll(0,.24f,0,out var inclination);
                float4.CreateFromYawPitchRoll(yaw,0,0,out var turn);
                float4.Concatenate(ref turn,ref inclination,out var rotation);
                node.LocalOrientation=rotation;
                node.LocalPosition=float4.RotateVector(center*(-scale),rotation);
                core.Update(0);
                if (i%(Frames/4)==0)
                {
                    var pixels=renderer.ReadPixels(core,Width,Height);
                    int visible=0,moved=0;
                    for (int j=0;j<pixels.Length;j+=4)
                    {
                        var color=pixels.AsSpan(j,3);
                        if (!color.SequenceEqual(pixels.AsSpan(0,3))) visible++;
                        if (first!=null && !color.SequenceEqual(first.AsSpan(j,3))) moved++;
                    }
                    first??=pixels;
                    best=Math.Max(best,visible);
                    changed=Math.Max(changed,moved);
                }
                video.Capture();
                if (renderer.Submitted<1) throw new InvalidDataException("No draw call for "+entry.Id);
            }
            if (best<128 || changed<128) throw new InvalidDataException("No visible turntable for "+entry.Id);
            Console.WriteLine($"{entry.Id} sha256={entry.Digest} vertices={model.Positions.Length} triangles={triangles} "+
                $"visible={best} changed={changed} frames={Frames} name={entry.Name}");
        }
        finally { renderer.ReleaseModel(mesh); }
    }

    public static void Run(string root,string profile,string output)
    {
        if (!Path.IsPathFullyQualified(root) || !Path.IsPathFullyQualified(profile) || !Path.IsPathFullyQualified(output))
            throw new ArgumentException("Use absolute paths for the model root, JSON profile and new video.");
        root=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        using var json=JsonDocument.Parse(File.ReadAllText(profile));
        var settings=json.RootElement;
        string source=Field(settings,"source");
        string[] ids=settings.GetProperty("models").Deserialize<string[]>()??[];
        if (ids.Length is <1 or >32 || ids.Any(string.IsNullOrWhiteSpace) ||
            ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length)
            throw new InvalidDataException("Expected one to 32 distinct model IDs");
        var entries=ReadIndex(root,source,settings).Where(e=>ids.Contains(e.Id,StringComparer.Ordinal))
            .ToDictionary(e=>e.Id,StringComparer.Ordinal);
        foreach (var id in ids)
            if (!entries.ContainsKey(id)) throw new InvalidDataException("Missing model "+id+" in "+source);
        string content=Directory.CreateTempSubdirectory("model-inspection-").FullName;
        CookInspectionMaterial(content);
        using var core=new Core(new CoreInitializationOptions {
            ContentStreamSource=new HostFileSystemContentStreamSource(content)
        });
        var renderer=new HelengineFrameProbe();
        core.Initialize(renderer,renderer.Render2D,null,new PlatformInfo("windows","1"));
        using var eye=Node(core,"InspectionCamera");
        eye.LocalPosition=new float3(0,0,2.95f);
        eye.AddComponent(new CameraComponent {
            LayerMask=1,Viewport=new float4(0,0,1,1),NearPlaneDistance=.02f,FarPlaneDistance=12,FieldOfView=.8f,
            ClearSettings=new CameraClearSettings(true,new float4(.035f,.07f,.12f,1),true,1,false,0)
        });
        eye.InitializeHierarchy();
        var material=core.RenderManager3D.BuildMaterialFromRawAsset(core.ContentManager,Material);
        try
        {
            using var video=new HelengineVideo(core,renderer,output,Width,Height,Fps);
            foreach (string id in ids)
            {
                using var model=Load(root,entries[id]);
                Record(core,renderer,video,material,model,entries[id]);
            }
            video.Complete();
            Console.WriteLine($"source={source} models={ids.Length} frames={video.FrameCount} fps={Fps} material=unlit-inspection");
        }
        finally { core.RenderManager3D.ReleaseMaterial(material); }
    }
}
#endif
