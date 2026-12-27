using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>
/// One scalar rotation track from an EA05 two-joint sequence. Only the observed 13-bit
/// signed layout is supported. Bind transforms, rotation axis and handedness are external.
/// </summary>
public sealed class EdgeRotationChannel
{
    public int Track {get;}
    public int Frames {get;}
    public int KeyCount=>times.Length;
    public float Length {get;}
    readonly int[] times;
    readonly float[] values;

    public static EdgeRotationChannel Read(PropertyPackage package,int id)
    {
        if(package.Version is not (801,30,false)||id<1||id>package.Table.Exports.Length||
           package.Table.Exports[id-1].Kind!="AnimSequence")
            throw new InvalidDataException("Expected an 801/30 animation.");
        var tags=package.ReadTagged(id,4);
        foreach(var key in new[]{"TranslationCompressionFormat","RotationCompressionFormat"})
            if(tags.Items.Where(t=>t.Name.Text==key).ToArray() is not [{Value:NativeName {Text:"ACF_EdgeAnim"}}])
                throw new InvalidDataException("Expected an EdgeAnim clip.");
        if(tags.Items.Where(t=>t.Name.Text=="NumFrames").ToArray() is not [{Value:int frames}]||
           tags.Items.Where(t=>t.Name.Text=="SequenceLength").ToArray() is not [{Type.Text:"FloatProperty",DeclaredSize:4} length])
            throw new InvalidDataException("Missing sequence timing.");
        var payload=tags.NativeTail.Span;
        if(payload.Length<8||Int(payload,0)!=0||Int(payload,4)!=payload.Length-8)
            throw new InvalidDataException("Invalid compressed array.");
        return new(payload[8..],frames,BinaryPrimitives.ReadSingleLittleEndian(length.RawValue.Span));
    }

    static int Int(ReadOnlySpan<byte> data,int offset)=>BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
    static int Word(ReadOnlySpan<byte> data,int offset)=>BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
    static int Bit(ReadOnlySpan<byte> data,int bit)=>(data[bit>>3]>>(7-(bit&7)))&1;
    static float Value(ReadOnlySpan<byte> bits,int start)
    {
        int n=-Bit(bits,start);
        for(int k=1;k<13;k++)n=(n<<1)|Bit(bits,start+k);
        if(n< -4095)throw new InvalidDataException("Out-of-range rotation.");
        return n/4095f;
    }

    internal EdgeRotationChannel(ReadOnlySpan<byte> b,int frames,float duration)
    {
        if(frames<3||frames>256||!float.IsFinite(duration)||duration<=0||
           b.Length<240||Int(b,0)!=0x45413035||BinaryPrimitives.ReadSingleLittleEndian(b[4..])!=duration||
           Int(b,12)!=0x200a0||Word(b,16)!=frames||Word(b,18)!=2||Int(b,20)!=0x2000||
           Int(b,24)!=0||Int(b,28)!=65536||Int(b,32)!=0||Int(b,36)!=196608||
           Int(b,116)!=0x0020c003||Int(b,120)!=3||Int(b,132)!=160||
           Word(b,146)!=frames-2||Int(b,148)!=frames-1||Word(b,96)!=1)
            throw new InvalidDataException("Unverified EA05 scalar layout.");
        Track=1;Length=duration;Frames=frames;
        int end=Int(b,140),maskLength=(frames-2+7)/8;
        if(end!=b.Length-48||Word(b,130)!=end-128||Int(b,160)!=2||Int(b,164)!=2||
           Int(b,end)!=2||Int(b,end+4)!=2||Int(b,end+8)!=0||
           180+maskLength+Int(b,168)+Word(b,172)+Word(b,174)!=end)
            throw new InvalidDataException("Invalid EA05 page boundaries.");
        var mask=b.Slice(180,maskLength);
        var framesWithKeys=new List<int>{0};
        for(int k=1;k<frames-1;k++)if(Bit(mask,k-1)!=0)framesWithKeys.Add(k);
        framesWithKeys.Add(frames-1);
        times=framesWithKeys.ToArray();
        int size=((times.Length-2)*13+7)/8;
        if(Int(b,168)!=size||180+maskLength+size>end)
            throw new InvalidDataException("EA05 frame mask disagrees with the key stream.");
        var keys=b.Slice(180+maskLength,size);
        values=new float[times.Length];
        values[0]=Value(b[176..],0);
        for(int i=1;i<times.Length-1;i++)values[i]=Value(keys,(i-1)*13);
        values[^1]=Value(b[(end+16)..],0);
    }

    /// <summary>Hold endpoints and interpolate the extracted component in source seconds.</summary>
    public float Sample(float seconds)
    {
        if(!float.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
        float f=Math.Clamp(seconds/Length,0,1)*(Frames-1);
        int j=Array.BinarySearch(times,(int)MathF.Ceiling(f));
        if(j<0)j=~j;
        if(j==0)return values[0];
        return float.Lerp(values[j-1],values[j],(f-times[j-1])/(times[j]-times[j-1]));
    }
}
