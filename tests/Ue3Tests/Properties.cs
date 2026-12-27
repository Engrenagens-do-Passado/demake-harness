using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using helengine.demake.unreal3;

internal static partial class Program {
    static readonly string[] PropertyNames=["None","Repeated","IntProperty","Floating","FloatProperty","Named","NameProperty","Object","ObjectProperty",
        "Structure","StructProperty","Vector","Array","ArrayProperty","Opaque","MysteryProperty","Boolean","BoolProperty","Byte","ByteProperty","EType","Choice"];
    static byte[] PropertyBytes(PackageVersion version) {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        bool later=version.Version>=727;
        void Name(int index,int number=0){w.Write(index);w.Write(number);}
        void Tag(int name,int type,int bytes,int index=0){Name(name);Name(type);w.Write(bytes);w.Write(index);}
        w.Write(1234567);
        Tag(1,2,4);w.Write(-17);Tag(1,2,4,3);w.Write(98);
        Tag(3,4,4);w.Write(unchecked((int)0x7fc01234));
        Tag(5,6,8);Name(21,2);
        Tag(7,8,4);w.Write(-7);
        Tag(9,10,5);Name(11);w.Write(new byte[]{9,8,7,6,5});
        Tag(12,13,3);w.Write(new byte[]{255,0,3});
        Tag(14,15,4);w.Write(0x12345678);
        Tag(16,17,0);if(later)w.Write((byte)1);else w.Write(1);
        Tag(18,19,8);if(later)Name(20);Name(21);
        Name(0);w.Write(new byte[]{41,42,43});return stream.ToArray();
    }
    static byte[] EmptyTexture(byte[] source) {
        var package=new PropertyPackage("Empty.pkg",source);var export=package.Table.Exports[0];
        var result=source[..(export.Offset+12)];Array.Clear(result,export.Offset,12);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(export.Offset+4),package.Names.ToList().IndexOf("None"));
        var header=PackageLayouts.Default.Require(result).ReadHeader(result);
        int directory=BinaryPrimitives.ReadInt32LittleEndian(result.AsSpan(header.SummaryOffset+12));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(directory+32),12);return result;
    }
    static byte[] TaggedFixture(byte[] payload,string kind="Texture2D") {
        string[] names=[..PropertyNames,"Core","Class",kind,"Example","TrackBoneNames","Bone"];
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);w.Write(new byte[105]);
        foreach(string name in names){w.Write(name.Length+1);w.Write(Encoding.Latin1.GetBytes(name+"\0"));w.Write(0L);}
        int imports=(int)stream.Position;foreach(int n in new[]{22,0,23,0,0,24,0})w.Write(n);
        int exports=(int)stream.Position;foreach(int n in new[]{-1,0,0,25,0,0,0,0,payload.Length,exports+72})w.Write(n);w.Write(new byte[32]);w.Write(payload);
        stream.Position=0;w.Write(PackageVersion.Tag);w.Write(9<<16|490);w.Write(exports+72);w.Write(5);w.Write("None\0"u8);w.Write(0);
        foreach(int n in new[]{names.Length,105,1,exports,1,imports,exports+72})w.Write(n);stream.Position=69;w.Write(1);return stream.ToArray();
    }
    static void Properties(string root) {
        foreach(var variant in new[]{new PackageVersion(490,9,false),new(490,10,false),new(536,43,false),new(576,21,false),new(727,75,false),new(740,26,false),new(801,30,false),new(887,41,false)}) {
            byte[] data=PropertyBytes(variant);var fields=TaggedPropertyReader.Read(data,PropertyNames,variant,4,data.Length);
            Require(fields.Items.Length==10&&fields.Start==4&&fields.NativeTail.Span.SequenceEqual(new byte[]{41,42,43}),"Explicit property start and native tail");
            Require(fields.Items[0].Name.Text==fields.Items[1].Name.Text&&fields.Items[1].ArrayIndex==3,"Repeated native property and array index");
            Require((int)fields.Items[0].Value==-17&&(int)fields.Items[1].Value==98,"Signed integer value");
            Require(float.IsNaN((float)fields.Items[2].Value)&&BinaryPrimitives.ReadUInt32LittleEndian(fields.Items[2].RawValue.Span)==0x7fc01234,"Float bits preserved");
            Require(fields.Items[3].Value is NativeName {Index:21,Number:2,Text:"Choice_1"},"Native FName components/suffix");
            Require(fields.Items[4].Value is NativeObjectReference {Index:-7},"Signed object reference");
            Require(fields.Items[5].StructType.Text=="Vector"&&fields.Items[5].Value==null&&fields.Items[5].RawValue.Length==5,"Struct name retained, no inferred struct fields");
            Require(fields.Items[6].Value==null&&fields.Items[6].RawValue.Span.SequenceEqual(new byte[]{255,0,3}),"Array bytes opaque, no guessed count");
            Require(fields.Items[7].Value==null&&fields.Items[7].RawValue.Length==4,"Unknown native type preserved");
            Require(fields.Items[8].Value is true&&fields.Items[8].RawValue.Length==(variant.Version>=727?1:4),"Variant-specific boolean width");
            Require((fields.Items[9].EnumType?.Text)==(variant.Version>=727?"EType":null)&&fields.Items[9].Value is NativeName {Text:"Choice"},"Variant-specific enum header");
            Require(MemoryMarshal.TryGetArray(fields.Items[0].RawValue,out var memory)&&ReferenceEquals(memory.Array,data),"Zero-copy native value span");
            byte[] roundtrip=fields.Items.SelectMany(t=>t.RawTag.ToArray()).Concat(data.AsSpan(fields.TerminatorOffset,8).ToArray()).Concat(fields.NativeTail.ToArray()).ToArray();
            Require(roundtrip.SequenceEqual(data[4..]),"All tag bytes, terminator and tail round trip");
            for(int length=4;length<fields.End;length++)Reject(()=>TaggedPropertyReader.Read(data[..length],PropertyNames,variant,4,length),"Truncated tagged region");
            Reject(()=>TaggedPropertyReader.Read(data,PropertyNames,variant,0,data.Length),"No guessed NetIndex prefix");
            Reject(()=>TaggedPropertyReader.Read(data,PropertyNames,variant,4,data.Length+1),"Export boundary");
            var invalid=(byte[])data.Clone();invalid[fields.Items[8].ValueOffset]=2;Reject(()=>TaggedPropertyReader.Read(invalid,PropertyNames,variant,4,invalid.Length),"Invalid boolean value");
            invalid=(byte[])data.Clone();BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(fields.Items[1].Offset+20),-1);Reject(()=>TaggedPropertyReader.Read(invalid,PropertyNames,variant,4,invalid.Length),"Negative array index");
        }
        Reject(()=>TaggedPropertyReader.Read(PropertyBytes(new(536,43,false)),PropertyNames,new(536,44,false),4,8),"Unverified property licensee");
        Reject(()=>TaggedPropertyReader.Read(new byte[8],PropertyNames,new(536,43,true),0,8),"Unverified property endianness");
        byte[] tagged=PropertyBytes(new(490,9,false));int referenceOffset=TaggedPropertyReader.Read(tagged,PropertyNames,new(490,9,false),4,tagged.Length).Items[4].ValueOffset;
        foreach(int reference in new[]{-1,0,1}) {
            BinaryPrimitives.WriteInt32LittleEndian(tagged.AsSpan(referenceOffset),reference);var package=new PropertyPackage("Example.pkg",TaggedFixture(tagged));
            Require(package.ReadTagged(1,4).Items[4].Value is NativeObjectReference r&&r.Index==reference,"Signed reference bounded by native table");
        }
        foreach(int reference in new[]{-2,2}) {
            BinaryPrimitives.WriteInt32LittleEndian(tagged.AsSpan(referenceOffset),reference);var package=new PropertyPackage("Example.pkg",TaggedFixture(tagged));
            Reject(()=>package.ReadTagged(1,4),"Invalid native object reference");
        }
        foreach(byte[] fixture in new[]{TextureFixture536(490,9),TextureFixture536(490,10),TextureFixture536(),TextureFixture(576,true,false),Texture727().Raw}) {
            var source=new PropertyPackage("Fixture.pkg",fixture);var tags=source.ReadTagged(1,4);
            var texture=new TexturePackage("Fixture.pkg",fixture).Read(1);
            Require(tags.Items.Single(t=>t.Name.Text=="Format").Value is NativeName name&&name.Text==texture.Format,"TexturePackage uses generic property value");
            Require(source.ExportBytes(1).Length==source.Table.Exports[0].Bytes&&tags.End==tags.TerminatorOffset+8,"Native export span and terminator boundary");
            Reject(()=>source.ReadTagged(1,-1),"Negative explicit start");Reject(()=>source.ReadTagged(1,source.Table.Exports[0].Bytes+1),"Start outside export");
        }
        foreach(byte[] fixture in new[]{TextureFixture536(490,9),TextureFixture536(),TextureFixture(576,false,false)}) {
            var empty=EmptyTexture(fixture);var package=new PropertyPackage("Empty.pkg",empty);var tags=package.ReadTagged(1,4);
            Require(tags.Items.Length==0&&tags.NativeTail.IsEmpty&&package.ExportBytes(1).Length==12,"Empty class default is metadata, not pixels");
            try{new TexturePackage("Empty.pkg",empty).Read(1);throw new InvalidDataException("Expected empty texture diagnostic");}
            catch(InvalidDataException error){Require(error.Message=="Texture2D has no properties or native payload.","Exact empty Texture2D diagnostic");}
        }
        var folder=Path.Combine(root,"properties");Directory.CreateDirectory(folder);File.WriteAllBytes(Path.Combine(folder,"Example.upk"),TextureFixture536());
        string output=Path.Combine(root,"properties.json");
        Require(Check(0,"propriedades","--raiz",folder,"--arquivo","Example.upk","--id","1","--inicio","4","--saida",output).Contains("tags="),"Independent properties operation");
        using(var json=JsonDocument.Parse(File.ReadAllText(output)))Require(json.RootElement.GetProperty("matches")[0].GetProperty("items").GetArrayLength()>0,"CLI property report");
        Check(1,"propriedades","--raiz",folder,"--arquivo","Example.upk","--id","1");
        Check(1,"propriedades","--raiz",folder,"--arquivo","Example.upk","--id","1","--inicio","0");
        Check(1,"propriedades","--raiz",folder,"--arquivo","Example.upk","--id","0","--inicio","4");
        string batch=Path.Combine(root,"class-properties.json");
        Check(0,"propriedades","--raiz",folder,"--arquivo","Example.upk","--classe","texture*","--inicio","4","--saida",batch);
        using(var a=JsonDocument.Parse(File.ReadAllText(output)))
        using(var b=JsonDocument.Parse(File.ReadAllText(batch)))
            Require(a.RootElement.GetProperty("matches").GetRawText()==b.RootElement.GetProperty("matches").GetRawText(),
                "Class selection preserves property details");
        Check(1,"propriedades","--raiz",folder,"--arquivo","Example.upk","--id","1","--classe","*","--inicio","4");
        Check(1,"propriedades","--raiz",folder,"--arquivo","Example.upk","--inicio","4");
        Check(3,"propriedades","--raiz",folder,"--arquivo","Example.upk","--classe","Missing","--inicio","4");
        Check(2,"propriedades","--raiz",folder,"--arquivo","Example.upk","--classe","Texture2D","--inicio","0");
        File.WriteAllBytes(Path.Combine(folder,"Empty.upk"),EmptyTexture(TextureFixture536()));
        string emptyReport=Path.Combine(root,"empty-texture.json");
        Require(Check(2,"textura","--raiz",folder,"--arquivo","Empty.upk","--id","1","--saida",emptyReport).Contains("Texture2D has no properties or native payload."),"Empty texture is a classified diagnostic");
        using(var json=JsonDocument.Parse(File.ReadAllText(emptyReport)))Require(json.RootElement.GetProperty("count").GetInt32()==0&&json.RootElement.GetProperty("errors").GetInt32()==1,"Empty export never counted as decoded pixels");
    }
}
