using helengine.demake.unreal3;

internal static partial class Program {
    static void Skin536() { CheckSkin536(1);CheckSkin536(3); }
    static void CheckSkin536(int sets) {
        using var stream=new MemoryStream();
        using var w=new BinaryWriter(stream);
        int At()=>(int)stream.Position;
        void I(params int[] a){foreach(int value in a)w.Write(value);}
        void H(params ushort[] a){foreach(ushort value in a)w.Write(value);}
        I(sets);w.Write(new byte[28]);I(1,-1);w.Write(new byte[24]);I(2);
        for(int i=0;i<2;i++){
            I(0,i,0);w.Write(0f);w.Write(0f);w.Write(0f);w.Write(1f);
            w.Write((float)i);w.Write(0f);w.Write(0f);I(1-i,0,-1);
        }
        I(2,1,1);H(0,0);I(0);H(1);I(2,3);int indices=At();H(0,1,2);
        I(0,2);H(0,1);I(0,1,0,1);
        void Basis(int i){
            w.Write((float)i);w.Write(-2f);w.Write(1f);
            w.Write(new byte[]{128,128,255,128});
        }
        void Weights()=>w.Write(new byte[]{1,0,0,0,191,64,0,0});
        int cpu=At();
        for(int i=0;i<3;i++){
            if(i==1)I(2);
            Basis(i);
            w.Write(new byte[]{128,255,128,0,255,128,128,0});
            w.Write(1.0009f);w.Write(-0.25f);
            w.Write(0f);w.Write(-.5f);w.Write(1f);w.Write(0f);
            if(i==0)w.Write((byte)1);else Weights();
        }
        I(2);H(0,1);I(1,2,2,0,3,0,2);
        w.Write(new byte[]{0,1});I(0,0,0,0);
        int flags=At();I(sets,0,28+sets*4,3);
        int gpu=At();
        for(int i=0;i<3;i++){
            Basis(i);
            w.Write(new byte[]{255,128,128,255});
            if(i==0)w.Write(new byte[]{1,0,0,0,255,0,0,0});else Weights();
            H(0x3c00,0xb400);
            if(sets==3)H(0,0xb800,0x3c00,0);
        }
        int end=At();w.Write(new byte[]{81,9});
        var bytes=stream.ToArray();
        SkeletalMeshLod Read(byte[] data)=>new(data,0,["Joint"],new(536,43,false));
        var rig=Read(bytes);
        Require(rig.Bones.Length==2&&rig.BoneExtraWords is [uint.MaxValue,uint.MaxValue]&&rig.ChildCountDifferences.Length==0,"536 bones");
        Require(rig.Position(2).X==2f&&rig.VertexOffset==gpu&&rig.Indices is [0,1,2]&&rig.Triangles==1,"536 geometry");
        Require(rig.Joint(1,0)==1&&rig.Weight(1,1)==64&&rig.Joint(0,0)==1&&rig.Weight(0,0)==255,"536 skin");
        Require(rig.CpuVertex(0).Span.SequenceEqual(bytes.AsSpan(cpu,49))&&rig.CpuVertex(2).Span.SequenceEqual(bytes.AsSpan(cpu+49+4+56,56)),"536 CPU layout");
        Require(rig.UV(0).X==1f&&rig.UV(1).Y==-.25f&&(float)(Half)1.0009f!=1f,"536 UV truncation");
        Require(rig.TextureCoordinateCount==sets&&rig.Stride==28+4*sets,"536 channel count");
        if(sets==3)Require(rig.UV(2,1).Y==-.5f&&rig.UV(1,2).X==1f,"536 additional UV pairs");
        try{rig.UV(0,sets);throw new Exception("UV outside vertex.");}catch(ArgumentOutOfRangeException){}
        Require(rig.LodEnd==end&&rig.UnparsedTail.Span.SequenceEqual(bytes.AsSpan(end))&&rig.RawExport.Span.SequenceEqual(bytes),"536 tail");
        void Corrupt(int at,string label){var bad=bytes.ToArray();bad[at]^=1;Reject(()=>Read(bad),label);}
        if(sets==3)Corrupt(gpu+39,"536 last UV");
        Corrupt(0,"536 prefix");Corrupt(indices+4,"536 index");
        Corrupt(cpu,"536 position");Corrupt(cpu+12,"536 tangent");Corrupt(cpu+20,"536 normal");
        Corrupt(cpu+48,"536 rigid influence");Corrupt(cpu+49+4+48,"536 soft influence");
        Corrupt(flags,"536 texture sets");Corrupt(flags+4,"536 texture format");
        Corrupt(gpu+24,"536 rigid weight");Corrupt(gpu+28,"536 mismatch UV");
        Reject(()=>Read(Change(bytes,cpu+24,0x7fc00000)),"536 NaN in original UV");
        Reject(()=>Read(bytes[..(end-1)]),"536 truncation");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Joint"],new(536,44,false)),"Other licensee");
        Reject(()=>new SkeletalMeshLod(bytes,0,["Joint"],new(536,43,true)),"Other endian");
    }
}
