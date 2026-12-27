using System.Buffers.Binary;
using System.Numerics;
using helengine.demake.unreal3;

internal static partial class Program
{
    static void ModelGeometry()
    {
        foreach(var version in new PackageVersion[]{new(576,21,false),new(801,30,false),new(887,41,false)})
        {
            using var stream=new MemoryStream();
            using var w=new BinaryWriter(stream);
            int At()=>checked((int)stream.Position);
            void Vector(float x,float y,float z){w.Write(x);w.Write(y);w.Write(z);}
            void Plane(){Vector(0,0,1);w.Write(10f);}
            w.Write(new byte[28]);
            w.Write(12);w.Write(3);
            Vector(0,0,1); Vector(1,0,0); Vector(0,1,0);
            w.Write(12);w.Write(4);
            Vector(0,0,10);Vector(5,0,10);Vector(5,5,10);Vector(0,5,10);
            w.Write(64);w.Write(1);
            int node=At();
            Plane();
            foreach(int x in new[]{1,0,0,0,0,-1,-1,-1,-1})w.Write(x);
            w.Write(new byte[]{0,1,4,0});
            w.Write(-1);w.Write(-1);
            w.Write(3);w.Write(1);
            int face=At();
            foreach(int x in new[]{-1,2,0,0,1,2,-1,0})w.Write(x);
            Plane();w.Write(32f);w.Write(3);
            if(version.Version>=801)w.Write(0);
            w.Write(24);w.Write(5);
            int vertex=At();
            foreach(int point in new[]{900,0,1,2,3})
            {
                w.Write(point);w.Write(-1);w.Write(new byte[16]);
            }
            var payload=stream.ToArray();
            w.Write(777);
            UnrealModel Model(byte[] p)=>new(version,p,3,1,3);
            var m=Model(stream.ToArray());
            Require(m.Nodes[0].VertexCount==4 && m.Surfaces[0].Material==-1 && m.Points[2]==new Vector3(5,5,10),
                "Model pool, signed imports and point order");
            Require(m.Triangles().SequenceEqual(new BspTriangle[]{new(0,1,2,0,0),new(0,2,3,0,0)}) &&
                m.Vertices[0].Point==900 && m.UnparsedTail.Length==4,"Model fan skips orphaned vertices and keeps the tail");
            foreach(var (field,value) in new[]{(28,8),(32,int.MaxValue),(36,0x7f800000),(node+16,-1),
                (node+20,2),(node+36,8),(face-8,4),(face-4,int.MaxValue),(face,-2),(face+8,9),
                (face+16,3),(vertex+24,4),(vertex-8,12)})
            {
                var bad=(byte[])payload.Clone();
                BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(field),value);
                Reject(()=>Model(bad),"Model bad references or bounds");
            }
            foreach(int n in new[]{0,27,31,90,node+10,face+1,vertex-2,payload.Length-1})
                Reject(()=>Model(payload[..n]),"Model truncated prefix");
            Reject(()=>new UnrealModel(new(version.Version,version.Licensee,true),payload,3,1,3),"Model unsupported endian");
            Reject(()=>new UnrealModel(new(version.Version,(ushort)(version.Licensee+1),false),payload,3,1,3),"Model unsupported revision");
        }
    }
}
