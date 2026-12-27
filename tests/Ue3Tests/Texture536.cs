using System.Buffers.Binary;
using System.Text;
using helengine.demake.unreal3;
internal static partial class Program {
    static readonly byte[] Red=[0,248,0,0,0,0,0,0];
    static byte[] LiteralBlock536(byte[] data) {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        using var packed=new MemoryStream();using(var p=new BinaryWriter(packed,Encoding.UTF8,true)) {
            if(data.Length<=238)p.Write((byte)(17+data.Length));
            else {p.Write((byte)0);int run=data.Length-18;while(run>255){p.Write((byte)0);run-=255;}p.Write((byte)run);}
            p.Write(data);p.Write(new byte[]{17,0,0});
        }
        w.Write(PackageVersion.Tag);foreach(int n in new[]{131072,(int)packed.Length,data.Length,(int)packed.Length,data.Length})w.Write(n);w.Write(packed.ToArray());return stream.ToArray();
    }
    static byte[] TextureFixture536(int version=536,int licensee=43,int inlineFlags=0,bool strippedArt=false) {
        string[] names=["Core","Class","Texture2D","SyntheticPanel","None","Format","ByteProperty","PF_DXT1","SRGB","BoolProperty"];
        using var payload=new MemoryStream();using(var w=new BinaryWriter(payload,Encoding.UTF8,true)) {
            void Name(int i){w.Write(i);w.Write(0);}
            w.Write(0);Name(5);Name(6);w.Write(8);w.Write(0);Name(7);
            Name(8);Name(9);w.Write(0);w.Write(0);w.Write(1);Name(4);
            foreach(int n in new[]{strippedArt?32:0,0,strippedArt?-1:0,strippedArt?-1:0,3})w.Write(n);
            foreach(int n in new[]{33,0,-1,-1,16,16})w.Write(n);
            foreach(int n in new[]{1,32,32,9000,8,8})w.Write(n);
            byte[] stored=inlineFlags==16?LiteralBlock536(Red):Red;
            foreach(int n in new[]{inlineFlags,8,stored.Length,0})w.Write(n);w.Write(stored);w.Write(4);w.Write(4);w.Write(new byte[16]);
        }
        int start=version==490?105:109;
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);writer.Write(new byte[start]);
        foreach(string name in names){writer.Write(name.Length+1);writer.Write(Encoding.Latin1.GetBytes(name+"\0"));writer.Write(0L);}
        int imports=(int)stream.Position;foreach(int n in new[]{0,0,1,0,0,2,0})writer.Write(n);
        int exports=(int)stream.Position;foreach(int n in new[]{-1,0,0,3,0,0,0,0,(int)payload.Length,exports+72})writer.Write(n);writer.Write(new byte[32]);writer.Write(payload.ToArray());
        stream.Position=0;writer.Write(PackageVersion.Tag);writer.Write((licensee<<16)|version);writer.Write(exports+72);writer.Write(5);writer.Write("None\0"u8);writer.Write(0);
        foreach(int n in new[]{names.Length,start,1,exports,1,imports,exports+72})writer.Write(n);stream.Position=69;writer.Write(1);
        return stream.ToArray();
    }
    static byte[] CompressedTexture536(byte[] source) {
        var h=PackageLayouts.Default.Require(source).ReadHeader(source);int dir=h.SummaryOffset+64+12*h.Generations,start=h.TableStart;
        byte[] block=LiteralBlock536(source[start..]);using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        w.Write(source,0,dir-8);w.Write(2);w.Write(1);w.Write(start);w.Write(source.Length-start);w.Write(start+16);w.Write(block.Length);w.Write(source,dir,start-dir);w.Write(block);return stream.ToArray();
    }
    static void Texture536() {
        foreach(var variant in new[]{(Version:490,Licensee:9),(Version:490,Licensee:10),(Version:536,Licensee:43)})
        foreach(bool packedPackage in new[]{false,true})
        foreach(bool packedMip in new[]{false,true})
        foreach(bool strippedArt in new[]{false,true}) {
            byte[] bytes=TextureFixture536(variant.Version,variant.Licensee,packedMip?16:0,strippedArt);if(packedPackage)bytes=CompressedTexture536(bytes);
            var texture=new TexturePackage("Fixture.upk",bytes);var info=texture.Read(1);
            var properties=new PropertyPackage("Fixture.upk",bytes);
            var reused=new TexturePackage(properties);
            Require(ReferenceEquals(reused.Table,properties.Table)&&reused.Version==properties.Version,"Share verified source tables and version");
            Require(reused.Read(1).Mips.SequenceEqual(info.Mips)&&reused.Decode(1,2).SequenceEqual(texture.Decode(1,2)),"Reusing the verified source changed levels or pixels");
            Reject(()=>reused.Decode(1,1),"reused package with missing external range");
            Require(info.Format=="PF_DXT1"&&info.Mips.Length==3&&info.TrailingBytes==16,"Format/mip descriptors");
            Require(info.Mips[0].Stripped&&info.Mips[1].External&&!info.Mips[2].External,"Stripped/external/inline");
            Require(info.LargestAvailable().Index==1,"Largest available excludes stripped");
            byte[] rgba=texture.Decode(1,2);Require(rgba.Length==64&&Enumerable.Range(0,16).All(i=>rgba[4*i]==255&&rgba[4*i+1]==0&&rgba[4*i+2]==0&&rgba[4*i+3]==255),"Shared DXT1 decoder");
            Require(texture.Decode(1,1,Enumerable.Range(0,4).SelectMany(_=>Red).ToArray()).Length==256,"Explicit external range");
            Reject(()=>texture.Decode(1,0),"stripped mip");Reject(()=>texture.Decode(1,1),"missing external range");Reject(()=>texture.Decode(1,2,Red),"unexpected external input");
            Reject(()=>texture.Decode(1,8),"bad mip index");
        }
        Reject(()=>new TexturePackage("wrong",TextureFixture536(536,44)),"nearby licensee");
        Reject(()=>new TexturePackage("wrong",TextureFixture536(535,43)),"nearby version");
        var bigEndian=new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(bigEndian,PackageVersion.Tag);
        BinaryPrimitives.WriteInt32BigEndian(bigEndian.AsSpan(4),(43<<16)|536);
        Reject(()=>new TexturePackage("wrong",bigEndian),"unverified big-endian layout");
        var shortSource=TextureFixture536();Array.Resize(ref shortSource,shortSource.Length-1);Reject(()=>new TexturePackage("short",shortSource),"truncated export");
        Reject(()=>TexturePixels.Rgba("PF_Unknown",4,4,Red),"unimplemented pixel format");
    }
}
