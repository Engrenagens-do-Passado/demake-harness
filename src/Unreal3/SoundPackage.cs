using System.Buffers.Binary;
namespace helengine.demake.unreal3;

public sealed record SoundWave(int Id,string Path,int Channels,int SampleRate,int? SampleDataSize,float DeclaredDuration,
    int RawFlags,int RawOffset,int PcFlags,int DeclaredOffset,int InlineOffset,int TrailingBytes,ReadOnlyMemory<byte> Ogg,OggInfo Stream);

/// <summary>Exact 490/9 LE SoundNodeWave PC bulk reader. No engine or external decoder dependency.</summary>
public sealed class SoundPackage {
    public PropertyPackage Package {get;}
    public SoundPackage(string file,byte[] bytes) {
        var version=PackageVersion.Read(bytes);
        if(version is not {Version:490,Licensee:9,BigEndian:false})throw new InvalidDataException("Unsupported SoundNodeWave payload layout "+version);
        Package=new(file,bytes);
    }
    public SoundWave Read(int id) {
        if(id<1||id>Package.Table.Exports.Length||Package.Table.Exports[id-1].Kind!="SoundNodeWave")throw new InvalidDataException("Expected a SoundNodeWave export.");
        var tags=Package.ReadTagged(id,4);
        PropertyTag? Field(string name,bool required=true) {
            var rows=tags.Items.Where(t=>t.Name.Text==name).ToArray();
            if(rows.Length>1||rows.Length==0&&required||rows.Length==1&&rows[0].ArrayIndex!=0)throw new InvalidDataException("Missing or ambiguous sound property "+name);
            return rows.SingleOrDefault();
        }
        int Integer(string name)=>Field(name) is {Value:int n}?n:throw new InvalidDataException("Invalid sound integer "+name);
        int channels=Integer("NumChannels"),rate=Integer("SampleRate");
        if(Field("Duration") is not {Value:float duration}||!float.IsFinite(duration)||duration<=0||channels is <1 or >8||rate is <8000 or >384000)throw new InvalidDataException("Invalid sound metadata.");
        int? dataSize=Field("SampleDataSize",false) switch{null=>null,{Value:int n} when n>=0=>n,_=>throw new InvalidDataException("Invalid sound sample data size.")};
        var tail=tags.NativeTail;
        if(tail.Length<32)throw new InvalidDataException("Short SoundNodeWave bulk descriptors.");
        int Word(int offset)=>BinaryPrimitives.ReadInt32LittleEndian(tail.Span[offset..]);
        int rawFlags=Word(0),rawSize=Word(4),rawStored=Word(8),rawOffset=Word(12);
        if(rawSize!=0||rawStored is not (0 or -1)||rawStored==-1&&(rawFlags&32)==0)throw new InvalidDataException("Nonempty or unsupported raw sound bulk.");
        int flags=Word(16),size=Word(20),stored=Word(24),offset=Word(28);
        if(flags!=0||size<=0||size!=stored||size>tail.Length-32)throw new InvalidDataException("Unsupported or invalid PC sound bulk extent.");
        var ogg=tail.Slice(32,size);var info=OggVorbis.Read(ogg.Span);
        if(info.Channels!=channels||info.SampleRate!=rate)throw new InvalidDataException("Vorbis headers disagree with sound properties.");
        return new(id,Package.Table.ObjectPath(id),channels,rate,dataSize,duration,rawFlags,rawOffset,flags,offset,tags.End+32,tail.Length-32-size,ogg,info);
    }
}
