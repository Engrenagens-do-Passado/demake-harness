using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static partial class Program {
    static void Skin740(){CheckSkin740(1);CheckSkin740(2);}

    static void CheckSkin740(int sets){
        using var data=new MemoryStream();using var w=new BinaryWriter(data);
        int At()=>(int)data.Position;
        void I(params int[] words){foreach(int value in words)w.Write(value);}
        void H(params ushort[] words){foreach(ushort value in words)w.Write(value);}
        w.Write(new byte[28]);I(2,-1,2);w.Write(new byte[24]);I(3);
        int bones=At();
        for(int bone=0;bone<3;bone++){
            I(0,bone*2,17+bone);w.Write(0f);w.Write(0f);w.Write(0f);w.Write(1f);
            w.Write(bone+.25f);w.Write((float)-bone);w.Write(2f);I(bone==0?2:0,0,unchecked((int)(0xdeadbeefu+(uint)bone)));
        }
        I(2,2);int lod=At();I(2);int firstSection=At();
        H(0,0);I(0);H(1);w.Write((byte)0x7a);
        H(1,1);I(3);H(1);w.Write((byte)0x55);
        int indexHeader=At();I(2,6);int indices=At();H(2,0,1,5,3,4);
        I(3);int active=At();H(1,0,2);I(2);
        int chunk0=At();I(0,0,0,3);int palette=At();H(2,0,1);I(1,2,4);
        int chunk1=At();I(3,0,0,3);H(1,2,0);I(0,4,4);
        I(0,7,3);int required=At();w.Write(new byte[]{2,0,1});
        int bulk=At();I(0,0,0,0x12345678);
        int flags=At();I(sets,sets,0,1);int bounds=At();
        foreach(float v in new float[]{1,1,1,0,0,0})w.Write(v);
        I(28+4*sets,7);int gpu=At();
        for(int vertex=0;vertex<7;vertex++){
            w.Write(new byte[]{255,128,127,33,128,127,255,44,0,1,2,0,100,75,50,30});
            w.Write(vertex+.25f);w.Write(-.5f);w.Write(2f);
            H(0x3800,0xbc00);if(sets==2)H(0xb400,0x3e00);
        }
        int end=At();w.Write(new byte[]{0x91,0x80,0xfe});byte[] bytes=data.ToArray(),before=bytes.ToArray();
        CheckSkin801(bytes,bones-4,gpu,sets);
        SkeletalMeshLod Read(byte[] raw)=>new(raw,0,["Joint"],new(740,26,false));
        var mesh=Read(bytes);
        Require(mesh.Bones.Length==3&&mesh.Bones[1].Name==new NativeName(0,2,"Joint_1")&&mesh.Bones[2].Parent==0,
            "740 numbered names and parent links");
        Require(mesh.BoneExtraWords is [0xdeadbeefu,0xdeadbef0u,0xdeadbef1u]&&mesh.ChildCountDifferences.Length==0,
            "740 extension words and declared hierarchy preserved");
        Require(mesh.SectionBytes is [0x7a,0x55]&&mesh.Sections is [{Material:0,Chunk:0,FirstIndex:0,Triangles:1},{Material:1,Chunk:1,FirstIndex:3,Triangles:1}],
            "740 eleven-byte section records include their original extra byte");
        Require(mesh.Indices is [2,0,1,5,3,4]&&mesh.IndexOffset==indices&&mesh.Vertices==7&&mesh.Triangles==2,
            "740 primary indices and unused seventh vertex retained");
        Require(mesh.CpuVertex(0).IsEmpty&&mesh.Chunks is [{RigidVertices:1,SoftVertices:2},{FirstVertex:3,SoftVertices:4}],
            "740 stripped CPU arrays and logical populations remain distinct");
        Require(mesh.ActiveBones is [1,0,2]&&mesh.RequiredBones is [2,0,1]&&mesh.Materials is [-1,2],"740 original metadata order");
        Require(mesh.Joint(0,0)==2&&mesh.Joint(4,0)==1&&mesh.Weight(0,0)==100&&mesh.Weight(6,3)==30,"740 every palette and fourth weight");
        Require(mesh.Position(6)==new System.Numerics.Vector3(6.25f,-.5f,2)&&mesh.PackedTangent(1)[3]==33&&mesh.PackedNormal(1)[3]==44,
            "740 source coordinates and all packed basis bytes");
        Require(mesh.TextureCoordinateCount==sets&&mesh.Stride==28+4*sets&&mesh.UV(0)==new System.Numerics.Vector2(.5f,-1),"740 declared UV population and precision");
        if(sets==2)Require(mesh.UV(6,1)==new System.Numerics.Vector2(-.25f,1.5f),"740 additional authored UV never discarded");
        Require(mesh.LodStart==lod&&mesh.VertexOffset==gpu&&mesh.LodEnd==end&&mesh.DeclaredLods==2&&
            mesh.UnparsedTail.Span.SequenceEqual(bytes.AsSpan(end))&&mesh.RawExport.Span.SequenceEqual(before)&&bytes.SequenceEqual(before),
            "740 exact export, GPU boundary, opaque further LODs and immutable input");
        void Bad(int offset,int value,string why)=>Reject(()=>Read(Change(bytes,offset,value)),"740 "+why);
        byte[] Byte(int offset,byte value){var raw=bytes.ToArray();raw[offset]=value;return raw;}
        Bad(bones+24,0,"zero reference quaternion");Bad(bones+52+44,1,"bone parent cycle");
        Bad(lod,0,"empty sections");Bad(firstSection+4,1,"section index alignment");
        Reject(()=>Read(Byte(firstSection,2)),"740 material outside table");
        Bad(indexHeader,4,"unsupported index width");Bad(indices,7,"index outside all source vertices");
        Bad(active,3,"active bone outside skeleton");Reject(()=>Read(Byte(required,3)),"740 required bone outside skeleton");
        Bad(palette,3,"palette outside skeleton");Bad(chunk0+4,1,"non-stripped CPU variant");Bad(chunk1,2,"overlapping chunks");
        Bad(bulk,1,"non-inline point bulk");Bad(flags,3,"unverified UV count");Bad(flags+4,sets==1?2:1,"UV count copies disagree");
        Bad(bounds,0,"unsupported position bounds");Bad(gpu-8,40,"wrong vertex stride");Bad(gpu-4,6,"GPU population differs");
        Bad(gpu+16,0x7f800000,"infinite source position");
        Reject(()=>Read(Byte(gpu+8,3)),"740 local joint outside palette");Reject(()=>Read(Byte(gpu+12,99)),"740 weight sum");
        Bad(gpu+28,0x7c00,"nonfinite first UV");if(sets==2)Bad(gpu+32,0x7e00,"nonfinite additional UV");
        Reject(()=>Read(bytes[..(end-1)]),"740 truncated last source vertex");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Joint"],new(740,25,false)),"740 neighboring licensee");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Joint"],new(741,26,false)),"740 neighboring engine version");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Joint"],new(740,26,true)),"740 unverified byte order");
    }
}
