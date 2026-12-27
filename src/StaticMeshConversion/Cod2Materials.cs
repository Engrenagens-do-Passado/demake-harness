using System.IO.Compression;
using System.Text.Json;
using System.Security.Cryptography;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    // For the v20 PC rig batch only. Locale overrides are explicit and last.
    public static string ResolveMaterials(string library,string packages,string locale,string output)
    {
        Check(!File.Exists(output),"Existing material index");
        var wanted=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(library,"rigs","library.json"))))
            foreach(var row in doc.RootElement.GetProperty("records").EnumerateArray())
                if(row.GetProperty("state").GetString()=="skin")
                    foreach(var slot in row.GetProperty("detail").GetProperty("slots").EnumerateArray())
                        wanted.Add(slot.GetString()!);
        Check(wanted.Count>0,"Missing material slots");
        var pixels=new Dictionary<string,(string? path,string source,string state)>(StringComparer.OrdinalIgnoreCase);
        foreach(string group in new[]{"hele","english"})
        {
            using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(library,group,"library.json")));
            foreach(var row in doc.RootElement.GetProperty("records").EnumerateArray())
            {
                string name=row.GetProperty("source").GetString()!;
                string state=row.GetProperty("state").GetString()!;
                int dir=name.IndexOf("/images/",StringComparison.OrdinalIgnoreCase);
                if(dir<0 || !name.EndsWith(".iwi",StringComparison.OrdinalIgnoreCase))continue;
                string? path=null;
                if(state=="texture")
                {
                    string id=row.GetProperty("detail").GetProperty("Id").GetString()!;
                    Check(id.StartsWith("htex/") && !id.Contains("..") && !id.Contains('\\') && File.Exists(Path.Combine(library,group,id)),"Missing texture");
                    path=group+"/"+id;
                }
                pixels[name[(dir+8)..^4]]=(path,name,state);
            }
        }
        var results=new Dictionary<string,object>(StringComparer.OrdinalIgnoreCase);
        var resolved=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        foreach(string folder in new[]{packages,locale})
        foreach(string file in Directory.GetFiles(folder,"*.iwd").Order())
        {
            using var zip=ZipFile.OpenRead(file);
            foreach(var entry in zip.Entries)
            {
                if(!entry.FullName.StartsWith("materials/",StringComparison.OrdinalIgnoreCase))continue;
                string name=entry.FullName[10..];
                if(!wanted.Contains(name))continue;
                Check(entry.Length is >=68 and <=1048576,"Invalid material size");
                byte[] b=new byte[entry.Length];
                using(var s=entry.Open()){s.ReadExactly(b);Check(s.ReadByte()==-1,"Long material");}
                int text=I(b,0),table=I(b,60),n=b[52];
                Check(name.Equals(ReadName(b,ref text),StringComparison.OrdinalIgnoreCase),"Material name mismatch");
                Range(b,table,n,12);
                var maps=new List<object>();
                int bound=0;
                for(int j=0;j<n;j++)
                {
                    int a=table+12*j,role=I(b,a),image=I(b,a+8);
                    string channel=ReadName(b,ref role),key=ReadName(b,ref image);
                    bool found=pixels.TryGetValue(key,out var match);
                    if(match.path!=null)bound++;
                    maps.Add(new{channel,key,match.path,match.source,state=found?match.state:"not-indexed"});
                }
                results[name]=new{source=Path.GetFileName(file)+"/"+entry.FullName,sha256=Convert.ToHexString(SHA256.HashData(b)),maps};
                resolved[name]=bound;
            }
        }
        var missing=wanted.Except(results.Keys,StringComparer.OrdinalIgnoreCase).ToArray();
        using var stream=File.Open(output,FileMode.CreateNew,FileAccess.Write);
        var summary=new{materials=results.Count,links=resolved.Values.Sum(),missing};
        JsonSerializer.Serialize(stream,new{summary,results},new JsonSerializerOptions{WriteIndented=true});
        return JsonSerializer.Serialize(summary);
    }
}
