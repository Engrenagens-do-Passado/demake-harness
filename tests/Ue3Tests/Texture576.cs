using System.Buffers.Binary;
using System.Text;
using helengine.demake.unreal3;

internal static partial class Program {
    // Independent package writer. All names/pixels are synthetic and installation-independent.
    static byte[] TextureFixture(int version,bool cache,bool external,bool compressed=false,bool stripped=false) {
        string[] names=["Core","Class","Texture2D","Surface","None","Format","ByteProperty","PF_A8R8G8B8","TextureFileCacheName","NameProperty","FixtureBulk","bSRGB","BoolProperty"];
        int header=version==576?109:105;
        using var package=new MemoryStream();using var w=new BinaryWriter(package,Encoding.UTF8,true);
        w.Write(new byte[header]);
        foreach(string name in names){w.Write(name.Length+1);w.Write(Encoding.Latin1.GetBytes(name+"\0"));w.Write(0L);}
        int imports=(int)package.Position;
        foreach(int n in new[]{0,0,1,0,0,2,0})w.Write(n);
        int export=(int)package.Position,payloadStart=export+(version==576?68:72);
        using var payload=new MemoryStream();using var p=new BinaryWriter(payload);
        void Name(int n){p.Write(n);p.Write(0);}
        void Property(int field,int type,int size){Name(field);Name(type);p.Write(size);p.Write(0);}
        p.Write(0);Property(5,6,8);Name(7);
        if(cache){Property(8,9,8);Name(10);}
        Property(11,12,0);p.Write(1);Name(4);
        foreach(int n in new[]{0,0,0,0,stripped?2:1})p.Write(n);
        if(stripped)foreach(int n in new[]{33,0,-1,-1,2,2})p.Write(n);
        int stored=compressed?32:4;
        p.Write(external?(compressed?17:1):0);p.Write(4);p.Write(stored);
        p.Write(external?7:payloadStart+(int)payload.Position+4);
        if(!external)p.Write(new byte[]{30,20,10,40});
        p.Write(1);p.Write(1);p.Write(new byte[16]);
        foreach(int n in new[]{-1,0,0,3,0,0,0,0,(int)payload.Length,payloadStart})w.Write(n);
        if(version!=576)w.Write(0);
        foreach(int n in new[]{1,0,0,0,0,0,0})w.Write(n);
        w.Write(payload.ToArray());
        package.Position=0;w.Write(PackageVersion.Tag);w.Write((version==576?21:9)<<16|version);w.Write(payloadStart);
        w.Write(5);w.Write("None\0"u8);w.Write(0);
        foreach(int n in new[]{names.Length,header,1,export,1,imports,payloadStart})w.Write(n);
        package.Position=69;w.Write(1);
        return package.ToArray();
    }
    static byte[] ExternalTexture(bool compressed) {
        if(!compressed)return [30,20,10,40];
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        foreach(int n in new[]{unchecked((int)PackageVersion.Tag),131072,8,4,8,4})w.Write(n);
        w.Write(new byte[]{21,30,20,10,40,17,0,0});return stream.ToArray();
    }
    static void Texture576(string root) {
        foreach(int version in new[]{490,576})foreach(bool stripped in new[]{false,true}) {
            var source=TextureFixture(version,false,false,false,stripped);
            var texture=new TexturePackage("Fixture.pkg",source);var info=texture.Read(1);
            Require(info.Format=="PF_A8R8G8B8"&&info.TextureCacheName==null&&info.TrailingBytes==16,"Exact texture variant inline metadata");
            Require(texture.Decode(1,stripped?1:0).SequenceEqual(new byte[]{10,20,30,40}),"Inline RGBA preserves alpha and channel order");
            Require(info.LargestAvailable().Width==1,"Largest available excludes stripped mip");
            Reject(()=>texture.Decode(1,99),"Missing mip");
            Reject(()=>texture.Decode(1,stripped?1:0,new byte[4]),"Unexpected external bytes");
            if(stripped)Reject(()=>texture.Decode(1,0),"Stripped mip never decoded");
            Reject(()=>new TexturePackage("wrong",Change(source,4,(version==576?22:11)<<16|version)),"Adjacent texture licensee");
        }
        foreach(bool compressed in new[]{false,true}) {
            var source=TextureFixture(576,true,true,compressed);var texture=new TexturePackage("Fixture.pkg",source);
            Require(texture.Read(1).TextureCacheName=="FixtureBulk","576 serialized cache name");
            Require(texture.Decode(1,0,ExternalTexture(compressed)).SequenceEqual(new byte[]{10,20,30,40}),"External raw or LZO mip");
            Reject(()=>texture.Decode(1,0),"External input required");
            Reject(()=>texture.Decode(1,0,new byte[3]),"External byte count enforced");
            string directory=Path.Combine(root,compressed?"texture-compressed":"texture-raw");Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory,"Fixture.pkg"),source);
            File.WriteAllBytes(Path.Combine(directory,"FixtureBulk.tfc"),[..new byte[7],..ExternalTexture(compressed)]);
            Require(Check(0,"textura","--raiz",directory,"--arquivo","*.pkg","--externos","*.tfc").Contains("1x1"),"CLI cache-name bulk resolution");
            Check(2,"textura","--raiz",directory,"--arquivo","*.pkg","--externos","*.absent");
            Check(3,"textura","--raiz",directory,"--arquivo","missing.pkg");
            string duplicate=Path.Combine(directory,"nested");Directory.CreateDirectory(duplicate);
            File.Copy(Path.Combine(directory,"FixtureBulk.tfc"),Path.Combine(duplicate,"FixtureBulk.tfc"));
            Check(2,"textura","--raiz",directory,"--arquivo","*.pkg","--externos","*.tfc");
            File.WriteAllBytes(Path.Combine(directory,"FixtureBulk.tfc"),new byte[8]);
            Check(2,"textura","--raiz",directory,"--arquivo","*.pkg","--externos","FixtureBulk.tfc");
        }
        var synthetic=TextureFixture(576,true,false);
        var header=PackageLayouts.Default.Require(synthetic).ReadHeader(synthetic);
        int export=BinaryPrimitives.ReadInt32LittleEndian(synthetic.AsSpan(header.SummaryOffset+12));
        int start=BinaryPrimitives.ReadInt32LittleEndian(synthetic.AsSpan(export+36));
        // Format tag: field/type/size/index/value; cache follows it.
        Reject(()=>new TexturePackage("bad",Change(synthetic,start+20,4)).Read(1),"Invalid format property size");
        Reject(()=>new TexturePackage("bad",Change(synthetic,start+52,4)).Read(1),"Invalid cache property size");
        var shortObject=synthetic[..^1];
        Reject(()=>new TexturePackage("bad",shortObject),"Truncated texture export");
        Require(TexturePixels.Rgba("PF_DXT1",1,1,[0,0,0,0,255,255,255,255]).SequenceEqual(new byte[]{0,0,0,0}),"DXT1 transparent selector");
        Require(TexturePixels.Rgba("PF_DXT5",1,1,[255,0,0,0,0,0,0,0,0,248,0,0,0,0,0,0]).SequenceEqual(new byte[]{255,0,0,255}),"DXT5 exact endpoint color and alpha");
    }
}
