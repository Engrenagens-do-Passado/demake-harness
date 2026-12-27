using System.Buffers.Binary;
using System.Text;
namespace helengine.demake.unreal3;

/// <summary>A checked native chunk. Offsets address the complete supplied bank; no codec is decoded.</summary>
public sealed record WwiseChunk(string Tag,int HeaderOffset,ReadOnlyMemory<byte> Data);
public sealed record WwiseMedia(uint Id,uint RelativeOffset,uint DeclaredBytes,ReadOnlyMemory<byte> Data);
public sealed record WwiseHircObject(byte Type,uint Id,int HeaderOffset,ReadOnlyMemory<byte> Body);
public sealed record WwiseBank(uint Version,uint Id,ReadOnlyMemory<byte> Header,IReadOnlyList<WwiseChunk> Chunks,
    IReadOnlyList<WwiseMedia> Media,IReadOnlyList<WwiseHircObject> Objects);

/// <summary>Confirmed little-endian BKHD62/65 containers. HIRC object bodies remain opaque until a layout-specific reader accepts them.</summary>
public static class WwiseBankReader {
    static uint U32(ReadOnlySpan<byte> bytes,int at)=>BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);
    public static WwiseBank Read(ReadOnlyMemory<byte> source){
        var data=source.Span;if(data.Length<28||!data[..4].SequenceEqual("BKHD"u8))throw new InvalidDataException("Expected native BKHD bank.");
        uint version=U32(data,8);if(version is not (62 or 65))throw new NotSupportedException("Unverified Wwise bank revision "+version+"; supported62/65LE only.");
        uint headerBytes=U32(data,4);
        if((version==62&&headerBytes is not (20 or 24 or 28))||(version==65&&headerBytes is not (24 or 28)))throw new NotSupportedException("Unverified BKHD header extent for revision "+version);
        var chunks=new List<WwiseChunk>();int at=0;
        while(at<data.Length){
            if(data.Length-at<8)throw new InvalidDataException("Truncated Wwise chunk header.");
            var tag=data.Slice(at,4);foreach(byte c in tag)if(c<32||c>126)throw new InvalidDataException("Non-ASCII Wwise chunk tag.");
            uint length=U32(data,at+4);if(length>int.MaxValue||length>data.Length-at-8)throw new InvalidDataException("Wwise chunk exceeds source.");
            chunks.Add(new(Encoding.ASCII.GetString(tag),at,source.Slice(at+8,(int)length)));at=checked(at+8+(int)length);
        }
        WwiseChunk? Single(string tag){var selected=chunks.Where(c=>c.Tag==tag).ToArray();if(selected.Length>1)throw new InvalidDataException("Ambiguous duplicate chunk "+tag);return selected.SingleOrDefault();}
        var header=Single("BKHD")??throw new InvalidDataException("Missing BKHD");if(header.HeaderOffset!=0)throw new InvalidDataException("BKHD must be first.");
        var media=new List<WwiseMedia>();var index=Single("DIDX");var payload=Single("DATA");
        if(index!=null){
            if(payload==null||index.Data.Length%12!=0)throw new InvalidDataException("DIDX requires complete12-byte entries and DATA.");
            var ids=new HashSet<uint>();for(int p=0;p<index.Data.Length;p+=12){var row=index.Data.Span;uint id=U32(row,p),offset=U32(row,p+4),length=U32(row,p+8);
                if(!ids.Add(id)||offset>payload.Data.Length||length>payload.Data.Length-offset)throw new InvalidDataException("Duplicate media ID or invalid DIDX extent.");
                media.Add(new(id,offset,length,payload.Data.Slice((int)offset,(int)length)));
            }
        }
        var objects=new List<WwiseHircObject>();var hirc=Single("HIRC");
        if(hirc!=null){
            var bytes=hirc.Data.Span;if(bytes.Length<4)throw new InvalidDataException("Truncated HIRC count.");uint count=U32(bytes,0);int p=4;
            if(count>(bytes.Length-4)/9)throw new InvalidDataException("Impossible HIRC object count.");var ids=new HashSet<uint>();
            for(uint i=0;i<count;i++){
                if(bytes.Length-p<9)throw new InvalidDataException("Truncated HIRC object.");byte type=bytes[p];uint length=U32(bytes,p+1);
                if(length<4||length>bytes.Length-p-5)throw new InvalidDataException("Invalid HIRC object extent.");uint id=U32(bytes,p+5);
                if(!ids.Add(id))throw new InvalidDataException("Duplicate HIRC object ID.");objects.Add(new(type,id,hirc.HeaderOffset+8+p,hirc.Data.Slice(p+9,(int)length-4)));p=checked(p+5+(int)length);
            }
            if(p!=bytes.Length)throw new InvalidDataException("Unconsumed HIRC object bytes.");
        }
        return new(version,U32(header.Data.Span,4),header.Data,chunks.AsReadOnly(),media.AsReadOnly(),objects.AsReadOnly());
    }
}
