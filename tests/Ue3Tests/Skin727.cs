using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static partial class Program {
    static void Skin727(){CheckSkin727(1);CheckSkin727(2);}

    static void CheckSkin727(int sets){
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
        H(0,0);I(0);I(1);
        H(1,1);I(3);I(1);
        int indexHeader=At();I(2,6);int indices=At();H(2,0,1,5,3,4);
        I(3);int active=At();H(1,0,2);I(2);
        int chunk0=At();I(0,0,0,3);int palette=At();H(2,0,1);I(1,2,4);
        int chunk1=At();I(3,0,0,3);H(1,2,0);I(0,4,4);
        I(0,7,3);int required=At();w.Write(new byte[]{2,0,1});
        int bulk=At();I(0,0,0,0x12345678);
        int streamPrefix=At();I(0);int flags=At();I(sets,sets,0,1);int bounds=At();
        foreach(float v in new float[]{1,1,1,0,0,0})w.Write(v);
        I(28+4*sets,7);int gpu=At();
        for(int vertex=0;vertex<7;vertex++){
            w.Write(new byte[]{255,128,127,33,128,127,255,44,0,1,2,0,100,75,50,30});
            w.Write(vertex+.25f);w.Write(-.5f);w.Write(2f);
            H(0x3800,0xbc00);if(sets==2)H(0xb400,0x3e00);
        }
        int end=At();w.Write(new byte[]{0x91,0x80,0xfe});byte[] bytes=data.ToArray(),before=bytes.ToArray();
        SkeletalMeshLod Read(byte[] raw)=>new(raw,0,["Joint"],new(727,75,false));
        var mesh=Read(bytes);
        var packaged=Skin727Package(Change(bytes,36,0));
        var fromPackage=new SkeletalMeshPackage("Synthetic727.xxx",packaged).Read(1);
        Require(fromPackage.Vertices==mesh.Vertices&&fromPackage.Bones[1].Name==mesh.Bones[1].Name&&fromPackage.RawExport.Span[12..].SequenceEqual(Change(bytes,36,0)),"727 package tables and tagged boundary reach the same native stream");
        Reject(()=>new SkeletalMeshPackage("bad",Skin727Package(bytes)).Read(1),"727 signed material outside table");
        Reject(()=>new SkeletalMeshPackage("bad",Skin727Package(Change(bytes,36,0),"StaticMesh")).Read(1),"727 wrong export class");
        Reject(()=>new SkeletalMeshPackage("bad",Change(packaged,4,76<<16|727)),"727 package neighboring revision");
        Require(mesh.Bones.Length==3&&mesh.Bones[1].Name==new NativeName(0,2,"Joint_1")&&mesh.Bones[2].Parent==0,
            "727 numbered names and parent links");
        Require(mesh.BoneExtraWords is [0xdeadbeefu,0xdeadbef0u,0xdeadbef1u]&&mesh.ChildCountDifferences.Length==0,
            "727 extension words and declared hierarchy preserved");
        Require(mesh.SectionBytes.Length==0&&mesh.Sections is [{Material:0,Chunk:0,FirstIndex:0,Triangles:1},{Material:1,Chunk:1,FirstIndex:3,Triangles:1}],
            "727 twelve-byte section records retain full triangle counts");
        Require(mesh.Indices is [2,0,1,5,3,4]&&mesh.IndexOffset==indices&&mesh.Vertices==7&&mesh.Triangles==2,
            "727 primary indices and unused seventh vertex retained");
        Require(mesh.CpuVertex(0).IsEmpty&&mesh.Chunks is [{RigidVertices:1,SoftVertices:2},{FirstVertex:3,SoftVertices:4}],
            "727 stripped CPU arrays and logical populations remain distinct");
        Require(mesh.ActiveBones is [1,0,2]&&mesh.RequiredBones is [2,0,1]&&mesh.Materials is [-1,2],"727 original metadata order");
        Require(mesh.Joint(0,0)==2&&mesh.Joint(4,0)==1&&mesh.Weight(0,0)==100&&mesh.Weight(6,3)==30,"727 every palette and fourth weight");
        Require(mesh.Position(6)==new System.Numerics.Vector3(6.25f,-.5f,2)&&mesh.PackedTangent(1)[3]==33&&mesh.PackedNormal(1)[3]==44,
            "727 source coordinates and all packed basis bytes");
        Require(mesh.TextureCoordinateCount==sets&&mesh.Stride==28+4*sets&&mesh.UV(0)==new System.Numerics.Vector2(.5f,-1),"727 declared UV population and precision");
        if(sets==2)Require(mesh.UV(6,1)==new System.Numerics.Vector2(-.25f,1.5f),"727 additional authored UV never discarded");
        Require(mesh.LodStart==lod&&mesh.VertexOffset==gpu&&mesh.LodEnd==end&&mesh.DeclaredLods==2&&
            mesh.UnparsedTail.Span.SequenceEqual(bytes.AsSpan(end))&&mesh.RawExport.Span.SequenceEqual(before)&&bytes.SequenceEqual(before),
            "727 exact export, GPU boundary, opaque further LODs and immutable input");
        void Bad(int offset,int value,string why)=>Reject(()=>Read(Change(bytes,offset,value)),"727 "+why);
        byte[] Byte(int offset,byte value){var raw=bytes.ToArray();raw[offset]=value;return raw;}
        Bad(bones+24,0,"zero reference quaternion");Bad(bones+52+44,1,"bone parent cycle");
        Bad(lod,0,"empty sections");Bad(firstSection+4,1,"section index alignment");
        Reject(()=>Read(Byte(firstSection,2)),"727 material outside table");
        Bad(indexHeader,4,"unsupported index width");Bad(indices,7,"index outside all source vertices");
        Bad(active,3,"active bone outside skeleton");Reject(()=>Read(Byte(required,3)),"727 required bone outside skeleton");
        Bad(palette,3,"palette outside skeleton");Bad(chunk0+4,1,"non-stripped CPU variant");Bad(chunk1,2,"overlapping chunks");
        Bad(streamPrefix,1,"unverified stream prefix");Bad(bulk,1,"non-inline point bulk");Bad(flags,3,"unverified UV count");Bad(flags+4,sets==1?2:1,"UV count copies disagree");
        Bad(bounds,0,"unsupported position bounds");Bad(gpu-8,40,"wrong vertex stride");Bad(gpu-4,6,"GPU population differs");
        Bad(gpu+16,0x7f800000,"infinite source position");
        Reject(()=>Read(Byte(gpu+8,3)),"727 local joint outside palette");Reject(()=>Read(Byte(gpu+12,99)),"727 weight sum");
        Bad(gpu+28,0x7c00,"nonfinite first UV");if(sets==2)Bad(gpu+32,0x7e00,"nonfinite additional UV");
        Reject(()=>Read(bytes[..(end-1)]),"727 truncated last source vertex");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Joint"],new(727,74,false)),"727 neighboring licensee");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Joint"],new(728,75,false)),"727 neighboring engine version");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Joint"],new(727,75,true)),"727 unverified byte order");
        for(int length=0;length<end;length++)Reject(()=>Read(bytes[..length]),"727 truncated native byte "+length);
    }

    static byte[] Skin727Package(byte[] native,string kind="SkeletalMesh"){
        // Independent synthetic package; no private names, extracted bytes, or installation paths.
        string[] names=["Joint","None","Core","Class",kind,"Example"];
        using var s=new MemoryStream();using var w=new BinaryWriter(s);
        const int start=125;w.Write(new byte[start]);
        foreach(string name in names){w.Write(name.Length+1);w.Write(System.Text.Encoding.Latin1.GetBytes(name+"\0"));w.Write(0L);}
        int imports=(int)s.Position;foreach(int n in new[]{2,0,3,0,0,4,0})w.Write(n);
        int exports=(int)s.Position;int payload=exports+48;
        foreach(int n in new[]{-1,0,0,5,0,0,0,0,native.Length+12,payload,1,0})w.Write(n);
        w.Write(0);w.Write(1);w.Write(0);w.Write(native);
        s.Position=0;w.Write(PackageVersion.Tag);w.Write(75<<16|727);w.Write(start);w.Write(payload);w.Write(5);w.Write("None\0"u8);w.Write(0);
        foreach(int n in new[]{names.Length,start,1,exports,1,imports,payload})w.Write(n);
        s.Position=77;w.Write(1);w.Write(1);w.Write(names.Length);
        return s.ToArray();
    }
}
