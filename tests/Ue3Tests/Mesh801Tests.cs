using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static class Mesh801Tests {
    static (byte[] Bytes,Dictionary<string,int> At) Fixture(int sets=1,int body=0){
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);var at=new Dictionary<string,int>();
        void Mark(string key)=>at.Add(key,checked((int)stream.Position));void I(int value)=>writer.Write(value);
        for(int index=0;index<7;index++)writer.Write(index<3?0f:1f);Mark("body");I(body);I(32);I(0);I(8);I(0);
        Mark("version");I(18);I(1);Mark("rawFlags");I(0);I(0);I(0);I(0);I(1);
        I(0);I(1);I(1);I(1);Mark("firstIndex");I(0);I(1);I(0);Mark("maximum");I(2);Mark("extra");I(0);I(1);I(0);I(1);Mark("platform");writer.Write((byte)0);
        I(12);Mark("vertexCount");I(3);I(12);Mark("positionCount");I(3);Mark("positions");foreach(float f in new[]{0f,0f,0f,1f,0f,0f,0f,1f,0f})writer.Write(f);
        Mark("uvSets");I(sets);I(8+4*sets);I(3);I(0);I(8+4*sets);I(3);Mark("attributes");for(int index=0;index<3;index++){writer.Write(new byte[]{127,127,255,255,127,127,255,255});writer.Write((ushort)(index==1?0x3c00:0));writer.Write((ushort)(index==2?0x3c00:0));
            for(int channel=1;channel<sets;channel++){writer.Write((ushort)(channel==1?0x3800:0x3400));writer.Write((ushort)(index==2?0xbc00:0));}
        }
        I(4);Mark("colorCount");I(3);I(4);I(3);Mark("colors");for(int index=0;index<12;index++)writer.Write((byte)index);
        I(3);I(2);I(3);Mark("indices");writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)2);Mark("end");writer.Write(new byte[]{222,173,190,239});return(stream.ToArray(),at);
    }
    public static int Run(){
        int checks=0;var fixture=Fixture();byte[] bytes=fixture.Bytes;var at=fixture.At;
        void Assert(bool condition,string message){if(!condition)throw new Exception(message);checks++;}
        void Reject(byte[] changed,string message){try{StaticMeshLod.Read801(changed);}catch(InvalidDataException){checks++;return;}throw new Exception("Accepted "+message);}
        void Bad(string key,int value){byte[] changed=(byte[])bytes.Clone();BinaryPrimitives.WriteInt32LittleEndian(changed.AsSpan(at[key]),value);Reject(changed,key);}
        var lod=StaticMeshLod.Read801(bytes);Assert(lod.Vertices==3&&lod.Triangles==1,"counts");Assert(lod.UvSets==1&&lod.Uv(1).X==1&&lod.Uv(2).Y==1,"halfUV");Assert(lod.Position(1).X==1&&lod.Position(2).Y==1,"positions");Assert(lod.ColorBytes.Span.SequenceEqual(bytes.AsSpan(at["colors"],12)),"colors");Assert(lod.IndexBytes.Span.SequenceEqual(bytes.AsSpan(at["indices"],6)),"indices");Assert(lod.NativeBytes.Span.SequenceEqual(bytes)&&lod.UnparsedNativeTail.Span.SequenceEqual(new byte[]{222,173,190,239}),"preserved source");Assert(lod.Sections[0].RawRecord.Length==49&&lod.ParsedThrough==at["end"],"variable fragment record");
        var paired=Fixture(2,7);
        var twin=StaticMeshLod.Read801(paired.Bytes,b=>b==7);
        Assert(twin.UvSets==2&&twin.VertexStride==16&&twin.Uv(2,1).Y==-1&&twin.Uv(2,1).X==.5f&&twin.Uv(2,0).Y==1,"second UV set");
        Assert(twin.NativeBytes.Span.SequenceEqual(paired.Bytes)&&twin.ParsedThrough==paired.At["end"],"preserve references and payload");
        Assert(twin.IndexBytes.Span.SequenceEqual(lod.IndexBytes.Span)&&twin.ColorBytes.Span.SequenceEqual(lod.ColorBytes.Span),"two-set stream boundaries");
        Reject(paired.Bytes,"unbound body");Bad("body",-1);
        bool wrongBody=false;
        try{StaticMeshLod.Read801(paired.Bytes,b=>b==8);}catch(InvalidDataException){wrongBody=true;}
        Assert(wrongBody,"wrong body owner or class");
        var corrupt=Fixture(2);BinaryPrimitives.WriteUInt16LittleEndian(corrupt.Bytes.AsSpan(corrupt.At["attributes"]+14),0x7c00);
        Reject(corrupt.Bytes,"infinite secondary UV");Reject(Fixture(4).Bytes,"unsupported UV stream");
        var triple=Fixture(3);
        var three=StaticMeshLod.Read801(triple.Bytes);
        Assert(three.UvSets==3&&three.VertexStride==20&&three.Uv(0,2).X==.25f&&three.Uv(0,1).X==.5f,"third UV set");
        Assert(three.ColorBytes.Span.SequenceEqual(lod.ColorBytes.Span)&&three.IndexBytes.Span.SequenceEqual(lod.IndexBytes.Span),"three-set stream boundaries");
        BinaryPrimitives.WriteUInt16LittleEndian(triple.Bytes.AsSpan(triple.At["attributes"]+2*20+18),0xfe00);
        Reject(triple.Bytes,"nonfinite last UV");
        Bad("version",19);Bad("rawFlags",1);Bad("firstIndex",3);Bad("maximum",1);Bad("extra",1);Bad("vertexCount",-1);Bad("positionCount",2);Bad("uvSets",2);Bad("colorCount",2);Bad("positions",0x7fc00000);
        byte[] badPlatform=(byte[])bytes.Clone();badPlatform[at["platform"]]=1;Reject(badPlatform,"platform");
        byte[] badUv=(byte[])bytes.Clone();BinaryPrimitives.WriteUInt16LittleEndian(badUv.AsSpan(at["attributes"]+8),0x7e00);Reject(badUv,"NaNUV");
        byte[] badIndex=(byte[])bytes.Clone();BinaryPrimitives.WriteUInt16LittleEndian(badIndex.AsSpan(at["indices"]),3);Reject(badIndex,"index");
        Reject(bytes[..(at["end"]-1)],"truncated index stream");
        byte[] wrongVariant=new byte[16];BinaryPrimitives.WriteUInt32LittleEndian(wrongVariant,0x9e2a83c1);BinaryPrimitives.WriteInt32LittleEndian(wrongVariant.AsSpan(4),801|(31<<16));bool rejected=false;try{_ =new StaticMeshPackage("synthetic",wrongVariant);}catch(InvalidDataException){rejected=true;}Assert(rejected,"licensee gate");
        Console.WriteLine($"PASS {checks} StaticMesh801 synthetic assertions");return 0;
    }
}
