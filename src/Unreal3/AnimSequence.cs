using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

/// <summary>Cooked local bone tracks, in source coordinates and AnimSet order. No retargeting, additive layer or root removal.</summary>
public sealed class AnimSequence {
    public string Name {get;}
    public int Frames {get;}
    public float Length {get;}
    public int TrackCount => tracks.Length/2;
    enum Codec { Vector, Float96, Fixed48, Fixed48Max, Interval32 }
    readonly record struct Keys(int Start,int Count,int Time,int Stride,Codec Codec);
    readonly Keys[] tracks;
    readonly ReadOnlyMemory<byte> data;
    readonly bool variable;

    public static AnimSequence Read(PropertyPackage package,int exportId) {
        if(package.Version is not ((887,41,false) or (576,21,false)))
            throw new InvalidDataException("Unsupported animation version "+package.Version);
        if(exportId<1 || exportId>package.Table.Exports.Length || package.Table.Exports[exportId-1].Kind!="AnimSequence")
            throw new InvalidDataException("Expected an AnimSequence export.");
        var tags=package.ReadTagged(exportId,4);
        PropertyTag? Find(string key) {
            var hits=tags.Items.Where(t=>t.Name.Text==key).ToArray();
            return hits switch {[]=>null,[{ArrayIndex:0} tag]=>tag,_=>throw new InvalidDataException("Ambiguous field "+key)};
        }
        string? Enum(string key) => Find(key) switch {
            null=>null,{Value:NativeName nm}=>nm.Text,_=>throw new InvalidDataException("Invalid name "+key)
        };
        var tail=tags.NativeTail;
        int prefix=package.Version is (576,21,false)?4:8;
        if(tail.Length<prefix || (prefix==8 && Int(tail.Span)!=0) || Int(tail.Span[(prefix-4)..])!=tail.Length-prefix)
            throw new InvalidDataException("Expected a cooked sequence with an exact compressed array.");
        if(Find("SequenceLength") is not {Type.Text:"FloatProperty",DeclaredSize:4} length ||
           Find("NumFrames")?.Value is not int frames ||
           Find("CompressedTrackOffsets") is not {Type.Text:"ArrayProperty"} offsets ||
           Enum("TranslationCompressionFormat") is not (null or "ACF_None" or "ACF_Float96NoW"))
            throw new InvalidDataException("Missing fields or unsupported translation compression.");
        return new(Enum("SequenceName")??package.ExportName(exportId).Text,
            BinaryPrimitives.ReadSingleLittleEndian(length.RawValue.Span),frames,
            Enum("RotationCompressionFormat"),Enum("KeyEncodingFormat"),offsets.RawValue.Span,tail[prefix..]);
    }

    static int Int(ReadOnlySpan<byte> b)=>BinaryPrimitives.ReadInt32LittleEndian(b);
    internal AnimSequence(string name,float length,int frames,string? rotation,string? encoding,ReadOnlySpan<byte> offsets,ReadOnlyMemory<byte> bytes) {
        if(!float.IsFinite(length)||length<=0 || frames is <1 or >65535 || offsets.Length<20 ||
           (offsets.Length-4)%16!=0 || Int(offsets)!=(offsets.Length-4)/4)
            throw new InvalidDataException("Invalid animation counts.");
        Name=name;Length=length;Frames=frames;data=bytes;
        variable=encoding switch {
            null or "AKF_ConstantKeyLerp"=>false,"AKF_VariableKeyLerp"=>true,
            _=>throw new InvalidDataException("Unsupported key encoding "+encoding)
        };
        Codec kind=rotation switch {
            "ACF_Float96NoW"=>Codec.Float96,"ACF_Fixed48NoW"=>Codec.Fixed48,"ACF_Fixed48Max"=>Codec.Fixed48Max,
            "ACF_IntervalFixed32NoW"=>Codec.Interval32,
            _=>throw new InvalidDataException("Unsupported rotation "+rotation)
        };
        tracks=new Keys[(offsets.Length-4)/8];
        int cursor=0;
        offsets=offsets[4..];
        for(int i=0;i<tracks.Length;i++,offsets=offsets[8..]) {
            int count=Int(offsets[4..]);
            if(count<1||count>frames||Int(offsets)!=cursor)throw new InvalidDataException("Invalid segment "+i+" at "+Int(offsets)+", expected "+cursor);
            Codec codec=i%2==0?Codec.Vector:count==1?Codec.Float96:kind;
            int stride=codec switch {Codec.Fixed48 or Codec.Fixed48Max=>6,Codec.Interval32=>4,_=>12};
            // Older Fixed48Max tracks keep a 24-byte range header ahead of the packed keys.
            if(codec is Codec.Fixed48Max or Codec.Interval32)cursor+=24;
            int end=(cursor+stride*count+3)&~3;
            var keys=tracks[i]=new(cursor,count,end,stride,codec);
            if(variable&&count>1)end=(end+count*(frames>255?2:1)+3)&~3;
            if(end>data.Length)throw new InvalidDataException("Truncated keys.");
            cursor=end;
            if(!variable||count==1)continue;
            int last=-1;
            for(int k=0;k<count;k++){
                int time=Frame(keys,k);
                if(time<=last||time>=frames)throw new InvalidDataException($"Invalid time {time} at segment {i} key {k}.");
                last=time;
            }
        }
        if(cursor!=data.Length)throw new InvalidDataException("Unaccounted sequence data.");
    }

