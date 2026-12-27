using System.Buffers.Binary;
namespace helengine.demake.unreal3;

public enum WwisePackageEntryKind { Bank, Stream }
public sealed record WwisePackageEntry(WwisePackageEntryKind Kind,uint Id,uint BlockSize,uint DeclaredBytes,uint BlockOffset,uint LanguageId,long Offset,ReadOnlyMemory<byte> Data);
public sealed record WwisePackage(uint Version,ReadOnlyMemory<byte> LanguageMap,IReadOnlyList<WwisePackageEntry> Entries,ReadOnlyMemory<byte> ExternalTable);

/// <summary>AKPK1 little-endian indexed20-byte bank/stream entries. Unknown external-ID tables are preserved, not interpreted.</summary>
public static class WwisePackageReader {
    static uint U32(ReadOnlySpan<byte> bytes,int at)=>BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);
    public static WwisePackage Read(ReadOnlyMemory<byte> source){
        var data=source.Span;if(data.Length<28||!data[..4].SequenceEqual("AKPK"u8))throw new InvalidDataException("Expected native AKPK package.");
        uint header=U32(data,4),version=U32(data,8);if(version!=1)throw new NotSupportedException("Unverified AKPK revision "+version);
        uint language=U32(data,12),banks=U32(data,16),streams=U32(data,20),external=U32(data,24);
        if(header>data.Length-8||28UL+language+banks+streams+external!=8UL+header)throw new InvalidDataException("AKPK section sizes do not bound the header.");
        if(language>int.MaxValue||banks>int.MaxValue||streams>int.MaxValue||external>int.MaxValue)throw new InvalidDataException("Oversized AKPK table.");
        int at=28;var languageMap=source.Slice(at,(int)language);at+=(int)language;
        var entries=new List<WwisePackageEntry>();
        void Table(WwisePackageEntryKind kind,int length){
            var table=source.Slice(at,length);if(length<4)throw new InvalidDataException("Missing AKPK table count.");uint count=U32(table.Span,0);
            if(4UL+20UL*count!=(ulong)length)throw new NotSupportedException("Unverified AKPK entry extent for "+kind);
            var ids=new HashSet<(uint,uint)>();for(int i=0;i<count;i++){
                int p=4+i*20;var row=table.Span;uint id=U32(row,p),block=U32(row,p+4),size=U32(row,p+8),offset=U32(row,p+12),lang=U32(row,p+16);
                long absolute=(long)block*offset;if(block==0||absolute<8L+header||absolute>source.Length||size>source.Length-absolute||!ids.Add((id,lang)))throw new InvalidDataException("Invalid or ambiguous AKPK entry.");
                entries.Add(new(kind,id,block,size,offset,lang,absolute,source.Slice((int)absolute,(int)size)));
            }
            at+=length;
        }
        Table(WwisePackageEntryKind.Bank,(int)banks);Table(WwisePackageEntryKind.Stream,(int)streams);var externalTable=source.Slice(at,(int)external);
        if(externalTable.Length<4)throw new InvalidDataException("Missing external table count.");
        if(U32(externalTable.Span,0)==0&&externalTable.Length!=4)throw new InvalidDataException("Unexpected empty external table bytes.");
        return new(version,languageMap,entries.AsReadOnly(),externalTable);
    }
}
