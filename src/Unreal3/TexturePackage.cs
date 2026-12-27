using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>One cooked Texture2D level. External offsets are in the original physical bulk file.</summary>
public sealed record TextureMip(int Index,int Width,int Height,int Flags,int Size,int StoredBytes,int Offset,int? InlineOffset) {
    public bool Stripped => (Flags&32)!=0;
    public bool External => (Flags&1)!=0 && !Stripped;
}

/// <summary>Authoring information before selecting a usable level of detail.</summary>
public sealed record TextureInfo(int Id,string Path,string Format,string? OuterPackage,TextureMip[] Mips,int TrailingBytes) {
    public string? TextureCacheName { get; init; }
    public TextureMip LargestAvailable() => Mips.Where(m=>!m.Stripped).MaxBy(m=>(long)m.Width*m.Height) ??
        throw new InvalidDataException("No available texture mip.");
}

/// <summary>Read texture objects only in explicitly supported serialized layouts.</summary>
public sealed class TexturePackage {
    readonly byte[] Raw;
    readonly PropertyPackage Properties;
    public PackageTable Table { get; }
    public PackageVersion Version { get; }

    public TexturePackage(string file,byte[] package):this(new PropertyPackage(file,package)) { }

    /// <summary>Reuse a verified property graph and its original expanded bytes for texture reads.</summary>
    public TexturePackage(PropertyPackage properties) {
        ArgumentNullException.ThrowIfNull(properties);
        Properties=properties;
        Version=Properties.Version;Table=Properties.Table;Raw=Properties.RawBytes;
    }

    string? Outer(int id) {
        var seen=new HashSet<int>();
        while (id>0 && seen.Add(id)) {
            var item=Table.Exports[id-1];
            if (item.Parent==0) return item.Kind=="Package"?item.Name:null;
            id=item.Parent;
        }
        if (id>=0) throw new InvalidDataException("Invalid texture object ancestry.");
        return null;
    }

