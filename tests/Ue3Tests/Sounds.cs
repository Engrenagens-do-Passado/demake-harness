using System.Buffers.Binary;
using System.Text;
using helengine.demake.unreal3;
internal static partial class Program {
    static byte[] OggPage(byte flags,int sequence,long granule,byte[] payload) {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        w.Write("OggS"u8);w.Write((byte)0);w.Write(flags);w.Write(granule);w.Write(123u);w.Write(sequence);w.Write(0);w.Write((byte)1);w.Write((byte)payload.Length);w.Write(payload);
        var page=stream.ToArray();uint[] table=new uint[256];
        for(uint i=0;i<256;i++){uint value=i<<24;for(int bit=0;bit<8;bit++)value=(value&0x80000000)!=0?(value<<1)^0x04c11db7:value<<1;table[i]=value;}
        uint crc=0;foreach(byte value in page)crc=(crc<<8)^table[(crc>>24)^value];
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22),crc);return page;
    }
    static byte[] SyntheticOgg(int endSequence=1,int block=0x86,bool brokenContinuation=false) {
        var header=new byte[30];header[0]=1;"vorbis"u8.CopyTo(header.AsSpan(1));header[11]=1;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12),22050);header[28]=(byte)block;header[29]=1;
        return [..OggPage(2,0,0,header),..OggPage(brokenContinuation?(byte)5:(byte)4,endSequence,22050,[1,2,3])];
    }
    static byte[] SoundFixture() {
        string[] names=["Core","Class","SoundNodeWave","Tone","None","NumChannels","SampleRate","Duration","IntProperty","FloatProperty","SampleDataSize"];
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);w.Write(new byte[105]);
        foreach(string name in names){w.Write(name.Length+1);w.Write(Encoding.Latin1.GetBytes(name+"\0"));w.Write(0L);}
        int imports=(int)stream.Position;foreach(int n in new[]{0,0,1,0,0,2,0})w.Write(n);
        int export=(int)stream.Position,start=export+72;
        using var payload=new MemoryStream();using var p=new BinaryWriter(payload);
        void Name(int index){p.Write(index);p.Write(0);}
        void Field(int field,int type,int value){Name(field);Name(type);p.Write(4);p.Write(0);p.Write(value);}
        p.Write(0);Field(5,8,1);Field(6,8,22050);Field(7,9,BitConverter.SingleToInt32Bits(1));Field(10,8,44100);Name(4);
        p.Write(new byte[16]);var ogg=SyntheticOgg();
        foreach(int n in new[]{0,ogg.Length,ogg.Length,start+(int)payload.Position+16})p.Write(n);
        p.Write(ogg);p.Write(new byte[32]);
        foreach(int n in new[]{-1,0,0,3,0,0,0,0,(int)payload.Length,start,0,0,0,0,0,0,0,0})w.Write(n);
        w.Write(payload.ToArray());stream.Position=0;
        foreach(int n in new[]{unchecked((int)PackageVersion.Tag),9<<16|490,start,5})w.Write(n);
        w.Write("None\0"u8);w.Write(0);
        foreach(int n in new[]{names.Length,105,1,export,1,imports,start})w.Write(n);
        stream.Position=69;w.Write(1);return stream.ToArray();
    }
    static void Wave887(byte[] ogg,OggInfo info) {
        const int start=1234;
        var tail=new byte[144+ogg.Length];
        ogg.CopyTo(tail,32);
        for(int i=0;i<9;i++){
            int offset=i*16+(i>1?ogg.Length:0);
            var row=tail.AsSpan(offset,16);
            if(i==1){
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row[4..],ogg.Length);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row[8..],ogg.Length);
            }
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row[12..],start+offset+16);
        }
        void Read(byte[] bytes,int pcm=44100,double seconds=1)=>SoundPackage.Check887(bytes,start,ogg.Length,pcm,seconds,info);
        Read(tail);
        Require(true,"Exact 887/41 descriptors");
        for(int i=0;i<9;i++)for(int q=0;q<4;q++){
            var altered=tail.ToArray();altered[i*16+q*4+(i>1?ogg.Length:0)]^=1;
            Reject(()=>Read(altered),"Mutated 887/41 row "+i+" field "+q);
        }
        Reject(()=>Read(tail[..^1]),"Truncated 887/41");
        Reject(()=>Read(tail,44098),"Wrong raw size");
        Reject(()=>Read(tail,44100,.5),"Wrong raw duration");
    }
    static void Sounds(string root) {
        var ogg=SyntheticOgg();var info=OggVorbis.Read(ogg);
        Wave887(ogg,info);
        CheckLanguageContainer();
        Require(info is {Channels:1,SampleRate:22050,Samples:22050,Pages:2}&&info.Seconds==1,"Ogg stream facts");
        Reject(()=>OggVorbis.Read(SyntheticOgg(2)),"Ogg sequence");
        Reject(()=>OggVorbis.Read(SyntheticOgg(block:0x16)),"Vorbis block sizes");
        Reject(()=>OggVorbis.Read(SyntheticOgg(brokenContinuation:true)),"Ogg continuation flags");
        var bad=ogg.ToArray();bad[^1]^=1;Reject(()=>OggVorbis.Read(bad),"Ogg CRC");
        Reject(()=>OggVorbis.Read(ogg[..^1]),"Truncated Ogg");
        Reject(()=>OggVorbis.Read(ogg[..58]),"Missing Ogg EOS");
        var source=SoundFixture();var package=new SoundPackage("Fixture.upk",source);var wave=package.Read(1);
        Require(wave.Channels==1&&wave.SampleRate==22050&&wave.DeclaredDuration==1&&wave.Ogg.Span.SequenceEqual(ogg)&&wave.TrailingBytes==32,"Sound bulk via shared properties");
        Reject(()=>new SoundPackage("wrong",Change(source,4,10<<16|490)),"Exact audio variant");
        Reject(()=>package.Read(2),"Wrong export ID");
        Reject(()=>new SoundPackage("wrong",Change(source,wave.InlineOffset-16,1)).Read(1),"External PC bulk not inferred");
        Reject(()=>new SoundPackage("wrong",Change(source,wave.InlineOffset-12,int.MaxValue)).Read(1),"PC bulk bounds");
        Reject(()=>new SoundPackage("wrong",Change(source,wave.InlineOffset-8,1)).Read(1),"PC stored size");
        var changed=source.ToArray();changed[wave.InlineOffset+40]^=1;
        Reject(()=>new SoundPackage("wrong",changed).Read(1),"Sound Ogg integrity");
        string directory=Path.Combine(root,"sound");Directory.CreateDirectory(directory);File.WriteAllBytes(Path.Combine(directory,"Fixture.upk"),source);
        Require(Check(0,"som","--raiz",directory,"--arquivo","*.upk","--id","1").Contains("22050Hz"),"Audio query without optional decoder");
        Check(3,"som","--raiz",directory,"--arquivo","absent.upk");
        Check(1,"som","--raiz",directory,"--arquivo","absent.upk","--id","1");
    }
}
