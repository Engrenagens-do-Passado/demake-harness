using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void RareAnimationTests(Action<bool> check)
    {
        byte[] Make(bool later)
        {
            var b=new byte[later?408:360];
            void Int(int p,int v)=>BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(p),v);
            void Real(int p,float v)=>BinaryPrimitives.WriteSingleBigEndian(b.AsSpan(p),v);
            (later?"animation\u000019.12.06.0036\u0000"u8:"animation\u000004.05.05.003P\u0000"u8).CopyTo(b);
            int p=later?96:72, table=p+28,quant=table+(later?40:36),flags=quant+72;
            Real(28,2f/60); Int(32,1<<16 | 2);Int(36,p);
            if(later)
            {
                Int(64,300);
                "pose"u8.CopyTo(b.AsSpan(300));
                "19.12.06.0036\0"u8.CopyTo(b.AsSpan(310));
                Int(324,1);Int(352,356);
                b.AsSpan(380,16).Fill(0xcd);
                Int(396,-1<<16 | 1);
                Int(400,-1<<16);
            }
            else {Int(44,300);Int(324,-1<<16 | 65535);}
            "QUAT_BITSTREAM32\u0000"u8.CopyTo(b.AsSpan(p));
            Int(p+24,table);Real(table,1);Int(table+4,quant);Int(table+8,quant+36);Int(table+12,flags);
            Int(table+16,flags+4); Int(table+20,flags+16);Int(table+24,12<<16 | 4);Int(table+28,2<<16 | 9);
            if(later){Int(table+32,12<<16 | 1);Int(table+36,2<<16 | 256);}
            for(int a=0;a<9;a++){Real(quant+4*a,a<3?.125f:1);Real(quant+36+4*a,a>=6?1:0);}
            b[flags]=0x92; b[flags+1]=0xc0;
            Int(flags+4,2);Int(flags+8,-1);Int(flags+12,3);
            b[flags+16]=3;b[flags+17]=6;
            // Two 16-bit frames. X uses four bits and Y crosses the byte boundary.
            Int(flags+20,(0x127<<16) | 0x412);
            return b;
        }
        foreach(bool later in new[]{false,true})
        {
            byte[] b=Make(later);
            var clip=new RareAnimation(b);
            check(clip.FrameCount==2 && clip.JointCount==1 && clip.ChannelCount==3);
            check(clip.Skeleton[0].Parent==-1);
            var output=new RareAnimation.Sample[1];
            clip.Decode(0,output);
            check(output[0].Translation==new Vector3(1,68,0) && output[0].Scale==Vector3.One);
            check(MathF.Abs(output[0].Rotation.X-.25f)<1e-6f && MathF.Abs(output[0].Rotation.Length()-1)<1e-6f);
            clip.Decode(1,output);
            check(output[0].Translation==new Vector3(6,21,0));
            try { clip.Decode(2,output); check(false); } catch(ArgumentOutOfRangeException){ check(true); }
            foreach(int bad in new[]{0,39,later?96:72,later?152:128,later?252:224})
            {
                var copy=(byte[])b.Clone();copy[bad]=255;
                try { _=new RareAnimation(copy);check(false); }catch(InvalidDataException){check(true);}
            }
            if(later)
            {
                foreach(var (bad,value) in new[]{(64,255),(300,0),(327,2),(352,255),(397,0),(403,1),(368,65)})
                {
                    var copy=(byte[])b.Clone();copy[bad]=(byte)value;
                    try { _=new RareAnimation(copy);check(false); }catch(InvalidDataException){check(true);}
                }
                try { _=new RareAnimation(b[..407]); check(false); }catch(InvalidDataException){check(true);}
            }
            try { _=new RareAnimation(b[..220]); check(false); }catch(InvalidDataException){check(true);}
        }
    }
}
