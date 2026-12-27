using System.Buffers.Binary;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void RareSkinTests(Action<bool> check)
    {
        byte[] data=new byte[508],gpu=new byte[160];
        void Put(int p,int x)=>BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(p),x);
        void Word(int p,uint x)=>BinaryPrimitives.WriteUInt32BigEndian(gpu.AsSpan(p),x);
        void Reject()
        {
            try { _=RareSkin(data,gpu,3); check(false); }
            catch(InvalidDataException){check(true);}
        }
        // A palette above a single 20-byte stream. Three vertices and one triangle.
        Put(20,176);Put(180,192);
        Put(192,0x05010001);Put(196,224);Put(204,176);Put(208,0x20002);Put(212,216);Put(216,0x10002);
        Put(224,0x01010002);Put(228,264);Put(236,192);Put(248,1);Put(252,256);
        Put(264,0x02010003);Put(268,308);Put(276,224);Put(280,0x1ff00);Put(288,3);Put(292,296);
        Put(296,64);Put(300,60);Put(304,20<<16);
        Put(308,0x06010004);Put(320,264);Put(328,3);Put(332,1);Put(340,3);Put(348,128);
        Word(0,1);Word(12,0x80000);Word(16,0x390a88);Word(20,5);
        Word(24,0x80000);Word(28,0x060b08);Word(32,0x305);
        Word(36,0x80000);Word(40,0x1f0b01);Word(44,0x405);
        for(int i=0;i<3;i++){Word(76+20*i,0xcccc0100);Word(80+20*i,0x3a003400);}
        Word(128,1);Word(132,0x20000);
        var stream=RareSkin(data,gpu,3).Single();
        check(stream.DrawLengths.SequenceEqual(new[]{3}));
        check(stream.Weights.Length==3 && stream.Indices.SequenceEqual(new uint[]{0,1,2}));
        check(stream.Weights.All(w=>w.Length==2 && w[0]==new RareInfluence(1,.75f) && w[1]==new RareInfluence(2,.25f)));
        Word(76,0xcccc0102);Reject();Word(76,0xcccc0100);
        Word(80,0x3a003800);Reject();Word(80,0x3a003400);
        Put(216,0x10003);Reject();Put(216,0x10002);
        Word(28,0x060688);Reject();Word(28,0x060b08);
        // Second palette entry uses auxiliary group 3, bound to joint 2.
        Put(20,0);Put(24,176);Put(52,3);Put(108,436);Put(112,1);Put(116,4);
        Put(208,0x20001);Put(216,0x10003);Put(436,2);Put(440,3);
        Put(444,0x40400000);Put(456,0x40000000);Put(468,0x40000000);Put(480,0x40800000);
        RareAnimation.Joint[] pose=[new(-1,default,default),new(0,default,default),new(0,new(1,0,0),new(1,0,0))];
        Reject();
        var extra=RareSkin(data,gpu,3,pose).Single();
        check(extra.Weights.All(w=>w.SequenceEqual(stream.Weights[0])));
        foreach(int bad in new[]{52,108,112,116,216,436,440,444,456,468,480})
        {
            int saved=BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(bad));
            Put(bad,int.MaxValue);
            try { _=RareSkin(data,gpu,3,pose);check(false); }
            catch(InvalidDataException){check(true);}
            Put(bad,saved);
        }
        var vb=new RareBuffer(64,3,20,12,[],0,0);
        check(RareSecondaryUv(gpu,vb,20)==null);
        Word(28,0x1f0b01);
        check(RareSecondaryUv(gpu,vb,20) is [.75f,.25f,.75f,.25f,.75f,.25f]);
        Word(80,0x7c003400);
        try { _=RareSecondaryUv(gpu,vb,20);check(false); }
        catch(InvalidDataException){check(true);}
    }
}
