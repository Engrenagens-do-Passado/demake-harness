using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

/// <summary>Checked CAFF animation channels. Byte offsets are relative to a single .data part.
/// Channels are quaternion XYZ, translation XYZ and scale XYZ in source coordinates.</summary>
internal sealed class RareAnimation
{
    public readonly record struct Joint(int Parent,Vector3 Local,Vector3 Bind);
    public readonly record struct Sample(Quaternion Rotation,Vector3 Translation,Vector3 Scale);
    readonly record struct Channel(int Slot,int Minimum,int Bit,int Width);
    readonly Channel[] channels;
    readonly float[] defaults,steps;
    readonly byte[] words;
    readonly int stride;
    public int JointCount { get; }
    public int FrameCount { get; }
    public int ChannelCount=>channels.Length;
    public float Duration { get; }
    public Joint[] Skeleton { get; }

    static InvalidDataException Bad(string path)=>new("Invalid Rare animation "+path);
    static ReadOnlySpan<byte> Field(byte[] b,int start,int count)
    {
        if(start<0 || count<0 || start>b.Length-count)throw Bad("field range");
        return b.AsSpan(start,count);
    }
    static int I(byte[] b,int p)=>BinaryPrimitives.ReadInt32BigEndian(Field(b,p,4));
    static int H(byte[] b,int p)=>BinaryPrimitives.ReadUInt16BigEndian(Field(b,p,2));
    static float F(byte[] b,int p)
    {
        float f=BinaryPrimitives.ReadSingleBigEndian(Field(b,p,4));
        return float.IsFinite(f)?f:throw Bad("float");
    }
    static Vector3 V(byte[] b,int p)=>new(F(b,p),F(b,p+4),F(b,p+8));

    static Joint[] ReadJoints(byte[] b,int start,int count,bool later)
    {
        // TIP puts the hierarchy after four additional words, sometimes CD fill.
        int stride=later?52:36, hierarchy=later?40:24;
        Field(b,start,stride*count);
        var result=new Joint[count];
        for(int j=0;j<count;j++)
        {
            int p=start+stride*j;
            int parent=(short)H(b,p+hierarchy);
            if(parent< -1 || parent>=j || H(b,p+hierarchy+6)!=j)throw Bad("hierarchy");
            var local=V(b,p);
            var world=V(b,p+12);
            var derived=parent<0?local:local+result[parent].Bind;
            if(Vector3.DistanceSquared(derived,world)>.001f)throw Bad("joint pivot");
            result[j]=new(parent,local,world);
        }
        return result;
    }

