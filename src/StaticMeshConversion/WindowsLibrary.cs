using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using helengine.files;
using helengine.demake.unreal3;

namespace helengine.demake.windows;

/// <summary>Read-only conversion of selected PC storage layouts. Names in archives are never file paths.</summary>
public sealed partial class WindowsLibrary
{
    readonly string root;
    readonly List<object> records = [];
    readonly Dictionary<string,int> counts = [];
    readonly Dictionary<string,string> inputs = [];
    WindowsLibrary(string rootPath) => root = rootPath;
    static void Check(bool ok,string reason) { if (!ok) throw new InvalidDataException(reason); }
    static int U(byte[] b,int at) => BitConverter.ToUInt16(b,at);
    static int I(byte[] b,int at) => BitConverter.ToInt32(b,at);
    static float F(byte[] b,int at)
    {
        float f = BitConverter.ToSingle(b,at);
        Check(float.IsFinite(f),"Nonfinite component");
        return f;
    }
    static string Hash(Stream s) => Convert.ToHexString(SHA256.HashData(s));
    void Source(string file)
    {
        using var stream = File.OpenRead(file);
        inputs.Add(Path.GetFileName(file),Hash(stream));
    }
    void Record(string source,string state,object? detail=null)
    {
        counts[state]=counts.GetValueOrDefault(state)+1;
        records.Add(new {source,state,detail});
    }
    string Key(string name,string ext) =>
        $"{ext}/{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..24]}.{ext}";
    void Write(Asset asset,string source)
    {
        using var stream = new MemoryStream();
        EditorAssetBinarySerializer.Serialize(stream,asset);
        stream.Position=0;
        var result=PackagedAssetBinarySerializer.Deserialize(stream);
        using var release=(IDisposable)result;
        object detail;
        stream.Position=0;
        string sha256=Hash(stream);
        if(asset is TextureAsset t && result is TextureAsset r)
        {
            Check(t.Width==r.Width && t.Height==r.Height && t.ColorFormat==r.ColorFormat &&
                t.AlphaPrecision==r.AlphaPrecision && t.Colors.AsSpan().SequenceEqual(r.Colors),"HELE pixel mismatch");
            detail=new {t.Id,sha256,t.Width,t.Height};
        }
        else if(asset is ModelAsset m && result is ModelAsset n)
        {
            Check(m.Positions.SequenceEqual(n.Positions) && m.TexCoords.SequenceEqual(n.TexCoords) &&
                m.Normals.SequenceEqual(n.Normals) && m.Indices32.SequenceEqual(n.Indices32) &&
                m.Submeshes.Select(Sub).SequenceEqual(n.Submeshes.Select(Sub)),"HELE mesh mismatch");
            detail=new {m.Id,sha256,vertices=m.Positions.Length,triangles=m.Indices32.Length/3,slots=m.Submeshes.Length};
        }
        else throw new InvalidDataException("HELE type mismatch");
        using var file=File.Open(Path.Combine(root,asset.Id),FileMode.CreateNew,FileAccess.Write);
        stream.WriteTo(file);
        Record(source,asset is TextureAsset ? "texture" : "model",detail);
        static object Sub(ModelSubmeshAsset s) => (s.IndexStart,s.IndexCount,s.MaterialSlotName);
    }
    void Texture(string name,int width,int height,byte[] rgba)
    {
        using var t=new TextureAsset {Id=Key(name,"htex"),Width=checked((ushort)width),Height=checked((ushort)height),
            ColorFormat=TextureAssetColorFormat.Rgba32,AlphaPrecision=TextureAssetAlphaPrecision.A8,Colors=rgba};
        Write(t,name);
    }
    sealed class Mesh
    {
        internal readonly List<float3> positions=[],normals=[];
        internal readonly List<float2> uv=[];
        internal readonly List<uint> indices=[];
        internal readonly List<ModelSubmeshAsset> slots=[];
        internal void Vertex(byte[] b,int p,int n,int tex,float u=1,float v=1)
        {
            positions.Add(new(F(b,p),F(b,p+4),F(b,p+8)));
            normals.Add(new(F(b,n),F(b,n+4),F(b,n+8)));
            uv.Add(new(F(b,tex)*u,F(b,tex+4)*v));
        }
        internal void Part(string name,int start)
        {
            if (indices.Count>start) slots.Add(new(){IndexStart=start,IndexCount=indices.Count-start,MaterialSlotName=name});
        }
    }
    void Model(string name,Mesh mesh)
    {
        if(mesh.indices.Count==0){Record(name,"empty");return;}
        using var model=new ModelAsset{Id=Key(name,"hmodel"), Positions=mesh.positions.ToArray(),
            Normals=mesh.normals.ToArray(),TexCoords=mesh.uv.ToArray(),Indices32=mesh.indices.ToArray(),
            Indices16=[],Submeshes=mesh.slots.ToArray()};
        Write(model,name);
    }

