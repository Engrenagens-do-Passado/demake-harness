using System.Buffers.Binary;
using System.Text;

namespace helengine.demake.unreal3;

/// <summary>Serialized FSB4 sample, with zero-based ID and a zero-copy encoded payload.
/// Duration is declared sample frames / default frequency, not a measured playback clock.</summary>
public sealed record Fsb4Sample(int Id,string Name,int HeaderOffset,int HeaderBytes,
    uint SampleFrames,int DataOffset,int DataBytes,uint LoopStart,uint LoopEnd,uint Mode,
    int DefaultFrequency,ushort Channels,ReadOnlyMemory<byte> ExtraHeader,ReadOnlyMemory<byte> Encoded) {
    public double DeclaredSeconds=>(double)SampleFrames/DefaultFrequency;
}

/// <summary>Little-endian FSB4 with full sample headers. No decoder, native library or mixer dependency.</summary>
public sealed record Fsb4Bank(uint Version,uint Mode,ReadOnlyMemory<byte> Hash,ReadOnlyMemory<byte> HeaderFields,IReadOnlyList<Fsb4Sample> Samples,ReadOnlyMemory<byte> HeaderPadding,
    int DataOffset,int DataBytes) {
    public static Fsb4Bank Read(ReadOnlyMemory<byte> input) {
        var s=input.Span;
        if(s.Length<48||!s[..4].SequenceEqual("FSB4"u8))throw new InvalidDataException("Expected complete FSB4 header.");
        uint U(int at)=>BinaryPrimitives.ReadUInt32LittleEndian(input.Span[at..]);
        uint count=U(4),headers=U(8),data=U(12),version=U(16),mode=U(20);
        if(version!=0x40000||mode is not (0 or 0x20 or 0x40))
            throw new InvalidDataException("Unsupported FSB4 version or header mode (basic headers are not inferred).");
        if(count==0||count>1000000||headers>int.MaxValue||data>int.MaxValue||
            headers<count*80UL||48UL+headers+data!=(ulong)s.Length)
            throw new InvalidDataException("Invalid FSB4 count or declared extents.");
        int headerEnd=48+(int)headers,at=48,payload=headerEnd;
        var samples=new List<Fsb4Sample>((int)count);
        for(int id=0;id<count;id++) {
            if(at>headerEnd-80)throw new InvalidDataException("FSB4 sample header outside declared header table.");
            ushort size=BinaryPrimitives.ReadUInt16LittleEndian(s[at..]);
            if(size<80||size>headerEnd-at)throw new InvalidDataException("Invalid FSB4 sample header length.");
            uint frames=U(at+32),bytes=U(at+36),loopStart=U(at+40),loopEnd=U(at+44),sampleMode=U(at+48);
            int rate=BinaryPrimitives.ReadInt32LittleEndian(s[(at+52)..]);
            ushort channels=BinaryPrimitives.ReadUInt16LittleEndian(s[(at+62)..]);
            if(bytes>int.MaxValue||bytes>(uint)(s.Length-payload)||rate<=0||channels==0)
                throw new InvalidDataException("Invalid FSB4 sample payload or audio metadata.");
            var name=s.Slice(at+2,30);int zero=name.IndexOf((byte)0);
            string text=Encoding.Latin1.GetString(zero<0?name:name[..zero]);
            samples.Add(new(id,text,at,size,frames,payload,(int)bytes,loopStart,loopEnd,sampleMode,rate,channels,
                input.Slice(at+80,size-80),input.Slice(payload,(int)bytes)));
            at+=size;payload+=(int)bytes;
        }
        int padding=headerEnd-at;
        if(payload!=s.Length)throw new InvalidDataException("Unaccounted FSB4 payload bytes.");
        if(padding!=0&&(mode!=0x20||padding>=32||headerEnd%32!=0||s.Slice(at,padding).IndexOfAnyExcept((byte)0)>=0))
            throw new InvalidDataException("Unsupported FSB4 header padding.");
        return new(version,mode,input.Slice(32,16),input.Slice(24,24),samples.AsReadOnly(),input.Slice(at,padding),headerEnd,(int)data);
    }
}

public sealed record FevBankDeclaration(int Id,uint Field1,uint Field2,string Name,int Offset);
public sealed record FevCategory(int Id,int? Parent,string Name,float Scalar,uint Field1,uint Field2,uint Field3,int Offset);

