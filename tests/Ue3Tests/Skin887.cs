using helengine.demake.unreal3;

internal static partial class Program {
    static void Skin887() {
        using var stream=new MemoryStream();
        using var w=new BinaryWriter(stream);
        int At()=>(int)stream.Position;
        void I(params int[] a){foreach(var v in a)w.Write(v);}
        void H(params ushort[] a){foreach(var v in a)w.Write(v);}
        w.Write(new byte[28]);I(1,-1);w.Write(new byte[24]);
        I(4);int skeleton=At();
        for(int i=0;i<4;i++){
            I(0,i,0);w.Write(0f);w.Write(0f);w.Write(0f);w.Write(1f);
            w.Write(3f);w.Write(-1f);w.Write(0f);I(i==0?3:0,0,11+i);
        }
        I(2,1,1);H(0,0);I(0,1);w.Write((byte)0);
        int indexKind=At();I(1);w.Write((byte)2);I(2,3);
        int indices=At();H(2,0,1);I(4);H(0,1,2,3);
        I(1);int chunk=At();I(0,0,0,4);
        int palette=At();H(3,2,1,0);
        I(0,3,4,0,3,4);w.Write(new byte[]{0,1,2,3});
        I(0,0,0,1000);
        int flags=At();I(1,1,0,1);
        for(int j=0;j<6;j++)w.Write(j<3?1f:0f);
        I(32,3);int vertices=At();
        for(int v=0;v<3;v++){
            w.Write(new byte[]{255,128,127,0,128,127,255,255,0,1,2,3,100,75,50,30});
            w.Write((float)v);w.Write(0.5f);w.Write(-2f);
            H(0x3800,0xbc00);
        }
        int end=At();w.Write((byte)0x81);
        byte[] data=stream.ToArray();
        SkeletalMeshLod Read(byte[] bytes)=>new(bytes,0,["Joint"],new PackageVersion(887,41,false));
        var mesh=Read(data);
        Require(mesh.Bones[3].Name.Text=="Joint_2"&&mesh.BoneExtraWords.SequenceEqual(new uint[]{11,12,13,14})&&mesh.ChildCountDifferences.Length==0,"Later skeleton preserves all bones and extension words");
        Require(mesh.Indices.SequenceEqual(new ushort[]{2,0,1})&&mesh.Chunks[0].SoftVertices==3&&mesh.DeclaredDepth==2&&mesh.Owner(1)==0,"Later indices and vertex spans");
        Require(mesh.Position(2)==new System.Numerics.Vector3(2,.5f,-2)&&mesh.UV(0)==new System.Numerics.Vector2(.5f,-1),"Position and half UV");
        Require(mesh.Stride==32&&mesh.PackedTangent(0)[0]==255&&mesh.PackedNormal(1)[2]==255&&mesh.Joint(2,3)==0&&mesh.Weight(2,3)==30,"Later normals and influence 4");
        Require(mesh.PackedVertices.Span.SequenceEqual(data.AsSpan(vertices,96))&&mesh.UnparsedTail.Span.SequenceEqual(data.AsSpan(end)),"Lossless first LOD and tail");
        void Bad(int at,int word,string label)=>Reject(()=>Read(Change(data,at,word)),label);
        Bad(skeleton+24,0,"Zero reference quaternion");
        Bad(skeleton+52+44,2,"Later parent follows child");
        Bad(indexKind+4,0,"Bad index size");
        Bad(indices,4,"Bad vertex index");
        Bad(chunk,4,"Bad chunk range");
        Bad(palette,4,"Bone outside palette");
        Bad(flags+8,1,"Unsupported UV layout");
        Bad(vertices-8,40,"Legacy stride");
        Bad(vertices-4,2,"Missing GPU vertex");
        Bad(vertices+8,4,"Bad local joint");
        Bad(vertices+12,1,"Incomplete weights");
        Bad(vertices+16,0x7f800000,"Infinite position");
        Bad(vertices+28,0x7e00,"NaN in half UV");
        Reject(()=>Read(data[..(end-1)]),"Later vertex truncated");
        Reject(()=>new SkeletalMeshLod(data,0,["Joint"],new PackageVersion(887,42,false)),"Unknown 887 variant");
    }
}