    int Frame(Keys keys,int k)=>Frames>255?BinaryPrimitives.ReadUInt16LittleEndian(data.Span[(keys.Time+k*2)..]):data.Span[keys.Time+k];

    (int A,int B,float Alpha) Pair(Keys keys,float phase,bool loop) {
        if(keys.Count==1)return (0,0,0);
        float f=phase*(loop?keys.Count:keys.Count-1);
        int a=Math.Min((int)f,keys.Count-1);
        if(!variable)return(a,(a+1)%keys.Count,f-a);
        f=phase*(loop?Frames:Frames-1);
        if(f<=Frame(keys,0))return(0,0,0);
        int b=keys.Count;
        a=0;
        while(b-a>1) {
            int m=(a+b)/2;
            if(Frame(keys,m)>f)b=m;else a=m;
        }
        if(b==keys.Count&&!loop)return(a,a,0);
        int start=Frame(keys,a),end=b==keys.Count?Frames+Frame(keys,0):Frame(keys,b);
        return(a,b%keys.Count,(f-start)/(end-start));
    }

    Vector3 Read3(int at) {
        float F(int i)=>BinaryPrimitives.ReadSingleLittleEndian(data.Span[i..]);
        var v=new Vector3(F(at),F(at+4),F(at+8));
        return float.IsFinite(v.LengthSquared())?v:throw new InvalidDataException("Invalid vector.");
    }
    Quaternion Rotation(Keys keys,int index) {
        int offset=keys.Start+keys.Stride*index;
        Vector3 v;
        int omit=3;
        if(keys.Codec==Codec.Float96)v=Read3(offset);
        else if(keys.Codec==Codec.Interval32){
            // PC 887/41 quaternion decoder at RVA 11B323. X and Y have 11 bits, Z has 10.
            int word=Int(data.Span[offset..]);
            var minimum=Read3(keys.Start-24);
            var range=Read3(keys.Start-12);
            if(range.X<0||range.Y<0||range.Z<0)throw new InvalidDataException("Invalid rotation range.");
            v=minimum+range*new Vector3(((word>>>21)-1023)/1023f,(((word>>>10)&2047)-1023)/1023f,
                ((word&1023)-511)/511f);
            if(!float.IsFinite(v.LengthSquared()))throw new InvalidDataException("Invalid rotation.");
        }
        else {
            int U(int i)=>BinaryPrimitives.ReadUInt16LittleEndian(data.Span[i..]);
            int x=U(offset),y=U(offset+2),z=U(offset+4);
            if(keys.Codec==Codec.Fixed48)v=new Vector3(x-32767,y-32767,z-32767)/32767f;
            else {
                // Smallest three. Bits [1:0] name the missing (positive) component.
                omit=x&3;
                v=new Vector3((x>>2 | (y&1)<<14)-16384,(y>>1)-16384,(z&32767)-16384)*(0.70710678f/16384);
            }
        }
        float rest=1-v.LengthSquared();
        if(rest<-.001f)throw new InvalidDataException("Invalid quaternion length.");
        float q=MathF.Sqrt(Math.Max(rest,0));
        return Quaternion.Normalize(omit switch {
            0=>new(q,v.X,v.Y,v.Z),1=>new(v.X,q,v.Y,v.Z),2=>new(v.X,v.Y,q,v.Z),_=>new(v,q)
        });
    }

    /// <summary>Local key pose at clip seconds. Nonlooping clips hold both endpoints.</summary>
    public (Vector3 Translation,Quaternion Rotation) Sample(int track,float seconds,bool loop=false) {
        if((uint)track>=TrackCount)throw new ArgumentOutOfRangeException(nameof(track));
        if(!float.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
        float phase=loop?(seconds%Length)/Length:Math.Clamp(seconds,0,Length)/Length;
        if(phase<0)phase++;
        var t=tracks[2*track];var r=tracks[2*track+1];
        var p=Pair(t,phase,loop);var q=Pair(r,phase,loop);
        return(Vector3.Lerp(Read3(t.Start+p.A*12),Read3(t.Start+p.B*12),p.Alpha),
            Quaternion.Normalize(Quaternion.Lerp(Rotation(r,q.A),Rotation(r,q.B),q.Alpha)));
    }
}
