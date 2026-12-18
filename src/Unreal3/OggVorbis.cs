using System.Buffers.Binary;
namespace helengine.demake.unreal3;

public sealed record OggInfo(int Channels,int SampleRate,long Samples,int Pages,uint Serial) {
    public double Seconds=>Samples/(double)SampleRate;
}

/// <summary>Validate one complete Ogg/Vorbis logical stream. Does not decode compressed samples.</summary>
public static class OggVorbis {
    static uint Crc(ReadOnlySpan<byte> page) {
        uint crc=0;
        for(int i=0;i<page.Length;i++){
            crc^=(uint)(i is >=22 and <=25?0:page[i])<<24;
            for(int b=0;b<8;b++)crc=(crc&0x80000000)!=0?(crc<<1)^0x04c11db7:crc<<1;
        }
        return crc;
    }
    public static OggInfo Read(ReadOnlySpan<byte> data) {
        int position=0,pages=0,channels=0,rate=0;uint serial=0;long samples=-1;bool ended=false,continued=false;
        while(position<data.Length) {
            var page=data[position..];
            if(ended||page.Length<27||!page[..4].SequenceEqual("OggS"u8)||page[4]!=0||(page[5]&~7)!=0)throw new InvalidDataException("Invalid Ogg page header.");
            int segments=page[26];if(page.Length<27+segments)throw new InvalidDataException("Truncated Ogg lacing table.");
            if(((page[5]&1)!=0)!=continued)throw new InvalidDataException("Broken Ogg packet continuation.");
            int bytes=0;for(int i=0;i<segments;i++)bytes+=page[27+i];
            int total=27+segments+bytes;
            if(total>page.Length||BinaryPrimitives.ReadUInt32LittleEndian(page[22..])!=Crc(page[..total]))throw new InvalidDataException("Truncated Ogg page or checksum mismatch.");
            uint current=BinaryPrimitives.ReadUInt32LittleEndian(page[14..]),sequence=BinaryPrimitives.ReadUInt32LittleEndian(page[18..]);
            if(sequence!=pages||pages>0&&current!=serial)throw new InvalidDataException("Discontinuous or multiplexed Ogg stream.");
            if(pages==0) {
                if((page[5]&3)!=2||segments<1||page[27]!=30||bytes<30)throw new InvalidDataException("Missing Vorbis identification packet.");
                var first=page.Slice(27+segments,30);
                if(first[0]!=1||!first.Slice(1,6).SequenceEqual("vorbis"u8)||BinaryPrimitives.ReadInt32LittleEndian(first[7..])!=0||first[29]!=1)throw new InvalidDataException("Unsupported Ogg codec or Vorbis version.");
                int small=first[28]&15,large=first[28]>>4;
                if(small<6||large>13||large<small)throw new InvalidDataException("Invalid Vorbis block sizes.");
                channels=first[11];rate=BinaryPrimitives.ReadInt32LittleEndian(first[12..]);
                if(channels is <1 or >8||rate is <8000 or >384000)throw new InvalidDataException("Invalid Vorbis channel count or rate.");
                serial=current;
            } else if((page[5]&2)!=0)throw new InvalidDataException("Repeated Ogg BOS.");
            if(segments>0)continued=page[26+segments]==255;
            if((page[5]&4)!=0){if(continued)throw new InvalidDataException("Incomplete final Ogg packet.");samples=BinaryPrimitives.ReadInt64LittleEndian(page[6..]);ended=true;}
            position+=total;pages++;
        }
        if(!ended||samples<=0||pages<2)throw new InvalidDataException("Incomplete or empty Vorbis stream.");
        return new(channels,rate,samples,pages,serial);
    }
}
