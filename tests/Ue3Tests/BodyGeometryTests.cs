using System.Buffers.Binary;
using System.Numerics;
using helengine.demake.unreal3;

internal static partial class Program
{
    static void BodyShapes()
    {
        byte[] Floats(params float[] data)
        {
            var result=new byte[data.Length*4];
            for(int i=0;i<data.Length;i++)BinaryPrimitives.WriteSingleLittleEndian(result.AsSpan(i*4),data[i]);
            return result;
        }
        byte[] Array(params int[] data)
        {
            var result=new byte[data.Length*4];
            for(int i=0;i<data.Length;i++)BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(i*4),data[i]);
            return result;
        }
        var planes=Floats(0,0,0,-1,0,1,0,0,0,0,-1,0,1,2,3,4);
        var size=new Vector3(2,4,6);
        var box=BodyGeometry.ReadBox(planes,size,true);
        Require(box.Disabled&&box.Transform.Translation==new Vector3(2,3,4)&&box.Corner(7)==new Vector3(4,0,3)&&
            box.Corner(0)==new Vector3(0,6,5),"Body WXYZ layout, translation, full lengths and orientation");
        Reject(()=>BodyGeometry.ReadBox(planes[..63],size,false),"Short body matrix");
        Reject(()=>BodyGeometry.ReadBox(planes,new Vector3(0,1,1),false),"Empty body width");
        Reject(()=>BodyGeometry.ReadBox(new byte[64],size,false),"Non-affine box");
        planes[3]=127;planes[2]=128;
        Reject(()=>BodyGeometry.ReadBox(planes,size,false),"Non-finite matrix coordinate");
        var xyz=Floats(0,1,2,3,4,5,6,7,8,9);
        BinaryPrimitives.WriteInt32LittleEndian(xyz,3);
        var face=Array(3,0,2,1);
        var convex=BodyGeometry.ReadConvex(xyz,face,false);
        Require(!convex.Disabled&&convex.Vertices[2]==new Vector3(7,8,9)&&convex.Indices.SequenceEqual([0,2,1]),
            "Body source coordinates and topology");
        var cloud=BodyGeometry.ReadConvex(xyz,Array(0),true);
        Require(cloud.Disabled&&cloud.Vertices.Length==3&&cloud.Indices.Length==0,"Convex cook without faces");
        foreach(var bad in new[]{Array(-1),Array(int.MaxValue),Array(3,0,1),Array(2,0,1),Array(3,-1,2,0),Array(3,0,1,3)})
            Reject(()=>BodyGeometry.ReadConvex(xyz,bad,false),"Bad convex triangle stream");
        Reject(()=>BodyGeometry.ReadConvex(xyz[..^1],face,false),"Truncated convex point");
        xyz[^1]=127;xyz[^2]=128;
        Reject(()=>BodyGeometry.ReadConvex(xyz,face,false),"Non-finite convex point");
    }
}
