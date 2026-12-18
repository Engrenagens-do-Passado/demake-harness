using System.Text;
using helengine.demake.unreal3;

internal static partial class Program {
    sealed record TextureFixture727(byte[] Raw,int MipCount,int EnumOffset,int BooleanOffset,int Body);

    // Fully synthetic package, written from the serialized fields rather than copying game bytes.
    static TextureFixture727 Texture727(bool classic=false,bool external=false,bool packed=false,bool empty=false,
        bool oldTail=false,bool missingEnum=false,bool oldBoolean=false,bool duplicate=false) {
        string[] names=["Core","Class","Texture2D","SampleTex","None","Format","ByteProperty","EPixelFormat",
            "PF_DXT1","TextureFileCacheName","NameProperty","WorldCache","SRGB","BoolProperty"];
        byte[] folder=Encoding.Latin1.GetBytes("Probe\0");int s=(classic?20:24)+folder.Length,start=s+(classic?80:96);
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);w.Write(new byte[start]);
        foreach(string name in names){byte[] value=Encoding.Latin1.GetBytes(name+"\0");w.Write(value.Length);w.Write(value);w.Write(0L);}
        int imports=(int)stream.Position;foreach(int n in new[]{0,0,1,0,0,2,0})w.Write(n);
        int exports=(int)stream.Position,body=exports+(classic?72:48);w.Write(new byte[body-exports]);
        void Name(int id){w.Write(id);w.Write(0);}
        void Tag(int field,int type,int size){Name(field);Name(type);w.Write(size);w.Write(0);}
        w.Write(0);Tag(5,6,8);int enumeration=(int)stream.Position;
        if(!classic && !missingEnum)Name(7);Name(8);
        if(duplicate){Tag(5,6,8);if(!classic)Name(7);Name(8);}
        Tag(9,10,8);Name(11);Tag(12,13,0);int boolean=(int)stream.Position;
        if(classic || oldBoolean)w.Write(0);else w.Write((byte)0);
        Name(4);if(classic || oldTail)w.Write(new byte[16]);int mipCount=(int)stream.Position;w.Write(empty?0:1);
        if(!empty) {
            byte[] pixels=[0,248,224,7,0,0,0,0];
            byte[] storage=pixels;
            if(packed){using var b=new MemoryStream();using var bw=new BinaryWriter(b);byte[] literal=[25,..pixels,17,0,0];
                bw.Write(PackageVersion.Tag);foreach(int n in new[]{131072,literal.Length,8,literal.Length,8})bw.Write(n);bw.Write(literal);storage=b.ToArray();}
            w.Write((external?1:0)|(packed?16:0));w.Write(8);w.Write(storage.Length);w.Write(external?123456:(int)stream.Position+4);
            if(!external)w.Write(storage);w.Write(4);w.Write(4);
        }
        int bytes=(int)stream.Position-body;
        stream.Position=exports;foreach(int n in new[]{-1,0,0,3,0,0,0,0,bytes,body,classic?0:1,0})w.Write(n);
        stream.Position=0;w.Write(PackageVersion.Tag);w.Write(classic?(9<<16|490):(75<<16|727));w.Write(classic?body:start);
        if(!classic)w.Write(body);w.Write(folder.Length);w.Write(folder);w.Write(0);
        foreach(int n in new[]{names.Length,start,1,exports,1,imports,body})w.Write(n);
        stream.Position=s+(classic?44:48);foreach(int n in new[]{1,1,names.Length,0})w.Write(n);
        return new(stream.ToArray(),mipCount,enumeration,boolean,body);
    }

    static void Textures727() {
        var fixture=Texture727();var texture=new TexturePackage("synthetic.pkg",fixture.Raw);var info=texture.Read(1);
        Require(info.Format=="PF_DXT1" && info.TextureCacheName=="WorldCache" && info.OuterPackage==null &&
            info.Mips is [{Width:4,Height:4,Size:8,Flags:0}] && info.TrailingBytes==0,"727 enum, unaligned one-byte Bool, cache and direct mip count");
        byte[] rgba=texture.Decode(1,0);
        Require(rgba.Length==64 && Enumerable.Range(0,16).All(i=>rgba.AsSpan(i*4,4).SequenceEqual(new byte[]{255,0,0,255})),
            "727 inline DXT1 source pixels");
        var classic=Texture727(classic:true);var old=new TexturePackage("classic.upk",classic.Raw);
        Require(old.Read(1).Format=="PF_DXT1" && old.Decode(1,0).SequenceEqual(rgba),"490 source-art descriptor and four-byte Bool unchanged");
        var inlinePacked=new TexturePackage("packed.pkg",Texture727(packed:true).Raw);
        Require(inlinePacked.Decode(1,0).SequenceEqual(rgba),"727 inline LZO uses PackageChunks");
        var external=new TexturePackage("external.pkg",Texture727(external:true).Raw);
        Require(external.Read(1).Mips[0].External && external.Decode(1,0,[0,248,224,7,0,0,0,0]).SequenceEqual(rgba),
            "727 explicit external span through existing decode contract");
        Reject(()=>external.Decode(1,0),"External bytes are mandatory");
        Reject(()=>external.Decode(1,0,new byte[7]),"External length must match descriptor");
        var empty=new TexturePackage("empty.pkg",Texture727(empty:true).Raw);
        Require(empty.Read(1).Mips.Length==0,"727 source explicitly declares no mips");
        Reject(()=>empty.Read(1).LargestAvailable(),"Zero-mip authoring record is not an available texture");
        Reject(()=>empty.Decode(1,0),"Zero mips cannot decode pixels");
        Reject(()=>new TexturePackage("bad",Texture727(oldTail:true).Raw).Read(1),"490 native tail is not accepted as727");
        Reject(()=>new TexturePackage("bad",Texture727(oldBoolean:true).Raw).Read(1),"Four-byte Bool is not727");
        Reject(()=>new TexturePackage("bad",Texture727(missingEnum:true).Raw).Read(1),"Missing727 ByteProperty enum metadata");
        Reject(()=>new TexturePackage("bad",Texture727(duplicate:true).Raw).Read(1),"Ambiguous duplicate format");
        Reject(()=>new TexturePackage("bad",Change(fixture.Raw,fixture.EnumOffset,11)).Read(1),"Other format enumeration");
        byte[] boolBad=fixture.Raw.ToArray();boolBad[fixture.BooleanOffset]=2;
        Reject(()=>new TexturePackage("bad",boolBad).Read(1),"Invalid one-byte Bool value");
        Reject(()=>new TexturePackage("bad",Change(fixture.Raw,fixture.MipCount,65)).Read(1),"Mip count cap");
        Reject(()=>new TexturePackage("bad",Change(fixture.Raw,4,76<<16|727)),"Adjacent727 licensee remains unsupported");
        Reject(()=>new TexturePackage("bad",Change(fixture.Raw,4,75<<16|726)),"Adjacent UE3 version remains unsupported");
        Reject(()=>new TexturePackage("bad",fixture.Raw[..^1]),"Truncated texture export");
    }
}
