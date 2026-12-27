using System.Text.Json;
using System.Text.Json.Serialization;
using helengine.files;

namespace helengine.demake.windows;

/// <summary>Assemble verified scene and actor exports into one HELE-only runtime content root.</summary>
public sealed partial class WindowsLibrary
{
    sealed record ControlBinding(int Id,string Name,string Key);
    sealed record ControlProfile(int Context,ControlBinding[] Bindings);
    const string StartupId="settings/startup.htext";

    /// <summary>Compile and read back the input profile independently of scene data.</summary>
    public static byte[] BuildActionMap(string file)
    {
        var profile=JsonSerializer.Deserialize<ControlProfile>(File.ReadAllBytes(file),new JsonSerializerOptions {
            RespectRequiredConstructorParameters=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException("Missing default controls");
        Check(profile.Context>0 && profile.Bindings is { Length: >0 and <=1024 },"Invalid defaults");
        var map=InputActionMapFile.Create();
        var context=new InputContextId(profile.Context);
        foreach(var row in profile.Bindings)
        {
            if(row is null || row.Id<=0 || string.IsNullOrEmpty(row.Key))throw new InvalidDataException("Invalid control");
            InputControlId control;
            if(row.Key.StartsWith("Pointer.",StringComparison.Ordinal))
            {
                if(!Enum.TryParse<InputPointerButton>(row.Key[8..],false,out var button) ||
                   !Enum.IsDefined(button) || button.ToString()!=row.Key[8..])
                    throw new InvalidDataException("Invalid pointer binding");
                control=new InputControlId(InputDeviceKind.Pointer,InputControlKind.Button,0,(int)button);
            }
            else
            {
                if(!Enum.TryParse<Keys>(row.Key,false,out var key) || !Enum.IsDefined(key) ||
                    key.ToString()!=row.Key || (int)key==0)throw new InvalidDataException("Invalid keyboard binding");
                control=new InputControlId(InputDeviceKind.Keyboard,InputControlKind.Button,0,(int)key);
            }
            var action=map.Define(row.Name,context,new InputActionId(row.Id));
            action.Bind(control);
        }
        var bytes=InputActionMapFile.Serialize(map);
        var decoded=InputActionMapFile.Read(bytes);
        Check(decoded.Count==map.Count,"Input mapping count changed");
        for(int i=0;i<map.Count;i++)
        {
            var saved=map.GetAction(i);
            var read=decoded.Require(saved.Name);
            Check(read.Id==saved.Id && read.Context==saved.Context && read.BindingCount==1 &&
                read.GetBinding(0).Control==saved.GetBinding(0).Control,"Input action changed during packaging");
        }
        return bytes;
    }

    static TextAsset ReadText(string root,string path)
    {
        using var input=File.OpenRead(Path.Combine(root,path));
        if(PackagedAssetBinarySerializer.Deserialize(input) is not TextAsset text || text.Id!=path ||
            input.Position!=input.Length)throw new InvalidDataException("Invalid packaged text "+path);
        return text;
    }

    static IEnumerable<string> PackageFiles(string root)
    {
        // Never follow a directory junction or file link when merging independent conversion outputs.
        foreach(var file in Directory.EnumerateFileSystemEntries(root).Order(StringComparer.Ordinal))
        {
            var attr=File.GetAttributes(file);
            Check(!attr.HasFlag(FileAttributes.ReparsePoint),"Unexpected link in conversion output");
            if(attr.HasFlag(FileAttributes.Directory))
            {
                foreach(string path in PackageFiles(file))yield return path;
            }
            else if(Path.GetExtension(file)!=".json" && Path.GetFileName(file)!="authoring.helen")yield return file;
        }
    }

    static void CheckPackageHeader(string source,string path)
    {
        using var stream=File.OpenRead(source);
        var header=global::helengine.EngineBinaryHeaderSerializer.Read(stream);
        try
        {
            var kind=Path.GetExtension(path) switch
            {
                ".htex"=>EditorAssetBinaryValueKind.TextureAsset,
                ".hmodel"=>EditorAssetBinaryValueKind.ModelAsset,
                ".helen"=>EditorAssetBinaryValueKind.SceneAsset,
                ".htext"=>EditorAssetBinaryValueKind.TextAsset,
                ".hanimclip"=>EditorAssetBinaryValueKind.HierarchyAnimationClipAsset,
                ".hskin"=>EditorAssetBinaryValueKind.SkinBindingAsset,
                ".hasset"=> (EditorAssetBinaryValueKind?)null,
                _=>throw new InvalidDataException("Unexpected runtime file "+path)
            };
            if(kind!=null)
                Check(header.RecordKind==(ushort)PackagedAssetBinarySerializer.RecordKind &&
                    header.FormatId==PackagedAssetBinarySerializer.FormatId &&
                    header.Version==PackagedAssetBinarySerializer.CurrentVersion && header.ValueKind==(ushort)kind.Value,
                    "Wrong HELE header for "+path);
            else
            {
                stream.Position=0;
                if(path.StartsWith("cooked/shaders/",StringComparison.Ordinal))
                {
                    using var shader=ShaderAssetBinarySerializer.Deserialize(stream);
                    Check(path==ShaderRuntimeMaterialLoader.ResolveShaderPackagePath(shader.Id,ShaderCompileTarget.DirectX11),
                        "Unexpected shader identity "+path);
                }
                else
                {
                    using var material=ShaderMaterialAssetBinarySerializer.Deserialize(stream);
                    Check(material.Id==path && material.ShaderAssetId==UnlitShaderId,"Unexpected material "+path);
                }
            }
        }
        finally {NativeOwnership.Delete(header);}
    }

    static void PackagePrimitives(string output)
    {
        const string id="effects/white.htex";
        const string material="effects/unlit.hasset";
        string imported=Path.Combine(output,"cooked","imported");
        Directory.CreateDirectory(Path.Combine(imported,"effects"));
        Directory.CreateDirectory(Path.Combine(output,"effects"));
        using var image=new TextureAsset {
            Id=id,Width=1,Height=1,ColorFormat=TextureAssetColorFormat.Rgba32,
            AlphaPrecision=TextureAssetAlphaPrecision.A8,Colors=[255,255,255,255]
        };
        new WindowsLibrary(imported).Write(image,id);
        new WindowsLibrary(output).StudioMaterial(material,id,false,material);
        CheckPackageHeader(Path.Combine(imported,id),"cooked/imported/"+id);
        CheckPackageHeader(Path.Combine(output,material),material);
    }

    /// <summary>The project supplies its authored map and command defaults. Runtime lookup never needs a sidecar.</summary>
    public static string PackageScenes(string project,string scenes,string? actors,string destination,string? spritesDirectory=null)
    {
        var inputs=actors==null ? new[]{scenes} : new[]{scenes,actors};
        Check(Path.IsPathFullyQualified(project) && inputs.All(Path.IsPathFullyQualified) &&
              Path.IsPathFullyQualified(destination) && !Path.Exists(destination),"Use absolute inputs and a fresh content root");
        string output=Path.GetFullPath(destination);
        var maps=ReadMapPlan(Path.Combine(project,"maps.json"));
        using var settings=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(project,"scene.json")));
        float scale=settings.RootElement.GetProperty("Scale").GetSingle();
        var controls=BuildActionMap(Path.Combine(project,"input.json"));
        using var index=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(scenes,"scenes.json")));
        Check(index.RootElement.GetProperty("scale").GetSingle()==scale &&
            index.RootElement.GetProperty("scenes").EnumerateArray().Select(s=>s.GetProperty("map").GetString())
              .SequenceEqual(maps.Select(m=>m.Name)),"Scene list, order or scale changed");
        foreach(var map in maps)
        {
            using var level=JsonDocument.Parse(ReadText(scenes,map.Name+"/gameplay.htext").Text);
            var sources=level.RootElement.GetProperty("inputs");
            string? nav=sources.TryGetProperty("graphs/"+map.Name+".nod",out var graph)?graph.GetString():null;
            Check(level.RootElement.GetProperty("version").GetInt32()==2 &&
                level.RootElement.GetProperty("geometry").GetProperty("version").GetInt32()==2 &&
                level.RootElement.GetProperty("scale").GetSingle()==scale &&
                string.Equals(sources.GetProperty(map.Name+".bsp").GetString(),map.Sha256,StringComparison.OrdinalIgnoreCase) &&
                string.Equals(nav,map.NavigationSha256,StringComparison.OrdinalIgnoreCase) &&
                File.Exists(Path.Combine(scenes,map.Name,"scene.helen")),"Map or navigation revision changed for "+map.Name);
        }
        if(actors!=null)
        {
            using var studio=JsonDocument.Parse(ReadText(actors,"studio-set.htext").Text);
            var required=JsonSerializer.Deserialize<string[]>(File.ReadAllBytes(Path.Combine(project,"actors.json")))!;
            Check(studio.RootElement.GetProperty("summary").GetProperty("complete").GetBoolean() &&
                studio.RootElement.GetProperty("models").EnumerateArray().Select(a=>a.GetProperty("file").GetString())
                  .SequenceEqual(required,StringComparer.OrdinalIgnoreCase),"Studio selection changed");
        }
        else Check(!File.Exists(Path.Combine(project,"actors.json")),"Project requires the converted actor set");

        var sourcesById=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string input in inputs)
        {
            string root=Path.GetFullPath(input);
            foreach(string file in PackageFiles(root))
            {
                string name=CanonicalPackagedAssetPath.ValidateCanonical(Path.GetRelativePath(root,file).Replace('\\','/'));
                Check(name!=StartupId && name!=InputActionMapFile.RelativePath &&
                    !name.Equals("effects/unlit.hasset",StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("cooked/imported/effects/white.htex",StringComparison.OrdinalIgnoreCase) &&
                    sourcesById.TryAdd(name,file),
                    "Conflicting package file "+name);
                try { CheckPackageHeader(file,name); }
                catch(Exception e) when(e is EndOfStreamException or InvalidOperationException)
                {
                    throw new InvalidDataException("Invalid HELE input "+name,e);
                }
            }
        }
        foreach(var pair in sourcesById)
        {
            string target=Path.Combine(output,pair.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(pair.Value,target,false);
        }
        var startup=new TextAsset {
            Id=StartupId,RuntimeAssetId=RuntimeAssetIdGenerator.Generate(StartupId),
            Text=JsonSerializer.Serialize(new { Version=1,Settings=settings.RootElement,
                Revisions=maps.Select(m=>new { m.Name,m.Sha256,m.NavigationSha256 }) })
        };
        Directory.CreateDirectory(Path.Combine(output,"settings"));
        using(var file=File.Open(Path.Combine(output,InputActionMapFile.RelativePath),FileMode.CreateNew,FileAccess.Write))
            file.Write(controls);
        using(var file=File.Open(Path.Combine(output,StartupId),FileMode.CreateNew,FileAccess.Write))
            EditorAssetBinarySerializer.Serialize(file,startup);
        Check(ReadText(output,StartupId).Text==startup.Text,"Startup readback mismatch");
        PackagePrimitives(output);
        int count=sourcesById.Count+4;
        string extras=Path.Combine(project,"sprites.json");
        if(spritesDirectory!=null)
        {
            string[]? additional=File.Exists(extras) ?
                JsonSerializer.Deserialize<string[]>(File.ReadAllBytes(extras)) ?? throw new InvalidDataException("Missing sprite selection") : null;
            using var info=JsonDocument.Parse(PackageSprites(spritesDirectory,scenes,output,scale,additional));
            count=checked(count+info.RootElement.GetProperty("files").GetInt32());
        }
        else Check(!File.Exists(extras),"Project requires the sprite directory");
        Check(PackageFiles(output).Count()==count,"Runtime file count mismatch");
        return JsonSerializer.Serialize(new { scenes=maps.Length,files=count,
            controls=InputActionMapFile.Read(controls).Count });
    }
}