    public TextureInfo Read(int id) {
        if (id<1 || id>Table.Exports.Length || Table.Exports[id-1] is not {Kind:"Texture2D"} item)
            throw new InvalidDataException("Expected a Texture2D export.");
        int pos=item.Offset,end=item.Offset+item.Bytes;
        void Skip(int length) {
            if (length<0 || length>end-pos) throw new InvalidDataException($"Export {id} truncated at {pos-item.Offset}.");
            pos+=length;
        }
        int Int() { Skip(4); return BinaryPrimitives.ReadInt32LittleEndian(Raw.AsSpan(pos-4)); }
        bool layout727=Version is (727,75,false);
        string? format=null,cache=null;
        var properties=Properties.ReadTagged(id,4);
        if(properties.Items.Length==0&&properties.NativeTail.Length==0)
            throw new InvalidDataException("Texture2D has no properties or native payload.");
        if (properties.NativeTail.IsEmpty)
            throw new InvalidDataException("Texture2D has properties but no native payload.");
        foreach(var tag in properties.Items) {
            if (tag.Name.Text=="Format") {
                if (format!=null || tag.Type.Text!="ByteProperty" || tag.DeclaredSize!=8 || tag.ArrayIndex!=0 ||
                    TaggedPropertyReader.Later(Version) && tag.EnumType?.Text!="EPixelFormat" || tag.Value is not NativeName)
                    throw new InvalidDataException("Invalid or ambiguous pixel format.");
                format=((NativeName)tag.Value).Text;
            } else if (tag.Name.Text=="TextureFileCacheName") {
                if (cache!=null || tag.Type.Text!="NameProperty" || tag.DeclaredSize!=8 || tag.ArrayIndex!=0 || tag.Value is not NativeName)
                    throw new InvalidDataException("Invalid or ambiguous texture cache.");
                cache=((NativeName)tag.Value).Text;
            }
        }
        pos=properties.End;
        if (format==null) throw new InvalidDataException("Missing texture pixel format.");
        // The 727/75 native tail starts directly with the mip count. Earlier layouts include source art first.
        if (!layout727) {
            int artFlags=Int(),artSize=Int(),artStored=Int(),artOffset=Int();
            if (artSize!=0 || artStored is not (0 or -1) || artStored==-1 && (artOffset!=-1 || (artFlags&32)==0))
                throw new InvalidDataException("Unexpected nonempty source art.");
        }
        int count=Int();
        // Preserve observed empty directories without manufacturing image data from properties.
        bool emptyLayout=layout727 && pos==end ||
            // 740/26 retains 16 opaque bytes and a final zero word. Nonzero opaque bytes
            // were observed with the source-art offset pointing exactly at the mip count.
            Version is (740,26,false) && end-pos==20 &&
                BinaryPrimitives.ReadInt32LittleEndian(Raw.AsSpan(end-4))==0 &&
                (Raw.AsSpan(pos,16).IndexOfAnyExcept((byte)0)<0 ||
                 BinaryPrimitives.ReadInt32LittleEndian(Raw.AsSpan(pos-8))==pos-4) ||
            Version is (887,41,false) && end-pos==48 && Raw.AsSpan(pos,40).IndexOfAnyExcept((byte)0)<0 &&
                BinaryPrimitives.ReadInt32LittleEndian(Raw.AsSpan(pos+40))==end-4 &&
                BinaryPrimitives.ReadInt32LittleEndian(Raw.AsSpan(end-4))==0;
        if (count is <0 or >64 || count==0 && !emptyLayout)
            throw new InvalidDataException("Invalid mip count.");
        var mips=new TextureMip[count];
        for (int i=0;i<count;i++) {
            int flags=Int(),size=Int(),stored=Int(),offset=Int();
            bool removed=(flags&32)!=0;
            if (removed) {
                if (flags!=33 || size!=0 || stored!=-1 || offset!=-1)
                    throw new InvalidDataException("Invalid stripped mip descriptor.");
            } else if (size<=0 || stored<=0 || offset<0 || stored>PackageFiles.MaximumBytes)
                throw new InvalidDataException($"Invalid mip extent at {i}.");
            int? inline=null;
            if ((flags&1)==0) { inline=pos; Skip(stored); }
            int width=Int(),height=Int();
            if (width<=0 || height<=0 || i>0 && (width>mips[i-1].Width || height>mips[i-1].Height))
                throw new InvalidDataException("Invalid mip dimensions or order.");
            mips[i]=new(i,width,height,flags,size,stored,offset,inline);
        }
        return new(id,Table.ObjectPath(id),format,Outer(id),mips,end-pos) {
            TextureCacheName=cache=="None"?null:cache
        };
    }

    /// <summary>Read exactly one mip. An external range must be supplied explicitly by the caller.</summary>
    public byte[] Decode(int id,int index,ReadOnlySpan<byte> external=default) {
        var texture=Read(id);
        if ((uint)index>=texture.Mips.Length) throw new InvalidDataException("Missing mip index.");
        var mip=texture.Mips[index];
        if (mip.Stripped) throw new InvalidDataException("Mip removed from source package.");
        if (mip.External ? external.Length!=mip.StoredBytes : !external.IsEmpty)
            throw new InvalidDataException("External bulk input does not match this mip.");
        int needed=TexturePixels.StorageBytes(texture.Format,mip.Width,mip.Height);
        if (needed!=mip.Size) throw new InvalidDataException($"Invalid {texture.Format} mip byte count, expected {needed}, got {mip.Size}.");
        ReadOnlySpan<byte> stored=mip.InlineOffset is int pos ? Raw.AsSpan(pos,mip.StoredBytes) : external;
        if ((mip.Flags&~1)==16) {
            var expanded=new byte[needed];
            PackageChunks.ExpandChunk(stored,expanded);
            return TexturePixels.Rgba(texture.Format,mip.Width,mip.Height,expanded);
        }
        if ((mip.Flags&~1)!=0) throw new InvalidDataException("Unsupported bulk flags "+mip.Flags);
        return TexturePixels.Rgba(texture.Format,mip.Width,mip.Height,stored);
    }
}
