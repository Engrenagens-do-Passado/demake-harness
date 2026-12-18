using System.Buffers.Binary;
using System.Text;
using helengine.demake.unreal3;
internal static partial class Program {
    static byte[] TextureLateFixture(int version,int licensee,bool external) {
        string[] names=["Core","Class","Texture2D","Surface","None","Format","ByteProperty","PF_A8R8G8B8","TextureFileCacheName","NameProperty","FixtureBulk","bSRGB","BoolProperty","EPixelFormat"];
        const int header=129;
        using var file=new MemoryStream();using var w=new BinaryWriter(file);
        w.Write(new byte[header]);foreach(string name in names){w.Write(name.Length+1);w.Write(Encoding.Latin1.GetBytes(name+"\0"));w.Write(0L);}
        int imports=(int)file.Position;foreach(int n in new[]{0,0,1,0,0,2,0})w.Write(n);
        int export=(int)file.Position,start=export+68;
        using var payload=new MemoryStream();using var p=new BinaryWriter(payload);
        void Name(int index){p.Write(index);p.Write(0);}
        void Tag(int name,int type,int bytes){Name(name);Name(type);p.Write(bytes);p.Write(0);}
        p.Write(0);Tag(5,6,8);Name(13);Name(7);
        Tag(8,9,8);Name(10);Tag(11,12,0);p.Write((byte)1);Name(4);
        foreach(int n in new[]{0,0,0,0,1,external?1:0,4,4})p.Write(n);
        p.Write(external?7:start+(int)payload.Position+4);
        if(!external)p.Write(new byte[]{30,20,10,40});
        p.Write(1);p.Write(1);p.Write(new byte[16]);
        foreach(int n in new[]{-1,0,0,3,0,0,0,0,(int)payload.Length,start})w.Write(n);w.Write(new byte[28]);w.Write(payload.ToArray());
        file.Position=0;foreach(int n in new[]{unchecked((int)PackageVersion.Tag),licensee<<16|version,start,5})w.Write(n);
        w.Write("None\0"u8);w.Write(0);foreach(int n in new[]{names.Length,header,1,export,1,imports,start})w.Write(n);
        file.Position=85;foreach(int n in new[]{1,1,names.Length,0})w.Write(n);
        return file.ToArray();
    }
    static void TextureThree(string root) {
        byte[] input=TextureLateFixture(740,26,false);
        var p=new PropertyPackage("Empty.pkg",input);
        var e=p.Table.Exports[0];
        int at=p.ReadTagged(1,4).End;
        int dir=BinaryPrimitives.ReadInt32LittleEndian(input.AsSpan(37));
        var noNative=Change(input,dir+32,at-e.Offset);
        Reject(()=>new TexturePackage("Empty.pkg",noNative).Read(1),"Properties without a native directory");
        var zero=Change(input,dir+32,at-e.Offset+40);
        zero.AsSpan(at,40).Clear();
        var unavailable=new TexturePackage("Zero.pkg",zero).Read(1);
        Require(unavailable.Mips.Length==0 && unavailable.TrailingBytes==20,"Empty observed directory with retained trailer");
        Reject(()=>unavailable.LargestAvailable(),"Empty directory is never converted");
        Reject(()=>new TexturePackage("Bad.pkg",Change(zero,at+36,1)).Read(1),"Unknown empty mip trailer");
        var opaque=Change(zero,at+20,123);
        Reject(()=>new TexturePackage("Bad.pkg",opaque).Read(1),"Unverified nonzero trailer");
        opaque=Change(opaque,at+12,at+16);
        var emptyOpaque=new TexturePackage("Opaque.pkg",opaque).Read(1);
        Require(emptyOpaque.Mips.Length==0 && emptyOpaque.TrailingBytes==20,"Keep opaque bytes without guessing an image");
        Reject(()=>emptyOpaque.LargestAvailable(),"No data in verified empty terrain texture");
        Reject(()=>new TexturePackage("Bad.pkg",Change(opaque,at+36,123)).Read(1),"Nonempty trailing array");
        var extended=TextureLateFixture(887,41,false);
        Array.Resize(ref extended,at+68);
        extended=Change(extended,dir+32,at-e.Offset+68);
        extended.AsSpan(at,68).Clear();
        extended=Change(extended,at+12,at+16);
        extended=Change(extended,at+60,extended.Length-4);
        var noImage=new TexturePackage("Empty887.pkg",extended).Read(1);
        Require(noImage.Mips.Length==0 && noImage.TrailingBytes==48,"Empty 887 directory with retained trailer");
        Reject(()=>noImage.LargestAvailable(),"No synthetic pixels for zero mips");
        Reject(()=>new TexturePackage("Other.pkg",Change(extended,4,30<<16|801)).Read(1),"Version-specific trailer");
        foreach(int offset in new[]{20,56,60,64})
            Reject(()=>new TexturePackage("Corrupt.pkg",Change(extended,at+offset,1)).Read(1),"Unknown 887 trailer");
        var folder=Directory.CreateDirectory(Path.Combine(root,"tables-only")).FullName;
        var tableOnly=ExtendedPackage(631,19,false);
        File.WriteAllBytes(Path.Combine(folder,"Tables.pkg"),tableOnly);
        Check(2,"textura","--raiz",folder,"--arquivo","Tables.pkg");
        Check(3,"textura","--raiz",folder,"--arquivo","Tables.pkg","--nome","absent");
        foreach(var pair in new[]{(740,26),(801,30),(887,41)})foreach(bool external in new[]{false,true}) {
            var bytes=TextureLateFixture(pair.Item1,pair.Item2,external);
            var package=new TexturePackage("Fixture.upk",bytes);var properties=new PropertyPackage("Fixture.upk",bytes).ReadTagged(1,4);
            Require(properties.Items[0].EnumType.Text=="EPixelFormat"&&properties.Items[2].RawValue.Length==1,"Later enum name and one-byte boolean");
            var info=package.Read(1);
            Require(info.TextureCacheName=="FixtureBulk"&&info.Mips.Single().External==external&&info.TrailingBytes==16,"Shared native source-art and mip layout");
            var rgba=external?package.Decode(1,0,new byte[]{30,20,10,40}):package.Decode(1,0);
            Require(rgba.SequenceEqual(new byte[]{10,20,30,40}),"Exact later RGBA decoding");
            Reject(()=>new TexturePackage("wrong",Change(bytes,4,(pair.Item2+1)<<16|pair.Item1)),"Adjacent later licensee");
            Reject(()=>new TexturePackage("wrong",Change(bytes,4,pair.Item2<<16|(pair.Item1+1))),"Adjacent later version");
            var invalidEnum=Change(bytes,properties.Items[0].Offset+24,4);
            Reject(()=>new TexturePackage("bad",invalidEnum).Read(1),"No guessed pixel-format enumeration");
            var invalidBool=bytes.ToArray();invalidBool[properties.Items[2].ValueOffset]=2;
            Reject(()=>new TexturePackage("bad",invalidBool).Read(1),"No invalid boolean coercion");
            Reject(()=>new TexturePackage("short",bytes[..^1]),"Truncated later object");
            if(external) {
                Reject(()=>package.Decode(1,0),"External mip requires explicit bytes");
                string directory=Path.Combine(root,$"late-{pair.Item1}");Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory,"Fixture.upk"),bytes);File.WriteAllBytes(Path.Combine(directory,"FixtureBulk.tfc"),[..new byte[7],30,20,10,40]);
                Require(Check(0,"textura","--raiz",directory,"--arquivo","Fixture.upk","--externos","*.tfc").Contains("1x1"),"Later external cache resolution");
                Check(2,"textura","--raiz",directory,"--arquivo","Fixture.upk","--externos","*.absent");
            }
        }
    }
}
