using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using helengine.demake.unreal3;

namespace helengine.demake.windows;

/// <summary>Source BSP20 base colour only. Ignores shader fallbacks, proxies, reflections and animation.</summary>
internal sealed class SourceTextures : IDisposable
{
    readonly record struct Entry(string File,long Offset,int Count,ReadOnlyMemory<byte> Prefix);
    readonly Dictionary<string,Entry> files=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ZipArchiveEntry> packed=new(StringComparer.OrdinalIgnoreCase);
    readonly string[] roots;
    readonly ZipArchive? zip;

    static int I(ReadOnlySpan<byte> b,int p) => BinaryPrimitives.ReadInt32LittleEndian(b[p..]);
    static int U(ReadOnlySpan<byte> b,int p) => BinaryPrimitives.ReadUInt16LittleEndian(b[p..]);
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidDataException(message);
    }

    public SourceTextures(string gameRoot,byte[]? bsp=null)
    {
        if(bsp!=null)Require(bsp.Length>=1036 && bsp.AsSpan(0,4).SequenceEqual("VBSP"u8) && I(bsp,4)==20,"Expected Source BSP20.");
        var game=new DirectoryInfo(gameRoot);
        roots=[game.FullName,Path.Combine(game.Parent?.FullName??game.FullName,"hl2")];
        foreach(string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if(!Directory.Exists(root))continue;
            foreach(var path in Directory.EnumerateFiles(root,"*_dir.vpk").Order(StringComparer.OrdinalIgnoreCase))
                Index(path,bsp==null);
        }
        if(bsp==null)return;
        const int lump=8+40*16;
        int offset=I(bsp,lump),length=I(bsp,lump+4);
        Require(offset>=0 && length>=0 && offset<=bsp.Length-length,"Invalid BSP pakfile.");
        if(length==0)return;
        zip=new ZipArchive(new MemoryStream(bsp,offset,length,false),ZipArchiveMode.Read);
        try
        {
            foreach(var item in zip.Entries)
                packed.TryAdd(item.FullName.Replace('\\','/'),item);
        }
        catch { zip.Dispose(); throw; }
    }

    public void Dispose() => zip?.Dispose();

    void Index(string path,bool models)
    {
        using var stream=File.OpenRead(path);
        Span<byte> header=stackalloc byte[28];
        stream.ReadExactly(header[..12]);
        int version=I(header,4),length=I(header,8);
        Require(I(header,0)==0x55aa1234 && version is 1 or 2,"Unsupported VPK directory.");
        if(version==2)stream.ReadExactly(header[12..]);
        Require(length>0 && length<=64*1024*1024 && length<=stream.Length-stream.Position,"Invalid VPK tree size.");
        var tree=new byte[length];
        stream.ReadExactly(tree);
        long embedded=version==2 ? I(header,12) : stream.Length-stream.Position;
        Require(embedded>=0 && embedded<=stream.Length-stream.Position,"Invalid VPK inline data size.");
        int cursor=0;
        string Token()
        {
            int start=cursor;
            int end=Array.IndexOf(tree,(byte)0,start);
            Require(end>=start && end-start<=1024,"Invalid VPK path.");
            cursor=end+1;
            return Encoding.UTF8.GetString(tree,start,end-start);
        }
        while(Token() is {Length:>0} ext)
        while(Token() is {Length:>0} folder)
        while(Token() is {Length:>0} stem)
        {
            Require(cursor<=length-18 && U(tree,cursor+16)==65535,"Invalid VPK record.");
            int prefix=U(tree,cursor+4),volume=U(tree,cursor+6),count=I(tree,cursor+12);
            long offset=(uint)I(tree,cursor+8);
            cursor+=18;
            Require(prefix<=length-cursor,"Invalid VPK preload.");
            var preload=tree.AsMemory(cursor,prefix);
            cursor+=prefix;
            if(ext.ToLowerInvariant() is not ("vmt" or "vtf") &&
                (!models || ext.ToLowerInvariant() is not ("vvd" or "vtx" or "mdl")))continue;
            string file=path;
            if(volume==0x7fff)
            {
                Require(count>=0 && offset+count<=embedded,"Invalid inline texture.");
                offset+=stream.Position;
            }
            else file=path[..^7]+$"{volume:D3}.vpk";
            files.TryAdd($"{folder}/{stem}.{ext}",new Entry(file,offset,count,preload));
        }
        Require(cursor==length,"Unexpected VPK tree tail.");
    }

    public byte[] ModelPart(string name,string extension)
    {
        Require(extension is ".mdl" or ".vvd" or ".dx90.vtx","Unsupported model part.");
        return Load(name,extension,"models/") ?? throw new InvalidDataException("Missing model part "+name+extension);
    }

    byte[]? Load(string name,string extension,string prefix="materials/")
    {
        string key=name.Replace('\\','/').ToLowerInvariant();
        if(!key.StartsWith(prefix,StringComparison.Ordinal))key=prefix+key;
        if(!key.EndsWith(extension,StringComparison.Ordinal))key+=extension;
        if(key.Length>512 || key.IndexOfAny([':', '\0'])>=0 ||
            key.Split('/').Any(s=>s is "" or "." or ".." || s.EndsWith(' ') || s.EndsWith('.')))return null;
        int limit=extension==".vmt"?1024*1024:128*1024*1024;
        if(packed.TryGetValue(key,out var item))
        {
            if(item.Length>limit)return null;
            using var src=item.Open();
            var result=new byte[(int)item.Length];
            src.ReadExactly(result);
            return result;
        }
        if(!files.TryGetValue(key,out var entry))
        {
            foreach(var root in roots)
            {
                string path=Path.Combine(root,key);
                if(!File.Exists(path))continue;
                using var file=File.OpenRead(path);
                if(file.Length>limit)return null;
                var data=new byte[(int)file.Length];
                file.ReadExactly(data);
                return data;
            }
            return null;
        }
        if(entry.Count<0 || entry.Count>limit-entry.Prefix.Length)return null;
        if(entry.Count==0)return entry.Prefix.ToArray();
        if(!File.Exists(entry.File))return null;
        using var archive=File.OpenRead(entry.File);
        if(entry.Offset>archive.Length-entry.Count)return null;
        archive.Position=entry.Offset;
        var bytes=new byte[entry.Prefix.Length+entry.Count];
        entry.Prefix.Span.CopyTo(bytes);
        archive.ReadExactly(bytes.AsSpan(entry.Prefix.Length));
        return bytes;
    }

    // Read only root key/value pairs and base-texture overrides in material patches.
    static IEnumerable<string> Tokens(string text)
    {
        for(int i=0;i<text.Length;)
        {
            char c=text[i++];
            if(char.IsWhiteSpace(c)||c=='\uFEFF')continue;
            if(c=='/' && i<text.Length && text[i]=='/')
            {
                while(i<text.Length && text[i]!='\n')i++;
                continue;
            }
            if(c is '{' or '}'){yield return c.ToString();continue;}
            if(c=='"')
            {
                int end=text.IndexOf('"',i);
                if(end<0)yield break;
                yield return text[i..end];
                i=end+1;
                continue;
            }
            int start=i-1;
            while(i<text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('{' or '}' or '"'))i++;
            yield return text[start..i];
        }
    }

    string? BaseMap(string material,int depth)
    {
        if(depth>8 || Load(material,".vmt") is not byte[] data)return null;
        using var it=Tokens(Encoding.UTF8.GetString(data)).GetEnumerator();
        if(!it.MoveNext())return null;
        bool patch=it.Current.Equals("patch",StringComparison.OrdinalIgnoreCase);
        string? parent=null;
        int level=0;
        bool overrides=false;
        string? key=null;
        while(it.MoveNext())
        {
            string token=it.Current;
            if(token=="{")
            {
                if(level==1)overrides=patch && key is "replace" or "insert";
                level++;
                key=null;
            }
            else if(token=="}"){if(--level<=0)break;key=null;}
            else if(level==1 || (level==2 && overrides))
            {
                if(key==null){key=token.ToLowerInvariant();continue;}
                if(key=="$basetexture")return token;
                if(patch && key=="include")parent=token;
                key=null;
            }
        }
        return parent==null?null:BaseMap(parent,depth+1);
    }

    public (int Width,int Height,byte[] Rgba)? Read(string material)
    {
        string? name=BaseMap(material,0);
        return name!=null && Load(name,".vtf") is byte[] bytes ? Decode(bytes) : null;
    }

    // PC VTF stores mips smallest first, then all frames within each mip. Use frame zero.
    internal static (int Width,int Height,byte[] Rgba)? Decode(ReadOnlySpan<byte> b)
    {
        if(b.Length<64 || !b[..4].SequenceEqual("VTF\0"u8) || I(b,4)!=7)return null;
        int version=I(b,8),header=I(b,12),width=U(b,16),height=U(b,18),frames=U(b,24),levels=b[56];
        if(version is <0 or >5 || header<(version>=2?80:64) || header>b.Length ||
            (I(b,20)&0x4000)!=0 || (version>=2 && U(b,63)!=1) ||
            frames==0 || width==0 || height==0 || width>8192 || height>8192 ||
            levels==0 || levels>1+System.Numerics.BitOperations.Log2((uint)Math.Max(width,height)))return null;
        string? format=I(b,52) switch
        {
            13 or 20=>"PF_DXT1",14=>"PF_DXT3",15=>"PF_DXT5",12=>"PF_A8R8G8B8",_=>null
        };
        if(format==null)return null;
        long offset=header;
        if(version>=3)
        {
            int count=I(b,68);
            if(count<1 || count>(header-80)/8)return null;
            offset=-1;
            for(int i=0;i<count;i++)
            {
                int p=80+i*8;
                if(I(b,p)!=0x30)continue;
                if(offset!=-1)return null;
                offset=I(b,p+4);
            }
            if(offset<header)return null;
        }
        else if(b[61]!=0 || b[62]!=0)
        {
            if(I(b,57)!=13 || b[61]==0 || b[62]==0)return null;
            offset+=TexturePixels.StorageBytes("PF_DXT1",b[61],b[62]);
        }
        for(int i=levels-1;i>0;i--)
            offset+=(long)frames*TexturePixels.StorageBytes(format,Math.Max(1,width>>i),Math.Max(1,height>>i));
        int size=TexturePixels.StorageBytes(format,width,height);
        if(offset+(long)size*frames>b.Length)return null;
        return (width,height,TexturePixels.Rgba(format,width,height,b.Slice((int)offset,size)));
    }
}
