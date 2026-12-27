namespace helengine.demake.unreal3;

public sealed record FmodSoundResource(int Id,string Path,int NativeOffset,FmodEmbeddedDesigner Designer);

/// <summary>Verified 576/21 LE RFMODSound package adapter. Event and playback selection remain unresolved.</summary>
public sealed class FmodPackage {
    public PropertyPackage Package {get;}
    public FmodPackage(string file,byte[] bytes) {
        var version=PackageVersion.Read(bytes);
        if(version is not {Version:576,Licensee:21,BigEndian:false})
            throw new InvalidDataException("Unsupported RFMODSound package variant.");
        Package=new(file,bytes);
    }
    public FmodSoundResource Read(int id) {
        if(id<1||id>Package.Table.Exports.Length||Package.Table.Exports[id-1].Kind!="RFMODSound")
            throw new InvalidDataException("Expected an RFMODSound export.");
        var tags=Package.ReadTagged(id,4);
        return new(id,Package.Table.ObjectPath(id),tags.End,FmodEmbeddedDesigner.ReadNative(Package.Version,tags.NativeTail));
    }
}
