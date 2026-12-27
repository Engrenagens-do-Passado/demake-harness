using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static class Mesh887Tests {
    sealed record Fixture(byte[] Bytes,int UvSets,int AttributeStride,int AttributeBulk,int Attributes,int ColorCount,int IndexWidth,int Indices,int SectionTriangles,int FragmentPrimitives,int RawCount,int SourceFlag);
    static Fixture Native(bool old=false,bool full=false){using var stream=new MemoryStream();using var w=new BinaryWriter(stream);void Words(params int[] values){foreach(int value in values)w.Write(value);}void Position(){foreach(float n in new float[]{0,0,0,1,0,0,0,1,0,8,9,10})w.Write(n);}void Attributes(int colorBytes){for(int v=0;v<4;v++){w.Write(new byte[]{255,128,127,33,128,128,255,44});if(colorBytes!=0)w.Write(new byte[]{1,2,3,4});foreach(float n in new[]{full?70000.25f:.25f,-2.25f,.5f,.75f}){if(full)w.Write(n);else w.Write(BitConverter.HalfToUInt16Bits((Half)n));}}}
        int tri,fragment=-1,raw=-1,source=-1,uv,stride,bulk,attributes,colors=-1,indexWidth,indices;
        if(old){int vertexStride=full?28:20;w.Write(new byte[40]);Words(8,0);w.Write(new byte[24]);Words(1);tri=(int)stream.Position+20;Words(0,17,18,19,0,1,0,2);Words(12,4,12,4);Position();uv=(int)stream.Position;stride=uv+4;Words(2,vertexStride,4,full?1:0);bulk=(int)stream.Position;Words(vertexStride,4);attributes=(int)stream.Position;Attributes(4);w.Write(new byte[16+16]);Words(0);indexWidth=(int)stream.Position;Words(2,3);indices=(int)stream.Position;}
        else{w.Write(new byte[56]);Words(6,0,8,0,20);source=(int)stream.Position;Words(0,0,0,0,1);Words(0);raw=(int)stream.Position;Words(0,0,0);Words(1);int section=(int)stream.Position;tri=section+20;Words(0,1,1,1,0,1,0,2,0);Words(1,0);fragment=(int)stream.Position;Words(1);w.Write((byte)0);Words(12,4,12,4);Position();uv=(int)stream.Position;stride=uv+4;Words(2,16,4,0);bulk=(int)stream.Position;Words(16,4);attributes=(int)stream.Position;Attributes(0);Words(4);colors=(int)stream.Position;Words(4,4,4);for(int v=0;v<4;v++)w.Write(new byte[]{(byte)v,20,30,40});Words(4);indexWidth=(int)stream.Position;Words(2,3);indices=(int)stream.Position;}
        w.Write((ushort)0);w.Write((ushort)1);w.Write((ushort)2);w.Write(new byte[]{0xde,0xad,0xbe,0xef});return new(stream.ToArray(),uv,stride,bulk,attributes,colors,indexWidth,indices,tri,fragment,raw,source);
    }
    static byte[] Change(byte[] source,int at,int value){var copy=source.ToArray();BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(at),value);return copy;}
    static byte[] HalfSets(Fixture fixture,int count)
    {
        int stride=8+4*count;
        using var stream=new MemoryStream();
        using var writer=new BinaryWriter(stream);
        writer.Write(fixture.Bytes,0,fixture.UvSets);
        foreach(int field in new[]{count,stride,4,0,stride,4})writer.Write(field);
        for(int v=0;v<4;v++)
        {
            writer.Write(fixture.Bytes,fixture.Attributes+16*v,8);
            for(int set=0;set<count;set++)
            {
                writer.Write(BitConverter.HalfToUInt16Bits((Half)(v+.25f)));
                writer.Write(BitConverter.HalfToUInt16Bits((Half)(set+.5f)));
            }
        }
        writer.Write(fixture.Bytes.AsSpan(fixture.Attributes+64));
        return stream.ToArray();
    }
    internal static int Run(){int n=0;void Check(bool ok,string why){if(!ok)throw new Exception(why);n++;}void Reject(Action action,string why){try{action();}catch(InvalidDataException){n++;return;}throw new Exception("Missing rejection: "+why);}
        var f=Native();var before=f.Bytes.ToArray();var lod=StaticMeshLod.Read887(f.Bytes);Check(lod.Vertices==4&&lod.RenderPrefixVertices==3&&lod.Triangles==1,"Original unused vertex retained");Check(lod.UvSets==2&&lod.VertexStride==16&&!lod.FullPrecisionUv,"Verified half UV shape");Check(lod.Uv(0).X==.25f&&lod.Uv(0).Y==-2.25f&&lod.Uv(0,1).Y==.75f,"887 UV offset8");Check(lod.ColorBytes.Length==16&&lod.ColorBytes.Span[12]==3,"Separate color stream unchanged");Check(lod.Position(3)==new System.Numerics.Vector3(8,9,10),"Source positions");Check(lod.AttributeBytes.Span.SequenceEqual(f.Bytes.AsSpan(f.Attributes,64)),"Attribute bytes exact");Check(lod.IndexBytes.Span.SequenceEqual(f.Bytes.AsSpan(f.Indices,6)),"Index bytes exact");Check(lod.Indices.Span.SequenceEqual(new ushort[]{0,1,2}),"No winding change");Check(lod.Sections is [{FirstIndex:0,Triangles:1}]&&lod.Sections[0].RawRecord.Length==49,"Variable section/fragment bytes retained");Check(lod.UnparsedNativeTail.Span.SequenceEqual(new byte[]{0xde,0xad,0xbe,0xef})&&f.Bytes.SequenceEqual(before),"Native tail and input immutable");
        Reject(()=>StaticMeshLod.Read887(f.Bytes.AsMemory(0,f.Indices+5)),"truncated indices");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.UvSets,1)),"unverified UV profile");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.AttributeStride,20)),"UV stride mismatch");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.AttributeBulk,20)),"attribute bulk width");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.ColorCount,5)),"color count");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.IndexWidth,4)),"index width");var bad=f.Bytes.ToArray();bad[f.Indices]=4;Reject(()=>StaticMeshLod.Read887(bad),"index outside vertices");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.SectionTriangles,2)),"section coverage");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.FragmentPrimitives,2)),"fragment exceeds section");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.RawCount,1)),"raw triangles unsupported");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.SourceFlag,1)),"source render data unsupported");
        Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,60,int.MaxValue)),"collision count overflow");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.IndexWidth+4,int.MaxValue)),"primary count overflow");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.FragmentPrimitives-8,int.MaxValue)),"fragment count bound");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,28,1)),"body setup subset");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,f.UvSets+12,1)),"unverified full precision subset");Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,72,21)),"unverified internal version");
        var owned=Change(f.Bytes,28,11);
        Check(StaticMeshLod.Read887(owned,id=>id==11).NativeBytes.Span.SequenceEqual(owned),"Owned body retains original bytes");
        Reject(()=>StaticMeshLod.Read887(owned,id=>id==12),"Body owned by another mesh");
        Reject(()=>StaticMeshLod.Read887(Change(f.Bytes,28,-1),_=>true),"Foreign body import");
        foreach(int count in new[]{1,2,3,4})
        {
            var data=HalfSets(f,count);
            var mesh=StaticMeshLod.Read887(data);
            Check(mesh.UvSets==count && mesh.VertexStride==8+4*count,"Half UV stream shape");
            Check(mesh.Uv(3,count-1).X==3.25f && mesh.Uv(3,count-1).Y==count-.5f,"Last half UV pair");
            Check(mesh.ColorBytes.Span.SequenceEqual(lod.ColorBytes.Span) &&
                mesh.Indices.Span.SequenceEqual(lod.Indices.Span),"Extra UVs keep colors and indices aligned");
            Reject(()=>StaticMeshLod.Read887(Change(data,f.AttributeStride,12+4*count)),"Mismatched half UV stride");
        }
        Reject(()=>StaticMeshLod.Read887(HalfSets(f,0)),"Missing UVs");
        Reject(()=>StaticMeshLod.Read887(HalfSets(f,5)),"Unverified fifth UV set");
        var nan=f.Bytes.ToArray();BinaryPrimitives.WriteUInt16LittleEndian(nan.AsSpan(f.Attributes+8),0x7e31);var preserved=StaticMeshLod.Read887(nan);Check(float.IsNaN(preserved.Uv(0).X)&&preserved.AttributeBytes.Span[8]==0x31,"Nonfinite source UV retained without substitution");
        Check(lod.VertexColorBytes(2).Span.SequenceEqual(lod.ColorBytes.Span.Slice(8,4)),"Separate color source");
        Check(lod.UvBytes(2).Span.SequenceEqual(lod.VertexChannels(2).Span.Slice(8,4)),"Separate colors leave UV at offset 8");
        Check(lod.UvBytes(1,1).Span.SequenceEqual(lod.VertexChannels(1).Span.Slice(12,4)),"Secondary UV exact bytes");
        var old=Native(true);var legacy=StaticMeshLod.Read(old.Bytes);Check(legacy.Vertices==4&&legacy.Triangles==1&&legacy.VertexStride==20&&legacy.ColorBytes.IsEmpty,"490 legacy layout retained");Check(legacy.Uv(0).X==.25f&&legacy.Uv(0,1).Y==.75f&&legacy.AttributeBytes.Span[8]==1,"490 interleaved color and UV offset12 retained");
        var fullLegacy=StaticMeshLod.Read(Native(true,true).Bytes);Check(fullLegacy.FullPrecisionUv&&fullLegacy.VertexStride==28&&fullLegacy.Uv(0).X==70000.25f&&fullLegacy.Uv(0,1).Y==.75f,"490 full-precision UV never narrowed");
        byte[] header=new byte[8];BinaryPrimitives.WriteUInt32LittleEndian(header,PackageVersion.Tag);BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4),887|(42<<16));Reject(()=>new StaticMeshPackage("synthetic",header),"wrong licensee");BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4),888|(41<<16));Reject(()=>new StaticMeshPackage("synthetic",header),"nearby version");BinaryPrimitives.WriteUInt32BigEndian(header,PackageVersion.Tag);BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4),887|(41<<16));Reject(()=>new StaticMeshPackage("synthetic",header),"unverified byte order");Console.WriteLine(n+" mesh synthetic/regression checks passed");return 0;
    }
}