    public RareAnimation(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var signature=Field(bytes,0,24);
        bool later=signature.SequenceEqual("animation\u000019.12.06.0036\u0000"u8);
        if(!later && !signature.SequenceEqual("animation\u000004.05.05.003P\u0000"u8))throw Bad("version");
        Duration=F(bytes,28);
        JointCount=H(bytes,32);
        FrameCount=H(bytes,34);
        if(Duration<=0 || JointCount is <1 or >4096 || FrameCount<1)throw Bad("dimensions");
        int start=I(bytes,36);
        if(start!=(later?0x60:0x48) || !Field(bytes,start,17).SequenceEqual("QUAT_BITSTREAM32\0"u8))throw Bad("codec");
        if(later)
        {
            int pose=I(bytes,64);
            if(!Field(bytes,pose,24).SequenceEqual("pose\0\0\0\0\0\019.12.06.0036\0"u8)
                || I(bytes,pose+24)!=JointCount)throw Bad("pose");
            Skeleton=ReadJoints(bytes,I(bytes,pose+52),JointCount,true);
        }
        else Skeleton=ReadJoints(bytes,I(bytes,44),JointCount,false);
        int baseAt=I(bytes,start+24);
        if(baseAt!=start+28 || H(bytes,baseAt+30)!=9 || F(bytes,baseAt)!=1)throw Bad("channel table");
        int quant=I(bytes,baseAt+4),initial=I(bytes,baseAt+8),mask=I(bytes,baseAt+12);
        int minima=I(bytes,baseAt+16),sizes=I(bytes,baseAt+20);
        int minimumBytes=H(bytes,baseAt+24),sizeBytes=H(bytes,baseAt+26);
        stride=H(bytes,baseAt+28);
        if(later && (H(bytes,baseAt+34)!=JointCount || H(bytes,baseAt+36)!=FrameCount))throw Bad("inconsistent track counts");
        if(quant!=baseAt+(later?40:36) || initial!=quant+36 || mask!=initial+36 ||
            minima<mask || minima-mask>3*JointCount+3 || minimumBytes%4!=0 || sizeBytes%4!=0 ||
            (sizeBytes==0?sizes!=0:sizes!=minima+minimumBytes))throw Bad("section offsets");
        Field(bytes,mask,minima-mask);
        Field(bytes,minima,minimumBytes);
        Field(bytes,sizes,sizeBytes);
        steps=new float[9];defaults=new float[9];
        for(int i=0;i<9;i++)
        {
            steps[i]=F(bytes,quant+4*i);
            defaults[i]=F(bytes,initial+4*i);
            if(steps[i]<=0)throw Bad("zero quantization");
        }
        int at=mask,slot=0,dynamic=0,bit=0;
        channels=new Channel[minimumBytes/4];
        int Flag()=>at<minima?bytes[at++]:throw Bad("short axis mask");
        for(int j=0;j<JointCount;j++)
        {
            int first=Flag();
            for(int component=0;component<3;component++)
            {
                if(component!=0 && (first&(3-component))==0)continue;
                int axes=component==0 ? first:Flag();
                if((axes&0x1c & ~(axes>>3))!=0 || (component!=0 && (axes&3)!=0))throw Bad("axis mask");
                for(int axis=0;axis<3;axis++)
                {
                    if((axes&(128>>axis))==0)continue;
                    if(slot==channels.Length)throw Bad("short minimum table");
                    int width=0;
                    if((axes&(16>>axis))==0)
                    {
                        if(dynamic>=sizeBytes)throw Bad("short width table");
                        width=1+bytes[sizes+dynamic++];
                        if(width>31)throw Bad("bit width");
                    }
                    channels[slot]=new(j*9+component*3+axis,I(bytes,minima+4*slot),bit,width);
                    slot++;
                    bit+=width;
                }
            }
        }
        if(slot!=channels.Length || minima!=(at+3&~3) || sizeBytes!=(dynamic+3&~3) ||
            stride!=(bit+7)/8 || (stride==0)!=(sizeBytes==0))throw Bad("packed dimensions");
        int origin=sizes+sizeBytes;
        long packed=((long)stride*FrameCount+3)&~3L;
        if(packed>128*1024*1024)throw Bad("packed size");
        words=Field(bytes,origin,(int)packed).ToArray();
    }

    uint Bits(int bit,int count)
    {
        uint value=0;
        for(int shift=0;shift<count;)
        {
            int index=(bit>>3)^3;
            int skip=bit&7;
            int block=Math.Min(8-skip,count-shift);
            value|=(uint)((words[index]>>skip)&((1<<block)-1))<<shift;
            bit+=block;shift+=block;
        }
        return value;
    }

    public void Decode(int frame,Span<Sample> output)
    {
        if((uint)frame>=FrameCount || output.Length<JointCount)throw new ArgumentOutOfRangeException(nameof(frame));
        int frameBit=frame*stride*8,slot=0;
        Span<float> v=stackalloc float[9];
        for(int joint=0;joint<JointCount;joint++)
        {
            defaults.CopyTo(v);
            while(slot<channels.Length && channels[slot].Slot/9==joint)
            {
                var c=channels[slot++];
                int axis=c.Slot%9;
                long value=c.Minimum+(long)Bits(frameBit+c.Bit,c.Width);
                v[axis]=value*steps[axis];
                if(!float.IsFinite(v[axis]))throw Bad("channel value");
            }
            var xyz=new Vector3(v[0],v[1],v[2]);
            float square=1-xyz.LengthSquared();
            if(square<-.001f)throw Bad("quaternion");
            var q=Quaternion.Normalize(new Quaternion(xyz,MathF.Sqrt(MathF.Max(0,square))));
            output[joint]=new(q,new(v[3],v[4],v[5]),new(v[6],v[7],v[8]));
        }
    }
}
