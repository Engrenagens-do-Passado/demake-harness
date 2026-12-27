using helengine.demake.unreal3;

internal static partial class Program
{
    // The first LOD follows the same 16-bit section and GPU stream as 740/26.
    static void CheckSkin801(byte[] shortSections,int countOffset,int gpu,int sets)
    {
        using var data=new MemoryStream();
        using var writer=new BinaryWriter(data);
        writer.Write(new byte[24]);
        writer.Write(shortSections,0,countOffset);
        int size=(int)data.Position;
        writer.Write(160);
        int header=(int)data.Position;
        writer.Write(0x45533033);
        writer.Write(160);
        writer.Write(0);
        writer.Write(16);
        writer.Write(3);
        writer.Write(new byte[140]);
        writer.Write(shortSections,countOffset,shortSections.Length-countOffset);
        var bytes=data.ToArray();
        SkeletalMeshLod Read(byte[] raw)=>new(raw,0,["Joint"],new(801,30,false));
        var mesh=Read(bytes);
        Require(mesh.SkeletonPrefix.Length==24 && mesh.SkeletonDescriptor.Length==160 &&
            mesh.SkeletonDescriptor.Span.SequenceEqual(bytes.AsSpan(header,160)), "801 native rig slices");
        Require(mesh.Bones.Length==3 && mesh.TextureCoordinateCount==sets && mesh.VertexOffset==gpu+188 &&
            mesh.Joint(0,0)==2 && mesh.Weight(0,3)==30 && mesh.Triangles==2 && mesh.Vertices==7,
            "801 reference skeleton, sections and vertex attributes");
        void Bad(int offset,int value,string reason)=>Reject(()=>Read(Change(bytes,offset,value)),"801 "+reason);
        Bad(0,1,"unknown prefix name");
        Bad(8,0x7f800000,"nonfinite prefix");
        Bad(size,-1,"negative size");
        Bad(size,159,"unaligned size");
        Bad(size,0x7ffffff0,"descriptor beyond export");
        Bad(header,0,"wrong descriptor signature");
        Bad(header+4,144,"different size copies");
        Bad(header+16,1,"different bone counts");
        Bad(mesh.VertexOffset-8,40,"invalid GPU stride");
        Reject(()=>Read(bytes[..(mesh.LodEnd-1)]),"801 truncated vertex");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Joint"],new(801,29,false)),"801 wrong licensee");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Joint"],new(801,30,true)),"801 wrong endian");
    }
}
