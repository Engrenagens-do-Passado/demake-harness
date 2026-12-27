#if SCENE_READER
using helengine.files;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3.ReferenceWindow;

// A disposable, read-only feature-matching cache. The game itself never reads
// this file. Work in the coordinate frame of the scene's reference video.
internal static class SceneFeatures
{
    static T Read<T>(string content,string path,string id) where T:Asset
    {
        if(!Regex.IsMatch(path,@"\A[a-zA-Z0-9_/-]+[.](hmodel|htex|htext)\z") || path[0]=='/' ||
           path.Contains("//",StringComparison.Ordinal))throw new InvalidDataException("Unexpected content path");
        using var stream=File.OpenRead(Path.Combine(content,path));
        if(PackagedAssetBinarySerializer.Deserialize(stream) is not T asset || asset.Id!=id)
            throw new InvalidDataException("Mismatched packaged asset "+id);
        return asset;
    }

    internal static void Export(string content,string destination,string[] maps)
    {
        var startup=Read<TextAsset>(content,"settings/startup.htext","settings/startup.htext");
        using var settings=JsonDocument.Parse(startup.Text);
        var revisions=settings.RootElement.GetProperty("Revisions").EnumerateArray()
            .ToDictionary(x=>x.GetProperty("Name").GetString()!,x=>x.GetProperty("Sha256").GetString()!);
        if(maps.Length==0)maps=revisions.Keys.ToArray();
        if(maps.Length==0 || maps.Distinct().Count()!=maps.Length || !maps.All(revisions.ContainsKey) ||
           Path.Exists(destination))throw new InvalidDataException("Use known scenes and a fresh cache directory");
        Directory.CreateDirectory(destination);
        foreach(string map in maps)
        {
            var meta=Read<TextAsset>(content,map+"/gameplay.htext",map+"/gameplay.htext");
            using var doc=JsonDocument.Parse(meta.Text);
            var level=doc.RootElement;
            var geometry=level.GetProperty("geometry");
            float scale=level.GetProperty("scale").GetSingle();
            if(level.GetProperty("version").GetInt32()!=2 || geometry.GetProperty("version").GetInt32()!=2 ||
               !float.IsFinite(scale) || scale<=0 ||
               !string.Equals(level.GetProperty("inputs").GetProperty(map+".bsp").GetString(),revisions[map],
                   StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unknown scene revision");
            var surfaces=geometry.GetProperty("surfaces");
            var textures=surfaces.EnumerateArray().Select(x=>x.GetProperty("texture").GetString()!)
                .Distinct().ToArray();
            string path=Path.Combine(destination,map+".features");
            long triangles=0;
            using(var w=new BinaryWriter(File.Open(path,FileMode.CreateNew,FileAccess.Write)))
            {
                w.Write("HFM1"u8);
                w.Write(textures.Length);
                w.Write(surfaces.GetArrayLength());
                foreach(string texture in textures)
                {
                    using var image=Read<TextureAsset>(content,ShaderRuntimeMaterialLoader.ResolveImportedTexturePackagePath(texture),texture);
                    int width=checked((int)image.Width),height=checked((int)image.Height);
                    var luma=new byte[checked(width*height)];
                    var colors=image.Colors;
                    if(colors.Length!=checked(luma.Length*4) || image.ColorFormat!=TextureAssetColorFormat.Rgba32)
                        throw new InvalidDataException("Expected RGBA32 texture");
                    for(int j=0;j<luma.Length;j++)
                        luma[j]=(byte)((77*colors[4*j]+150*colors[4*j+1]+29*colors[4*j+2]+128)>>8);
                    w.Write(width);w.Write(height);w.Write(luma);
                }
                foreach(var surface in surfaces.EnumerateArray())
                {
                    string id=surface.GetProperty("model").GetString()!;
                    using var mesh=Read<ModelAsset>(content,id,id);
                    int count=surface.GetProperty("triangles").GetInt32();
                    var indices=mesh.Indices32;
                    if(count<1 || indices.Length!=checked(3*count))throw new InvalidDataException("Unexpected indices");
                    w.Write(surface.GetProperty("group").GetInt32());
                    w.Write(Array.IndexOf(textures,surface.GetProperty("texture").GetString()));
                    w.Write(count);
                    w.Write(surface.GetProperty("opacity").GetSingle());
                    var xyz=mesh.Positions;
                    var uv=mesh.TexCoords;
                    foreach(var index in indices)
                    {
                        var p=xyz[index];
                        var q=uv[index];
                        w.Write((float)p.X/scale);w.Write(-(float)p.Z/scale);w.Write((float)p.Y/scale);
                        w.Write((float)q.X);w.Write((float)q.Y);
                    }
                    triangles+=count;
                }
            }
            File.WriteAllText(Path.ChangeExtension(path,".json"),JsonSerializer.Serialize(new {
                map,scale,revision=revisions[map],hash=Program.Hash(path),triangles,
                groups=geometry.GetProperty("groups"),surfaces,
                nodes=level.TryGetProperty("navigation",out var navigation) && navigation.ValueKind==JsonValueKind.Object
                    ? (JsonElement?)navigation.GetProperty("Nodes") : null,
                anchors=geometry.GetProperty("anchors")
            },Program.Json));
            Console.WriteLine($"SURFACE_OK map={map} images={textures.Length} triangles={triangles}");
        }
    }
}
#endif
