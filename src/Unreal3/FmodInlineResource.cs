namespace helengine.demake.unreal3;

/// <summary>Exact 740/26 LE cooked inline resource envelope. FEV body revision is not a decoded event layout.</summary>
public sealed record FmodInlineResource(string Kind,int DeclaredOffset,int DataOffset,ReadOnlyMemory<byte> Data,
    ReadOnlyMemory<byte> RemainingNative) {
    public static FmodInlineResource ReadNative(PackageVersion version,string kind,ReadOnlyMemory<byte> native) {
        if(version is not {Version:740,Licensee:26,BigEndian:false}||kind is not ("YFMODResource_FEV" or "YFMODResource_FSB"))
            throw new InvalidDataException("Unsupported inline FMOD resource variant or class.");
        var r=new FmodCursor(native);uint flags=r.U32();int elements=r.Positive(),stored=r.Positive(),offset=r.I32();
        if(flags!=0||elements!=stored)throw new InvalidDataException("Unsupported inline FMOD resource bulk.");
        int at=r.Position;var data=r.Take(stored);
        ReadOnlySpan<byte> signature=kind=="YFMODResource_FEV"?"FEV1"u8:"FSB4"u8;
        if(data.Length<8||!data.Span[..4].SequenceEqual(signature))throw new InvalidDataException("Inline FMOD resource signature disagrees with class.");
        return new(kind,offset,at,data,native[r.Position..]);
    }
}

public sealed record FmodInlineObject(int Id,string Path,int NativeOffset,bool? DeclaredCooked,FmodInlineResource Resource);

public sealed class FmodInlinePackage {
    public PropertyPackage Package {get;}
    public FmodInlinePackage(string file,byte[] bytes) {
        if(PackageVersion.Read(bytes) is not {Version:740,Licensee:26,BigEndian:false})
            throw new InvalidDataException("Unsupported inline FMOD resource package variant.");
        Package=new(file,bytes);
    }
    public FmodInlineObject Read(int id) {
        if(id<1||id>Package.Table.Exports.Length)throw new InvalidDataException("Inline FMOD resource export ID out of range.");
        var row=Package.Table.Exports[id-1];
        if(row.Kind is not ("YFMODResource_FEV" or "YFMODResource_FSB"))throw new InvalidDataException("Expected inline FMOD resource export.");
        var tags=Package.ReadTagged(id,4);var cooked=tags.Items.Where(x=>x.Name.Text=="m_isCooked").ToArray();
        if(cooked.Length>1||cooked.Length==1&&cooked[0] is not {ArrayIndex:0,Value:true})
            throw new InvalidDataException("Unsupported explicit cooked flag on inline FMOD resource.");
        return new(id,Package.Table.ObjectPath(id),tags.End,cooked.Length==0?null:true,
            FmodInlineResource.ReadNative(Package.Version,row.Kind,tags.NativeTail));
    }
}