    public static string ConvertDirectory(string path,string output)
    {
        Check(Path.IsPathFullyQualified(path)&&Path.IsPathFullyQualified(output)&&!Path.Exists(output),"Supply absolute paths and a fresh output");
        var lib=new WindowsLibrary(output);
        Directory.CreateDirectory(Path.Combine(output,"htex"));
        Directory.CreateDirectory(Path.Combine(output,"hmodel"));
        foreach(var archive in Directory.GetFiles(path,"*.iwd").Order()) lib.Archive(archive);
        foreach(var fastFile in Directory.GetFiles(path,"*.ff").Order()) lib.FastFile(fastFile);
        foreach(var map in Directory.GetFiles(path,"*.map").Order())
            if(!new[]{"bitmaps","sounds","loc"}.Contains(Path.GetFileNameWithoutExtension(map),StringComparer.OrdinalIgnoreCase))
                lib.Halo(map,Path.Combine(path,"bitmaps.map"));
        Check(lib.records.Count>0,"No supported inputs");
        var report=new {lib.inputs,lib.counts,lib.records};
        using var file=File.Open(Path.Combine(output,"library.json"),FileMode.CreateNew,FileAccess.Write);
        JsonSerializer.Serialize(file,report,new JsonSerializerOptions{WriteIndented=true});
        return JsonSerializer.Serialize(lib.counts);
    }

    void Archive(string path)
    {
        Source(path);
        using var archive=ZipFile.OpenRead(path);
        foreach(var entry in archive.Entries)
        {
            if(entry.Name.Length==0) continue;
            string name=Path.GetFileName(path)+"/"+entry.FullName;
            bool image=entry.FullName.EndsWith(".iwi",StringComparison.OrdinalIgnoreCase);
            if(!image && !entry.FullName.StartsWith("xmodelsurfs/",StringComparison.Ordinal))
            { Record(name,"other"); continue; }
            Check(entry.Length is >0 and <=67108864,"Invalid member size");
            byte[] data=new byte[entry.Length];
            using(var stream=entry.Open()) {stream.ReadExactly(data);Check(stream.ReadByte()==-1,"Long entry");}
            if(image) Iwi(name,data); else Surface(name,data);
        }
    }

    public static byte[] DecodeIwi(byte[] b)
    {
        Check(b.Length>=28 && b.AsSpan(0,3).SequenceEqual("IWi"u8) && b[3] is 5 or 6 && I(b,12)==b.Length,"Invalid IWi header");
        int w=U(b,6),h=U(b,8);
        Check((b[5]&0x1c)==0 && U(b,10)==1,"Unsupported IWi dimensions");
        string format=b[4] switch{11=>"PF_DXT1",12=>"PF_DXT3",13=>"PF_DXT5",1=>"PF_A8R8G8B8",
            _=>throw new NotSupportedException("IWi codec")};
        int size=TexturePixels.StorageBytes(format,w,h);
        Check(size<=b.Length-28 && (b.Length-size==28 || I(b,16)==b.Length-size),"Invalid IWi mip extent");
        return TexturePixels.Rgba(format,w,h,b.AsSpan(b.Length-size));
    }
    void Iwi(string name,byte[] b)
    {
        Check(b.Length>=28 && b.AsSpan(0,3).SequenceEqual("IWi"u8) && b[3] is 5 or 6 && I(b,12)==b.Length,"Invalid IWi");
        if((b[5]&0x1c)!=0 || U(b,10)!=1){Record(name,"iwi-volume-or-cube");return;}
        if(b[4] is not (1 or 11 or 12 or 13)){Record(name,"iwi-codec-"+b[4]);return;}
        Texture(name,U(b,6),U(b,8),DecodeIwi(b));
    }
    void Surface(string name,byte[] b)
    {
        Check(b.Length>=4 && U(b,0)==20,"Unexpected surface version");
        int pos=4;
        var mesh=new Mesh();
        for(int s=0;s<U(b,2);s++)
        {
            Check(pos+7<=b.Length,"Truncated surface");
            int type=b[pos],nv=U(b,pos+1),nt=U(b,pos+3),bone=U(b,pos+5);
            if(type>2 || bone==65535){Record(name,"non-rigid-or-unknown");return;}
            pos+=7;
            Check(pos+60*nv+6*nt<=b.Length,"Truncated rigid mesh");
            int first=mesh.positions.Count,start=mesh.indices.Count;
            for(int i=0;i<nv;i++,pos+=60)mesh.Vertex(b,pos+48,pos,pos+16);
            for(int i=0;i<nt*3;i++,pos+=2)
            {
                int index=U(b,pos);
                Check(index<nv,"Invalid triangle");
                mesh.indices.Add((uint)(first+index));
            }
            mesh.Part($"surface_{s}_bone_{bone}",start);
        }
        Check(pos==b.Length,"Unexpected surface tail");
        Model(name,mesh);
    }
}
