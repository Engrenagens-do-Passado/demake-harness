using helengine.demake.unreal3;

internal static partial class Program {
    static void Skin576() {
        using var data=new MemoryStream();
        using var output=new BinaryWriter(data);
        void I(params int[] words){foreach(int n in words)output.Write(n);}
        void U(params ushort[] words){foreach(ushort n in words)output.Write(n);}
        int At()=>(int)data.Position;
        // The selected format has a keyed header, stripped CPU streams and an 8-byte edge.
        output.Write(new byte[28]);int bounds=At();output.Write(5f);I(2);
        for(int i=0;i<2;i++){I(i);for(int j=0;j<6;j++)output.Write(j*.5f);}
        int table=At();I(1,-1);output.Write(new byte[24]);I(2);
        int skeleton=At();
        for(int i=0;i<2;i++){
            I(0,i,0);output.Write(0f);output.Write(0f);output.Write(0f);output.Write(1f);
            output.Write(1f);output.Write(0f);output.Write((float)i);I(1-i,0,-1);
        }
        I(2,2,1);U(0,0);I(0);U(1);I(2,3);int indices=At();U(0,1,2);
        I(0,2);U(0,1);I(0,1,0);int cpu=At();I(0,0,2);U(1,0);I(1,2,2,0,3,1);
        U(0,1,0,65535);I(2);output.Write(new byte[]{0,1});int bulk=At();I(0,0,0,0);
        int flag=At();I(0,32,3);int gpu=At();
        for(int i=0;i<3;i++){
            output.Write(2f);output.Write(-1f);output.Write((float)i);
            output.Write(new byte[]{255,128,128,0,128,128,255,255});
            output.Write(new byte[]{0,1,0,0});
            output.Write(i==0?new byte[]{255,0,0,0}:new byte[]{201,54,0,0});
            U(0xb400,0x3c00);
        }
        int end=At();output.Write(new byte[]{1,2,3,4});
        byte[] bytes=data.ToArray();
        SkeletalMeshLod Read(byte[] b)=>new(b,0,["Root"],new(576,21,false));
        var mesh=Read(bytes);
        Require(mesh.BoundHeader.Span.SequenceEqual(bytes.AsSpan(bounds,table-bounds))&&mesh.BoundKeys is [0,1],"576 bound records");
        Require(mesh.Bones.Length==2&&mesh.Bones[1].Parent==0&&mesh.BoneExtraWords is [uint.MaxValue,uint.MaxValue],"576 skeleton links");
        Require(mesh.CpuVertex(1).IsEmpty&&mesh.VertexOffset==gpu&&mesh.Stride==32&&mesh.StreamFlags is [0],"576 stripped stream");
        Require(mesh.Indices is [0,1,2]&&mesh.Triangles==1&&mesh.Vertices==3&&mesh.Materials is [-1],"576 topology");
        Require(mesh.Position(2)==new System.Numerics.Vector3(2,-1,2)&&mesh.UV(0)==new System.Numerics.Vector2(-.25f,1),"576 vertex ordering");
        Require(mesh.PackedTangent(0)[0]==255&&mesh.PackedNormal(0)[2]==255,"576 tangent frame");
        Require(mesh.Weight(0,0)==255&&mesh.Weight(1,1)==54&&mesh.Joint(0,0)==1&&mesh.Joint(1,1)==0,"576 palette remap");
        Require(mesh.LodEnd==end&&mesh.DeclaredLods==2&&mesh.UnparsedTail.Span.SequenceEqual(bytes.AsSpan(end)),"576 preserves later payloads");
        void Bad(int field,int value,string why)=>Reject(()=>Read(Change(bytes,field,value)),"576 "+why);
        Bad(bounds,0x7fc00000,"bad bound value");Bad(bounds+4,int.MaxValue,"bounds overrun");
        Bad(bounds+8,-1,"negative bound key");Bad(bounds+8,2,"bound outside skeleton");
        Bad(bounds+36,0,"duplicate bound");Bad(bounds+12,0x7f800000,"infinite bound vector");
        Bad(skeleton+52+44,1,"joint cycle");Bad(indices,3,"index outside vertices");
        Bad(cpu,1,"unverified CPU layout");Bad(bulk,1,"unknown point bulk");
        Bad(flag,1,"unknown flags");Bad(flag+4,40,"stride");Bad(flag+8,2,"GPU population");
        Bad(gpu,0x7fc00000,"nonfinite vertex");Bad(gpu+20,2,"joint out of palette");Bad(gpu+24,245,"bad weights");
        Bad(gpu+28,0x7c00,"half infinity");
        Reject(()=>Read(bytes[..(end-1)]),"576 missing final byte");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Root"],new(576,20,false)),"576 neighboring licensee");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Root"],new(576,21,true)),"576 unsupported endian");
    }
}
