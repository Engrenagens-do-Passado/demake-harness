using helengine.demake.unreal3;

internal static partial class Program {
    static void AnimationKeys() {
        Navigation887Checks();
        static byte[] Ints(params int[] numbers)=>numbers.SelectMany(BitConverter.GetBytes).ToArray();
        var offsets=Ints(4,0,3,40,2);
        using var stream=new MemoryStream();
        using var w=new BinaryWriter(stream);
        foreach(float x in new[]{0f,10f,30f}){w.Write(x);w.Write(0f);w.Write(-x);}
        w.Write(new byte[]{0,1,4,0x55});
        for(int k=0;k<6;k++)w.Write((ushort)(k==5?65534:32767));
        w.Write(new byte[]{0,4,0x55,0x55});
        var clip=new AnimSequence("variable",1,5,"ACF_Fixed48NoW","AKF_VariableKeyLerp",offsets,stream.ToArray());
        var pose=clip.Sample(0,.5f);
        Require(Math.Abs(pose.Translation.X-50f/3)<1e-4f&&Math.Abs(pose.Rotation.Z-.70710678f)<1e-4f,"Variable key time and quaternion");
        Require(clip.Sample(0,1).Translation.X==30&&clip.Sample(0,1,true).Translation.X==0,"Loop boundary");
        var packed=new byte[48];
        Ints(3|0x8001<<16,0x4000).AsSpan(0,6).CopyTo(packed.AsSpan(36));
        Ints(2|0x8001<<16,0x4000).AsSpan(0,6).CopyTo(packed.AsSpan(42));
        var fixedMax=new AnimSequence("max",1,2,"ACF_Fixed48Max",null,Ints(4,0,1,12,2),packed);
        Require(fixedMax.Sample(0,0).Rotation.W==1&&fixedMax.Sample(0,1).Rotation.Z==1,"Packed max component");
        var keys32=new byte[44];
        BitConverter.GetBytes(.125f).CopyTo(keys32,12);
        BitConverter.GetBytes(.25f).CopyTo(keys32,24);
        BitConverter.GetBytes(.5f).CopyTo(keys32,28);
        BitConverter.GetBytes(.125f).CopyTo(keys32,32);
        Ints(1023<<21|1023<<10|511,2046<<21|2046<<10|1022).CopyTo(keys32,36);
        var ranged=new AnimSequence("ranges",1,2,"ACF_IntervalFixed32NoW",null,Ints(4,0,1,12,2),keys32);
        var first=ranged.Sample(0,0).Rotation;
        var last=ranged.Sample(0,1).Rotation;
        Require(Math.Abs(first.X-.125f)<.00001f&&first.Y==0&&first.Z==0&&
            Math.Abs(last.X-.375f)<.00001f&&Math.Abs(last.Y-.5f)<.00001f&&Math.Abs(last.Z-.125f)<.00001f,
            "11-11-10 interval compressed quaternion");
        foreach(var bad in new[]{stream.ToArray()[..^1],stream.ToArray()}){
            if(bad.Length==stream.Length)bad[37]=0;
            bool rejected=false;
            try{_=new AnimSequence("bad",1,5,"ACF_Fixed48NoW","AKF_VariableKeyLerp",offsets,bad);}
            catch(InvalidDataException){rejected=true;}
            Require(rejected,"Truncation or invalid timing");
        }
        // Single 13-bit signed channel. Frames 1 and 3 lack keys.
        byte[] edge=new byte[240];
        void Put(int at,int value)=>BitConverter.GetBytes(value).CopyTo(edge,at);
        Put(0,0x45413035);Put(4,BitConverter.SingleToInt32Bits(2));Put(12,0x200a0);
        Put(16,0x20005);Put(20,0x2000);Put(28,65536);Put(36,196608);
        Put(96,1);Put(116,0x20c003);Put(120,3);Put(130,64);Put(132,160);
        Put(140,192);Put(146,3);Put(148,4);Put(160,2);Put(164,2);
        Put(168,2);Put(172,9);edge[180]=0x40;edge[181]=0xc0;
        Put(192,2);Put(196,2);edge[208]=0xa5;edge[209]=0x88;
        var bridge=new EdgeRotationChannel(edge,5,2);
        Require(bridge.Track==1&&bridge.KeyCount==3&&bridge.Sample(0)==0&&
            bridge.Sample(1)==-2048f/4095&&bridge.Sample(.5f)==-1024f/4095&&
            bridge.Sample(4)==-2895f/4095,"EA05 single-channel sign, mask, timing and endpoints");
        foreach(int index in new[]{0,96,130,140,146,168,172,180,192}){
            byte[] bad=(byte[])edge.Clone();
            bad[index]^=(byte)(index==180?0x40:1);
            bool rejected=false;
            try{_=new EdgeRotationChannel(bad,5,2);}
            catch(InvalidDataException){rejected=true;}
            Require(rejected,"Invalid EA05 header, mask or block boundaries "+index);
        }
    }
}
