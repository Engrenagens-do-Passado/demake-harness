using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static partial class Program {
    static void ExtendedMeshVariants() {
        var legacy=Static490Fixture();
        var raw=legacy.Raw[legacy.Native..];
        // The 536 section adds an opaque word followed by an array count and eight bytes per entry.
        int suffix=40+8+28+32;
        var bytes=raw[..suffix].Concat(new byte[24]).Concat(raw[suffix..]).ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(suffix),456);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(suffix+4),2);
        bytes[suffix+23]=0x4a;
        var v=new PackageVersion(536,43,false);
        var native=StaticMeshLod.Read(bytes,v);
        Require(native.Vertices==4 && native.Triangles==1 && native.UvSets==2 && native.Uv(0,1).Y==.75f,
            "Counted 536 suffix preserves vertex and UV offsets");
        Require(native.Sections.Single().RawRecord.Length==56 && native.Sections.Single().RawRecord.Span[^1]==0x4a,
            "536 section suffix preserved");
        Require(native.NativeBytes.Span.SequenceEqual(bytes) && native.UnparsedNativeTail.Length==8,
            "536 raw geometry and unused vertices retained");
        Require(native.VertexColorBytes(1).Span.SequenceEqual(native.VertexChannels(1).Span.Slice(8,4)),
            "Interleaved color is part of the attribute row");
        Require(native.UvBytes(1,1).Span.SequenceEqual(native.VertexChannels(1).Span.Slice(16,4)),
            "Interleaved color does not overlap secondary UVs");
        var precise=Static490Fixture(full:true);
        Require(StaticMeshLod.Read(precise.Raw[precise.Native..]).UvBytes(0).Length==8,"Full precision UV encoded width");
        Reject(()=>StaticMeshLod.Read(Change(bytes,suffix+4,-1),v),"Negative 536 element count");
        Reject(()=>StaticMeshLod.Read(Change(bytes,suffix+4,int.MaxValue),v),"Excessive 536 element count");
        Reject(()=>StaticMeshLod.Read(bytes[..(suffix+18)],v),"Truncated 536 element");
        Reject(()=>StaticMeshLod.Read(bytes,new(536,42,false)),"536 licensee mismatch");
        Reject(()=>StaticMeshLod.Read(bytes,new(536,43,true)),"536 byte order mismatch");
        Reject(()=>StaticMeshLod.Read(bytes,new(801,30,false)),"No cross-version decoding");
        Mesh576Tests.Run();
        Mesh801Tests.Run();
        Mesh887Tests.Run();
        CollectionInstances();
        MaterialTextures887Checks();
    }
}
