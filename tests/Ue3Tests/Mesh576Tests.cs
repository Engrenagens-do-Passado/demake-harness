using System.Buffers.Binary;
using helengine.demake.unreal3;

/// <summary>Independent synthetic576 native layout with deliberate integrity failures; no installation bytes embedded.</summary>
internal static class Mesh576Tests {
    /// <summary>Number of successful positive and rejection assertions.</summary>
    static int Passed;
    /// <summary>Fails on a changed source-channel or topology expectation.</summary>
    static void Check(bool value) { if(!value)throw new InvalidDataException("576 synthetic regression.");Passed++; }
    /// <summary>Requires unsupported variants and corrupt bounded arrays to stop parsing.</summary>
    static void Reject(Action action) { try{action();}catch(InvalidDataException){Passed++;return;}throw new InvalidDataException("576 malformed fixture was accepted."); }
    /// <summary>Writes a minimal supported stream directly from the observed structural contract, with an opaque suffix.</summary>
    internal static byte[] Fixture(int sets=1) {
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        foreach(float f in new[]{0f,0f,0f,2f,2f,2f,4f})writer.Write(f);
        foreach(int n in new[]{0,32,0,8,0,18,0,1,0,0,0,76,1,1,1,1,1,0,1,0,2,0,1,0,1,12,3,1,12,3})writer.Write(n);
        foreach(float f in new[]{0f,0f,0f,1f,0f,0f,0f,1f,0f})writer.Write(f);
        foreach(int n in new[]{sets,12+4*sets,3,0,12+4*sets,3})writer.Write(n);
        for(int vertex=0;vertex<3;vertex++){writer.Write(0x007f7f00);writer.Write(unchecked((int)0xff7f007f));writer.Write(unchecked((int)0xff443322));writer.Write((ushort)0);writer.Write((ushort)0x3c00);
            for(int channel=1;channel<sets;channel++){writer.Write((ushort)0x3800);writer.Write((ushort)(channel==1?0xbc00:0x3400));}
        }
        foreach(int n in new[]{4,3,4,3,0,0,0,3,2,3})writer.Write(n);
        writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)2);writer.Write(0x12345678);writer.Write(0x23456789);writer.Write(0x34567890);
        return stream.ToArray();
    }
    /// <summary>Changes one exact serialized integer while preserving all other original bytes.</summary>
    static byte[] Change(byte[] input,int offset,int value) {byte[] copy=(byte[])input.Clone();BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(offset),value);return copy;}
    /// <summary>Runs positive channel preservation and a boundary/corruption matrix against the same576 reader used for real packages.</summary>
    internal static int Run() {
        Passed=0;byte[] bytes=Fixture();var lod=StaticMeshLod.Read576(bytes,0);
        Check(lod.Vertices==3&&lod.RenderPrefixVertices==3&&lod.Triangles==1&&lod.UvSets==1&&lod.VertexStride==16);
        Check(lod.Position(1).X==1&&lod.Position(2).Y==1&&lod.Position(0).Z==0);
        Check(lod.Uv(0).X==0&&lod.Uv(0).Y==1);Check(lod.VertexChannels(0).Span[8]==0x22&&lod.VertexChannels(0).Span[11]==0xff);
        Check(lod.IndexBytes.Span.SequenceEqual(new byte[]{0,0,1,0,2,0}));Check(lod.UnparsedNativeTail.Length==12&&lod.NativeBytes.Span.SequenceEqual(bytes));
        foreach(int marker in new[]{1,2}){
            var payload=Change(Fixture(3),112,marker);
            var triple=StaticMeshLod.Read576(payload,0);
            Check(triple.UvSets==3&&triple.Uv(2,1).Y==-1&&triple.Uv(2,2).Y==.25f&&triple.VertexStride==24);
            Check(triple.IndexBytes.Span.SequenceEqual(lod.IndexBytes.Span)&&triple.NativeBytes.Span.SequenceEqual(payload));
            Check(BinaryPrimitives.ReadInt32LittleEndian(triple.Sections[0].RawRecord.Span[32..])==marker);
            Reject(()=>StaticMeshLod.Read576(Change(payload,208+2*24+20,unchecked((int)0x7e003c00)),0));
        }
        Reject(()=>StaticMeshLod.Read576(Fixture(4),0));Reject(()=>StaticMeshLod.Read576(Change(bytes,112,-1),0));
        byte[] filled=[..bytes[..36],1,0,0,0,..new byte[32],8,0,0,0,1,0,0,0,..new byte[8],..bytes[48..]];
        filled=Change(Change(filled,28,17),112,116);
        var collision=StaticMeshLod.Read576(filled,0,i=>i==17);
        Check(collision.ParsedThrough==lod.ParsedThrough+40&&collision.NativeBytes.Span.SequenceEqual(filled));
        Check(collision.IndexBytes.Span.SequenceEqual(lod.IndexBytes.Span)&&collision.PositionBytes.Span.SequenceEqual(lod.PositionBytes.Span));
        Reject(()=>StaticMeshLod.Read576(filled,0));Reject(()=>StaticMeshLod.Read576(filled,0,i=>i==18));
        Reject(()=>StaticMeshLod.Read576(Change(filled,28,-1),0,_=>true));
        foreach(int offset in new[]{32,36,72,76,112})Reject(()=>StaticMeshLod.Read576(Change(filled,offset,int.MaxValue),0,_=>true));
        foreach(int length in Enumerable.Range(0,lod.ParsedThrough))Reject(()=>StaticMeshLod.Read576(bytes.AsMemory(0,length),0));
        int[] offsets=[48,52,56,60,72,76,84,100,104,108,112,116,120,128,132,136,140,144,148,184,188,192,196,200,204,256,260,264,268,284,288,292,296];
        int[] values=[17,1,2,32,0,0,2,2,2,65536,3,int.MaxValue,3,16,0,0,8,4,unchecked((int)0x7fc00000),3,20,4,1,12,4,8,4,8,4,2,4,4,3];
        for(int i=0;i<offsets.Length;i++)Reject(()=>StaticMeshLod.Read576(Change(bytes,offsets[i],values[i]),0));
        Reject(()=>StaticMeshLod.Read576(bytes,1));Reject(()=>StaticMeshLod.Read576(bytes,-1));
        foreach(int stamp in new[]{(22<<16)|576,(21<<16)|575,(21<<16)|577}) {
            byte[] header=new byte[8];BinaryPrimitives.WriteUInt32LittleEndian(header,0x9e2a83c1);BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4),stamp);
            Reject(()=>new StaticMeshPackage("synthetic",header));
        }
        Console.WriteLine("STATIC_MESH576_TESTS passed="+Passed);return 0;
    }
}
