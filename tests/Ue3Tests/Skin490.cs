using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static partial class Program {
    static void Skin490(string root) {
        const int name=27;
        using var stream=new MemoryStream();
        using var w=new BinaryWriter(stream);
        int Offset()=>(int)stream.Position;
        void Words(params int[] words){foreach(int value in words)w.Write(value);}
        void Shorts(params ushort[] words){foreach(ushort value in words)w.Write(value);}
        Words(0,0,0); // network prefix and None
        w.Write(new byte[28]);Words(1,-1);w.Write(new byte[24]);
        Words(2);
        int firstBone=Offset();
        for(int b=0;b<2;b++){
            Words(name,b*2,21);
            w.Write(0f);w.Write(0f);w.Write(0f);w.Write(1f);
            w.Write(1f);w.Write(2.5f);w.Write(-3f);
            Words(1-b,0);
        }
        Words(2,1);
        int start=Offset();Words(2);
        for(ushort i=0;i<2;i++){Shorts(0,i);Words(i*3);Shorts(1);}
        Words(2,6);int indices=Offset();Shorts(0,1,2,3,4,5);
        Words(0,2);int active=Offset();Shorts(0,1);Words(2);w.Write((ushort)0);
        Words(2);
        int firstChunk=Offset();
        for(int k=0;k<2;k++){
            Words(3*k,1);w.Write(new byte[33]);Words(2);w.Write(new byte[80]);
            Words(2);Shorts((ushort)k,(ushort)(1-k));Words(1,2,2);
        }
        Words(0,6,0,2);int required=Offset();w.Write(new byte[]{0,1});
        int bulk=Offset();Words(0,0,0,0,40,6);
        int vertices=Offset();
        for(int v=0;v<6;v++){
            w.Write((float)v);w.Write(0f);w.Write(-1f);
            w.Write(new byte[12]);w.Write(0.25f);w.Write(-0.5f);
            w.Write(new byte[]{0,1,0,1,200,55,0,0});
        }
        int end=Offset();w.Write(new byte[]{17,22,31});
        var bytes=stream.ToArray();
        SkeletalMeshLod Parse(byte[] data)=>new SkeletalMeshPackage("Synthetic.pkg",TaggedFixture(data,"SkeletalMesh")).Read(1);
        var rig=Parse(bytes);
        Require(rig.Bones.Length==2 && rig.Bones[1].Name==new NativeName(27,2,"Bone_1") &&
            rig.Bones[0].Parent==0 && rig.Bones[1].Translation.Y==2.5f,"Preserve serialized skeleton data");
        Require(rig.Chunks.Length==2 && rig.Sections.Length==2 && rig.Vertices==6 && rig.Triangles==2 &&
            rig.Joint(0,0)==0 && rig.Joint(3,0)==1 && rig.Joint(4,1)==0 && rig.Vertex(0)[37]==55,"Local joint palettes");
        Require(rig.LodStart==start && rig.LodEnd==end && rig.IndexOffset==indices && rig.VertexOffset==vertices &&
            rig.Position(5).X==5 && rig.UV(2).Y==-0.5f && rig.Indices[0]==0 && rig.Indices[5]==5 &&
            rig.RawExport.Span.SequenceEqual(bytes) && rig.UnparsedTail.Span.SequenceEqual(bytes.AsSpan(end)),"Lossless raw export, offsets and winding");
        Reject(()=>Parse(bytes[..(end-1)]),"Short GPU buffer");
        void Bad(int at,int value,string reason)=>Reject(()=>Parse(Change(bytes,at,value)),reason);
        Bad(44,1_000_000,"Bad signed material reference");
        Bad(firstBone,28,"Invalid name");
        Bad(firstBone+4,-1,"Negative name suffix");
        Bad(firstBone+44,1,"Invalid root parent");
        Bad(firstBone+92,1,"Self parent");
        Bad(firstBone+40,-1,"Invalid child count");
        var inconsistent=Parse(Change(bytes,firstBone+40,0));
        Require(inconsistent.Bones[0].Children==0 && inconsistent.Bones[1].Parent==0 &&
            inconsistent.ChildCountDifferences is [{Bone:0,Declared:0,ParentLinks:1}],
            "Report contradictory authored counts without rewriting the hierarchy");
        Require(rig.DeclaredDepth==2 && rig.ActiveBones is [0,1] && rig.RequiredBones is [0,1] &&
            rig.ChildCountDifferences.Length==0,"Keep active and required bone lists");
        Bad(active,2,"Invalid active bone");
        var badRequired=bytes.ToArray();badRequired[required]=2;
        Reject(()=>Parse(badRequired),"Invalid required bone");
        Bad(firstBone+12,0x7f800000,"Nonfinite rotation");
        Bad(start,0,"No sections");
        Bad(start+8,3,"Section overlap");
        Bad(start+4,1<<16,"Section uses wrong chunk");
        Bad(indices,8,"Index outside stream");
        Bad(firstChunk,1,"Overlapping chunks");
        Bad(firstChunk+4,int.MaxValue,"Unbounded rigid vertex count");
        Bad(firstChunk+4+4+33+4+80+4,2,"Invalid global palette entry");
        Bad(firstChunk+4+4+33+4+80+4+4,0,"Rigid count differs from serialized vertices");
        var emptyMaterials=bytes[..44].Concat(bytes[48..]).ToArray();
        emptyMaterials=Change(emptyMaterials,40,0);
        BinaryPrimitives.WriteUInt16LittleEndian(emptyMaterials.AsSpan(start),255);
        BinaryPrimitives.WriteUInt16LittleEndian(emptyMaterials.AsSpan(start+10),255);
        var sentinel=Parse(emptyMaterials);
        Require(sentinel.Materials.Length==0 && sentinel.Sections.All(s=>s.Material==255) && sentinel.Triangles==2,
            "Empty material table preserves explicit 255 sections");
        emptyMaterials[start]=254;
        Reject(()=>Parse(emptyMaterials),"Unsupported absent material reference");
        Bad(bulk+4,1<<30,"Point data overflow");
        Bad(bulk+16,32,"Wrong vertex stride");
        Bad(vertices+24,0x7fc00000,"Nonfinite UV");
        Bad(vertices+32,2,"Invalid local joint");
        Bad(vertices+36,255<<8|1,"Weight sum differs from 255");
        Reject(()=>new SkeletalMeshPackage("Bad.pkg",Change(TaggedFixture(bytes,"SkeletalMesh"),4,10<<16|490)),"Wrong licensee");
        Reject(()=>new SkeletalMeshPackage("Bad.pkg",TaggedFixture(bytes)).Read(1),"Wrong class");
        Reject(()=>new SkeletalMeshLod(bytes,12,["Bone"],new PackageVersion(490,9,true)),"Unknown byte order");
        var folder=Directory.CreateDirectory(Path.Combine(root,"skin-490")).FullName;
        File.WriteAllBytes(Path.Combine(folder,"Skin.pkg"),TaggedFixture(bytes,"SkeletalMesh"));
        Require(Check(0,"malha","--raiz",folder,"--arquivo","Skin.pkg","--classe","SkeletalMesh","--id","1")
            .Contains("bones=2"),"Skeletal CLI");
        Check(1,"malha","--raiz",folder,"--arquivo","Skin.pkg","--classe","Unexpected");
        Check(3,"malha","--raiz",folder,"--arquivo","Skin.pkg","--classe","AnimSet");
        using var tracks=new MemoryStream();
        using var writer=new BinaryWriter(tracks);
        foreach(int n in new[]{0,26,0,13,0,20,0,2,27,0,27,2,0,0})writer.Write(n);
        var channelBytes=tracks.ToArray();
        NativeName[] ReadTracks(byte[] input)=>new SkeletalMeshPackage("Tracks.pkg",TaggedFixture(input,"AnimSet")).ReadTrackNames(1);
        Require(ReadTracks(channelBytes) is [{Text:"Bone"},{Text:"Bone_1",Number:2}],"Track order and duplicate FName stem");
        Require(ReadTracks(new byte[12]).Length==0,"Absent track list");
        Reject(()=>ReadTracks(Change(channelBytes,28,5)),"Short track list");
        Reject(()=>ReadTracks(Change(channelBytes,32,28)),"Invalid track index");
        Reject(()=>ReadTracks(Change(channelBytes,36,-1)),"Invalid track suffix");
        Reject(()=>ReadTracks(Change(channelBytes,24,1)),"Indexed track property");
        File.WriteAllBytes(Path.Combine(folder,"Tracks.pkg"),TaggedFixture(channelBytes,"AnimSet"));
        Require(Check(0,"malha","--raiz",folder,"--arquivo","Tracks.pkg","--classe","AnimSet").Contains("tracks=2"),"Track CLI");
    }
}
