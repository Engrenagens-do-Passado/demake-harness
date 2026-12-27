using System.Buffers.Binary;
namespace helengine.demake.unreal3;

public sealed record SoundWave(int Id,string Path,int Channels,int SampleRate,int? SampleDataSize,float DeclaredDuration,
    int RawFlags,int RawOffset,int PcFlags,int DeclaredOffset,int InlineOffset,int TrailingBytes,ReadOnlyMemory<byte> Ogg,OggInfo Stream);

/// <summary>Verified 490/9, 536/43 and 887/41 LE SoundNodeWave inline PC Vorbis bulk model. No engine or external decoder dependency.</summary>
public sealed class SoundPackage {
    public PropertyPackage Package {get;}
    public SoundPackage(string file,byte[] bytes):this(new PropertyPackage(file,bytes)) { }
    /// <summary>Reuse an already checked package without expanding or copying its native bytes again.</summary>
    public SoundPackage(PropertyPackage package) {
        var version=package.Version;
        if(version is not {Version:490,Licensee:9,BigEndian:false} and not {Version:536,Licensee:43,BigEndian:false} and not {Version:887,Licensee:41,BigEndian:false})throw new InvalidDataException("Unsupported SoundNodeWave payload layout "+version);
        Package=package;
    }
    // The confirmed 887/41 layout stores an empty raw descriptor, a complete
    // inline Vorbis stream, and seven empty bulk descriptors with absolute offsets.
    internal static void Check887(ReadOnlySpan<byte> tail,int start,int stored,int pcmBytes,double seconds,OggInfo stream) {
        if(stored<1||start<0||tail.Length-144!=stored||tail.Length>int.MaxValue-start)
            throw new InvalidDataException("Unexpected 887/41 wave extent.");
        for(int i=0;i<9;i++) {
            int at=16*i+(i>=2?stored:0);
            int count=i==1?stored:0;
            var row=tail.Slice(at,16);
            if(BinaryPrimitives.ReadInt32LittleEndian(row)!=0||BinaryPrimitives.ReadInt32LittleEndian(row[4..])!=count||
               BinaryPrimitives.ReadInt32LittleEndian(row[8..])!=count||BinaryPrimitives.ReadInt32LittleEndian(row[12..])!=start+at+16)
                throw new InvalidDataException("Invalid 887/41 descriptor "+i);
        }
        if(stream.Samples<=0||pcmBytes<=0||pcmBytes%(2*stream.Channels)!=0||pcmBytes/(2*stream.Channels)!=stream.Samples||
           !double.IsFinite(seconds)||Math.Abs(stream.Seconds-seconds)>Math.Max(1d/stream.SampleRate,Math.Abs(seconds)*1.2e-7))
            throw new InvalidDataException("887/41 PCM duration disagrees with the stream.");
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
        if(Package.Version.Version==887){
            int pcm=Integer("RawPCMDataSize");
            Check887(tail.Span,tags.End,size,pcm,duration,info);
        }
        return new(id,Package.Table.ObjectPath(id),channels,rate,dataSize,duration,rawFlags,rawOffset,flags,offset,tags.End+32,tail.Length-32-size,ogg,info);
    }
}
