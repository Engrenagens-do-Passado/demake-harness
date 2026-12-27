using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    sealed class Batch
    {
        public readonly Mesh mesh=new();
        public readonly Dictionary<int,uint> remap=[];
        public string? image;
        public string? inferredFrom;
    }
    readonly Dictionary<string,Batch> batches=new();
    Batch Material(string name)
    {
        if(!batches.TryGetValue(name,out var batch))batches.Add(name,batch=new());
        return batch;
    }

    // Explicit profiles keep asset archives out of the runtime and pin each map to its own edition.
    public static string ConvertLevel(string game,string media,string textures,string output)
    {
        Check(Path.IsPathFullyQualified(output)&&!Path.Exists(output),"Expected a fresh absolute output");
        var reader=new WindowsLibrary(output);
        switch(game)
        {
            case "custom":case "evolved":reader.HaloStructure(Path.Combine(media,"bloodgulch.map"),game=="custom"?609:7,null);break;
            case string profile when profile.StartsWith("evolved-",StringComparison.Ordinal):
                var match=Regex.Match(profile,@"\Aevolved-([a-d][0-9]{2})-([0-9]{1,2})\z");
                Check(match.Success,"Expected evolved-<campaign map>-<BSP index>");
                reader.HaloStructure(Path.Combine(media,match.Groups[1].Value+".map"),7,int.Parse(match.Groups[2].Value));
                break;
            case "cod2":reader.Cod2Level(media,"iw_03.iwd","mp/mp_carentan");break;
            case "cod2-moscow":reader.Cod2Level(media,"iw_02.iwd","moscow");break;
            case "cod2-demolition":reader.Cod2Level(media,"iw_01.iwd","demolition");break;
            case "cod2-tankhunt":reader.Cod2Level(media,"iw_03.iwd","tankhunt");break;
            case "cod2-trainyard":reader.Cod2Level(media,"iw_03.iwd","trainyard");break;
            case string key when Cod4Zones.TryGetValue(key,out var zone):reader.Cod4Level(media,zone);break;
            default:throw new ArgumentException("Unknown game");
        }
        return reader.SaveLevel(game,textures);
    }

    string SaveLevel(string game,string textures)
    {
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(textures,"library.json")));
        var images=new Dictionary<string,(string id,string sha)>(StringComparer.OrdinalIgnoreCase);
        bool halo=game is "custom" or "evolved" || game.StartsWith("evolved-",StringComparison.Ordinal);
        string? map=halo?inputs.Keys.Single():null;
        if(map!=null)Check(doc.RootElement.GetProperty("inputs").GetProperty(map).GetString()==inputs[map],"Different Halo map");
        foreach(var row in doc.RootElement.GetProperty("records").EnumerateArray())
        {
            if(row.GetProperty("state").GetString()!="texture")continue;
            var detail=row.GetProperty("detail");
            string source=row.GetProperty("source").GetString()!;
            if(halo && (!source.StartsWith(map+"/",StringComparison.Ordinal) || !source.EndsWith("/bitmap-0",StringComparison.Ordinal)))continue;
            string key=halo?source.Split('/')[1]:Path.GetFileNameWithoutExtension(source);
            images[key]=(detail.GetProperty("Id").GetString()!,detail.GetProperty("sha256").GetString()!);
        }
        Directory.CreateDirectory(Path.Combine(root,"hmodel"));
        Directory.CreateDirectory(Path.Combine(root,"htex"));
        var surfaces=new List<object>();
        int textured=0,triangles=0,mapped=0;
        foreach(var (name,batch) in batches)
        {
            var mesh=batch.mesh;
            if(mesh.indices.Count==0)continue;
            mesh.Part(name,0);
            Model(name,mesh);
            string? texture=null;
            int count=mesh.indices.Count/3;
            if(batch.image!=null && images.TryGetValue(batch.image,out var item))
            {
                Check(Regex.IsMatch(item.id,@"\Ahtex/[A-F0-9]{24}\.htex\z"),"Unexpected texture id");
                texture=item.id;
                var target=Path.Combine(root,texture);
                if(!File.Exists(target))
                {
                    using var file=File.OpenRead(Path.Combine(textures,texture));
                    Check(Hash(file)==item.sha,"Texture hash mismatch");
                    file.Position=0;
                    using var copy=File.Open(target,FileMode.CreateNew,FileAccess.Write);
                    file.CopyTo(copy);
                }
                textured++;
                mapped+=count;
            }
            surfaces.Add(new{name,model=Key(name,"hmodel"),texture,batch.image,batch.inferredFrom,triangles=count});
            triangles+=count;
        }
        Check(mapped>0,"No texture resolved");
        var summary=new{game,materials=surfaces.Count,textured,triangles,mapped};
        using var manifest=File.Open(Path.Combine(root,"level.json"),FileMode.CreateNew,FileAccess.Write);
        JsonSerializer.Serialize(manifest,new{summary,inputs,surfaces,records},new JsonSerializerOptions{WriteIndented=true});
        return JsonSerializer.Serialize(summary);
    }

    void HaloStructure(string file,int version,int? bsp)
    {
        Source(file);
        byte[] b=File.ReadAllBytes(file);
        Check(b.Length>=2048 && b.AsSpan(0,4).SequenceEqual("daeh"u8) && I(b,4)==version && I(b,8)==b.Length,"Wrong Halo edition");
        int t=I(b,16);
        Range(b,t,1,72);
        Check(b.AsSpan(t+36,4).SequenceEqual("sgat"u8) &&
              b.AsSpan(t+40,4).SequenceEqual("rncs"u8),"Bad Halo scenario table");
        int bias=checked(I(b,t)-t-40);
        int Tag(int at)
        {
            int index=U(b,at);
            Check(index<I(b,t+12),"Unknown tag");
            int tag=checked(t+40+32*index);
            Range(b,tag,1,32);
            Check(I(b,tag+12)==I(b,at),"Tag salt mismatch");
            return tag;
        }
        int scenario=checked(I(b,t+60)-bias);
        Range(b,scenario,1,1456);
        int structures=I(b,scenario+1444);
        Check(bsp.HasValue ? bsp.Value>=0 && bsp.Value<structures : structures==1,"Unexpected Halo BSP index or count");
        int desc=checked(I(b,scenario+1448)-bias);
        Range(b,desc,structures,32);
        desc=checked(desc+(bsp??0)*32);
        int start=I(b,desc),size=I(b,desc+4);
        Range(b,start,size,1);
        Check(size>=24 && b.AsSpan(start+20,4).SequenceEqual("psbs"u8),"Bad BSP");
        int Block(int at,int count,int stride)
        {
            int offset=checked(I(b,at)-I(b,desc+8)+start);
            Check(offset>=start && count>=0 && offset+(long)count*stride<=start+size,"BSP extent");
            return offset;
        }
        int p=Block(start,1,272),total=I(b,p+248),faces=Block(p+252,total,6);
        int lights=I(b,p+260),maps=Block(p+264,lights,32);
        int processed=0;
        for(int j=0;j<lights;j++)
        {
            int n=I(b,maps+j*32+20);
            // Empty lightmap groups can have a null material pointer in campaign BSPs.
            if(n==0)continue;
            int materials=Block(maps+j*32+24,n,256);
            for(int k=0;k<n;k++)
            {
                int a=materials+256*k,shader=Tag(a+12),name=checked(I(b,shader+16)-bias);
                var batch=Material(ReadName(b,ref name));
                int layer=Encoding.ASCII.GetString(b,shader,4) switch
                {
                    "vnes"=>136, "ihcs"=>216, "xecs"=>228, _=>0
                };
                if(layer!=0)
                {
                    int bitmap=checked(I(b,shader+20)-bias+layer);
                    Range(b,bitmap,1,16);
                    if(b.AsSpan(bitmap,4).SequenceEqual("mtib"u8) && I(b,bitmap+12)!=-1)
                    {
                        Tag(bitmap+12);
                        batch.image=U(b,bitmap+12).ToString();
                    }
                }
                int first=I(b,a+20),count=I(b,a+24),vertices=I(b,a+180),bytes=I(b,a+216);
                Check(first==processed && count>=0 && count<=total-first && vertices>0 && vertices*56L<=bytes,"BSP surface range");
                int data=Block(a+228,bytes,1);
                var mesh=batch.mesh;
                int baseVertex=mesh.positions.Count;
                for(int v=0;v<vertices;v++,data+=56)mesh.Vertex(b,data,data+12,data+48);
                for(int i=0;i<count*3;i++)
                {
                    int vertex=U(b,faces+first*6+i*2);
                    Check(vertex<vertices,"BSP local index");
                    mesh.indices.Add((uint)(baseVertex+vertex));
                }
                processed+=count;
            }
        }
        Check(processed==total,"Missing BSP faces");
        if(bsp==0)
        {
            var scripts=ReadHaloScripts(b,scenario,bias);
            Directory.CreateDirectory(root);
            using var stream=File.Open(Path.Combine(root,"scenario.json"),FileMode.CreateNew,FileAccess.Write);
            JsonSerializer.Serialize(stream,new {map=Path.GetFileName(file),sha256=inputs[Path.GetFileName(file)],scripts},
                new JsonSerializerOptions { WriteIndented=true });
        }
    }

    void Cod2Level(string folder,string package,string map)
    {
        string path=Path.Combine(folder,package);
        Source(path);
        using var zip=ZipFile.OpenRead(path);
        var entry=zip.GetEntry($"maps/{map}.d3dbsp")??throw new InvalidDataException($"Missing {map} in {package}");
        Check(entry.Length is >=320 and <=134217728,"Unsupported BSP size");
        byte[] b=new byte[entry.Length];
        using(var file=entry.Open())file.ReadExactly(b);
        Check(b.AsSpan(0,4).SequenceEqual("IBSP"u8)&&I(b,4)==4,"Expected IBSP 4");
        (int,int) Lump(int id,int stride)
        {
            int bytes=I(b,8+id*8),offset=I(b,12+id*8);
            Range(b,offset,bytes,1);
            Check(offset>=320 && bytes%stride==0,"Invalid BSP lump");
            return (offset,bytes/stride);
        }
        var (names,n)=Lump(0,72);
        var (a,count)=Lump(7,16);
        var (vertices,nv)=Lump(8,68);
        var (indices,ni)=Lump(9,2);
        for(int j=0;j<count;j++,a+=16)
        {
            int material=U(b,a);
            Check(material<n,"Bad material index");
            int p=names+material*72;
            string name=ReadName(b,ref p);
            Check(name.Length is >0 and <64,"Bad BSP material name");
            DrawRange(Material(name),b,vertices,nv,indices,ni,a,false);
        }
        string library=Path.Combine(folder,"iw_13.iwd");
        Source(library);
        using var archive=ZipFile.OpenRead(library);
        foreach(var (name,batch) in batches)
        {
            var mat=archive.GetEntry("materials/"+name);
            if(mat==null)continue;
            Check(mat.Length is >=68 and <=1048576,"Material size");
            byte[] data=new byte[mat.Length];
            using(var stream=mat.Open())stream.ReadExactly(data);
            int at=I(data,60),key=I(data,0);
            Check(ReadName(data,ref key)==name,"Wrong material");
            Range(data,at,data[52],12);
            for(int j=0;j<data[52];j++,at+=12)
            {
                int role=I(data,at),image=I(data,at+8);
                if(ReadName(data,ref role)=="colorMap")batch.image=ReadName(data,ref image);
            }
        }
    }

    static void DrawRange(Batch batch,byte[] b,int vertices,int nv,int indices,int ni,int a,bool crash)
    {
        int start=I(b,a+4),count=U(b,a+8),size=U(b,a+10)*(crash?3:1),first=I(b,a+12);
        Check(first>=0 && first<=ni-size && size%3==0 && start>=0 && start<=nv-count,"Draw range");
        var mesh=batch.mesh;
        for(int i=0;i<size;i++)
        {
            int local=U(b,indices+2*(first+i));
            Check(local<count,"Invalid local index");
            int vertex=start+local,p=vertices+vertex*(crash?44:68);
            if(crash)for(int k=0;k<12;k+=4)
            {
                float x=F(b,p+k);
                Check(x>=F(b,a+24+k)-.2f && x<=F(b,a+36+k)+.2f,"Vertex outside surface bounds");
            }
            if(!batch.remap.TryGetValue(vertex,out uint index))
            {
                index=(uint)mesh.positions.Count;
                batch.remap.Add(vertex,index);
                if(!crash)mesh.Vertex(b,p,p+12,p+28);
                else
                {
                    mesh.positions.Add(new(F(b,p),F(b,p+4),F(b,p+8)));
                    mesh.uv.Add(new(F(b,p+20),F(b,p+24)));
                    float x=b[p+36]-127,y=b[p+37]-127,z=b[p+38]-127;
                    float m=MathF.Sqrt(x*x+y*y+z*z);
                    Check(m>0,"Zero normal");
                    mesh.normals.Add(new(x/m,y/m,z/m));
                }
            }
            mesh.indices.Add(index);
        }
    }
}