/// <summary>Bounded FEV1 preamble and category tree. Event data stays opaque: no event/sample association is inferred.</summary>
public sealed record FevPreamble(uint Version,uint? Field1,uint? Field2,string Project,
    IReadOnlyList<FevBankDeclaration> Banks,IReadOnlyList<FevCategory> Categories,int EventGroupCount,
    int EventDataOffset,ReadOnlyMemory<byte> OpaqueEventData) {
    public static FevPreamble Read(ReadOnlyMemory<byte> input) {
        var r=new FmodCursor(input);
        if(!r.Take(4).Span.SequenceEqual("FEV1"u8))throw new InvalidDataException("Expected FEV1.");
        uint version=r.U32();
        if(version is not (0x2c0000 or 0x3a0000 or 0x3e0000))throw new InvalidDataException("Unsupported FEV1 revision.");
        uint? field1=null,field2=null;
        if(version!=0x2c0000){field1=r.U32();field2=r.U32();}
        string project=r.Text();int count=r.Count();
        var banks=new List<FevBankDeclaration>(count);
        for(int i=0;i<count;i++) {
            int at=r.Position;uint fieldA=r.U32(),fieldB=r.U32();string name=r.Text();
            banks.Add(new(i,fieldA,fieldB,name,at));
        }
        var categories=new List<FevCategory>();
        void Category(int? parent,int depth) {
            if(depth>64||categories.Count>=100000)throw new InvalidDataException("FEV category tree limit exceeded.");
            int at=r.Position;string name=r.Text();float scalar=BitConverter.Int32BitsToSingle((int)r.U32());
            if(!float.IsFinite(scalar))throw new InvalidDataException("Nonfinite FEV category scalar.");
            uint a=r.U32(),b=r.U32(),c=r.U32();int children=r.Count(),id=categories.Count;
            categories.Add(new(id,parent,name,scalar,a,b,c,at));
            for(int i=0;i<children;i++)Category(id,depth+1);
        }
        Category(null,0);
        int groups=r.Count();
        return new(version,field1,field2,project,banks.AsReadOnly(),categories.AsReadOnly(),groups,
            r.Position,input[r.Position..]);
    }
}

/// <summary>Exact length-delimited embedded Designer data in a verified 576/21 RFMODSound native tail.
/// Names, ordinals and remaining native bytes are retained; they do not select an event or a sample.</summary>
public sealed record FmodEmbeddedDesigner(uint Field1,uint Field2,uint Field3,IReadOnlyList<string> Names,
    int DeclaredBulkOffset,int BulkOffset,int BulkBytes,int FevOffset,ReadOnlyMemory<byte> Fev,
    FevPreamble Preamble,IReadOnlyList<FmodEmbeddedBank> Banks,ReadOnlyMemory<byte> RemainingNative) {
    public static FmodEmbeddedDesigner ReadNative(PackageVersion version,ReadOnlyMemory<byte> native) {
        if(version is not {Version:576,Licensee:21,BigEndian:false})throw new InvalidDataException("Unsupported RFMODSound native variant.");
        var r=new FmodCursor(native);
        uint a=r.U32(),b=r.U32(),c=r.U32();
        if(a is not (0x313c or 0x34)||b!=0||c!=15)throw new InvalidDataException("Unsupported RFMODSound native preamble.");
        uint fieldCount=r.U32();int count=r.Count();
        if(fieldCount!=(uint)count)throw new InvalidDataException("RFMODSound name counts disagree.");
        var names=new List<string>(count);for(int i=0;i<count;i++)names.Add(r.Text());
        uint flags=r.U32();int elements=r.Positive(),stored=r.Positive(),declared=r.I32();
        if(flags!=0||elements!=stored)throw new InvalidDataException("Unsupported RFMODSound bulk storage.");
        int bulkOffset=r.Position;var bulk=r.Take(stored);var body=new FmodCursor(bulk);
        int fevBytes=body.Positive(),fevOffset=bulkOffset+body.Position;var fev=body.Take(fevBytes);
        var preamble=FevPreamble.Read(fev);
        var banks=new List<FmodEmbeddedBank>();
        while(true) {
            if(body.U32()!=0x12341234)throw new InvalidDataException("RFMODSound bank delimiter mismatch.");
            if(body.Position==stored)break;
            int bytes=body.Positive(),offset=bulkOffset+body.Position;var encoded=body.Take(bytes);
            banks.Add(new(banks.Count,offset,encoded,Fsb4Bank.Read(encoded)));
        }
        return new(a,b,c,names.AsReadOnly(),declared,bulkOffset,stored,fevOffset,fev,preamble,
            banks.AsReadOnly(),native[r.Position..]);
    }
}

public sealed record FmodEmbeddedBank(int Id,int Offset,ReadOnlyMemory<byte> Bytes,Fsb4Bank Bank);

internal sealed class FmodCursor(ReadOnlyMemory<byte> data) {
    public int Position {get;private set;}
    public ReadOnlyMemory<byte> Take(int bytes) {
        if(bytes<0||bytes>data.Length-Position)throw new InvalidDataException("FMOD serialized extent exceeds input.");
        var result=data.Slice(Position,bytes);Position+=bytes;return result;
    }
    public uint U32()=>BinaryPrimitives.ReadUInt32LittleEndian(Take(4).Span);
    public int I32()=>unchecked((int)U32());
    public int Count() {
        int n=I32();if(n<0||n>100000)throw new InvalidDataException("FMOD serialized count outside bounds.");return n;
    }
    public int Positive() {int n=I32();if(n<=0)throw new InvalidDataException("Expected positive FMOD length.");return n;}
    public string Text() {
        int bytes=Positive();if(bytes>1048576)throw new InvalidDataException("FMOD text exceeds bounds.");
        var value=Take(bytes).Span;
        if(value[^1]!=0||value[..^1].Contains((byte)0))throw new InvalidDataException("FMOD text must have one final null.");
        return Encoding.Latin1.GetString(value[..^1]);
    }
}
