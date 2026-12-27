#if LONGPLAY
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

// Camera axes follow the player's convention here: positive yaw looks left,
// positive pitch looks up. Neither change by itself identifies a mouse event.
internal static class CameraFlow
{
    const double Degrees=180/Math.PI;
    const int Cells=24;
    internal readonly record struct Sample(double X,double Y,double U,double V,int Cell);
    internal readonly record struct Fit(double Yaw,double Pitch,double Roll,double Radial,double Slip,double Rise,
        double Error,double Share,double Focal);
    internal readonly record struct Pair(int Count,int Coverage,double Change,Fit Pinned,Fit Free,double Stationary);

    // Solve the linearized perspective equations at the midpoint of each match.
    // The 4-column model assumes pure rotation and radial scale. Two extra terms
    // allow lateral motion, as in the planar fallback of the Doom 3 harness.
    static Fit Estimate(ReadOnlySpan<Sample> samples, ReadOnlySpan<int> bins, double focal, bool free)
    {
        int dim=free?6:4;
        Span<double> weights=stackalloc double[6];
        Span<double> u=stackalloc double[6],v=stackalloc double[6];
        Span<double> matrix=stackalloc double[42];
        weights.Clear();
        u[4]=v[5]=1;
        v[4]=u[5]=0;
        double error=0,share=0;
        for(int pass=0;pass<=4;pass++)
        {
            matrix.Clear();
            double mass=0;
            foreach(var t in samples)
            {
                double x=t.X,y=t.Y;
                u[0]=1+x*x;u[1]=x*y;u[2]=y;u[3]=x;
                v[0]=x*y;v[1]=1+y*y;v[2]=-x;v[3]=y;
                double du=t.U,dv=t.V;
                if(pass>0)
                    for(int j=0;j<dim;j++){du-=u[j]*weights[j];dv-=v[j]*weights[j];}
                double d=Math.Sqrt(du*du+dv*dv);
                double baseWeight=1d/Math.Sqrt(bins[t.Cell]);
                if(pass==4)
                {
                    mass+=baseWeight;
                    error+=baseWeight*Math.Min(12,d);
                    if(d<1.4)share+=baseWeight;
                    continue;
                }
                double w=baseWeight*(pass==0?1:.4/Math.Max(.4,d));
                for(int j=0;j<dim;j++)
                {
                    int at=j*7;
                    double a=u[j]*w,b=v[j]*w;
                    for(int k=0;k<=j;k++)matrix[at+k]+=a*u[k]+b*v[k];
                    matrix[at+6]+=a*t.U+b*t.V;
                }
            }
            if(pass==4)
            {
                error/=mass;share/=mass;
                break;
            }
            for(int j=0;j<dim;j++)
            {
                for(int k=0;k<j;k++)matrix[k*7+j]=matrix[j*7+k];
                matrix[j*7+j]+=j>=4?.03:.001;
            }
            for(int j=0;j<dim;j++)
                for(int k=j+1;k<dim;k++)
                {
                    double factor=matrix[k*7+j]/matrix[j*7+j];
                    for(int l=j+1;l<7;l++)matrix[k*7+l]-=matrix[j*7+l]*factor;
                }
            for(int j=dim-1;j>=0;j--)
            {
                double val=matrix[j*7+6];
                for(int k=j+1;k<dim;k++)val-=matrix[j*7+k]*weights[k];
                weights[j]=val/matrix[j*7+j];
            }
        }
        double yaw=weights[0],pitch=weights[1],roll=weights[2];
        double magnitude=yaw*yaw+pitch*pitch;
        double ratio=1+(yaw*weights[4]+pitch*weights[5])/Math.Max(magnitude,1e-10);
        double inferred=ratio>0 && magnitude>0 ? focal*Math.Sqrt(ratio) : 0;
        double inv=Degrees/focal;
        return new Fit(yaw*inv,pitch*inv,roll*inv,weights[3]/focal,weights[4],weights[5],error,share,inferred);
    }

    internal static VideoTracks.Header ReadHeader(string folder)
    {
        var h=JsonSerializer.Deserialize<VideoTracks.Header>(File.ReadAllBytes(Path.Combine(folder,"header.json")),Program.Json)!;
        if(h.Version!=1||h.Frames<2||h.Width!=VideoTracks.Width||h.Height is <160 or >512||
           h.RateNumerator<=0||h.RateDenominator<=0||h.Quantization!=VideoTracks.Quant||h.MaxPoints is <1 or >4096||
           Program.Hash(Path.Combine(folder,"tracks.bin"))!=h.TracksSha256)throw new InvalidDataException("Unverified tracks");
        return h;
    }

    internal static Pair ReadSamples(BinaryReader reader,VideoTracks.Header h,Sample[] points,int[] bins,double f)
    {
        float change=reader.ReadSingle();int count=reader.ReadUInt16();
        if(!float.IsFinite(change)||change<0||count>points.Length)throw new InvalidDataException("Bad frame pair");
        Array.Clear(bins);
        double step=1d/h.Quantization;
        int stationary=0,occupied=0;
        for(int j=0;j<count;j++)
        {
            double a=reader.ReadUInt16()*step,b=reader.ReadUInt16()*step;
            double u=reader.ReadUInt16()*step-a,v=reader.ReadUInt16()*step-b;
            int cell=Math.Clamp((int)(a*6/h.Width),0,5)+6*Math.Clamp((int)((b/h.Height-.08)*5.55),0,3);
            if(bins[cell]++==0)occupied++;
            if(u*u+v*v<=.035)stationary++;
            points[j]=new Sample((a+u*.5-h.Width*.5)/f,(b+v*.5-h.Height*.5)/f,u,v,cell);
        }
        return new Pair(count,occupied,change,default,default,occupied<3||count<6?0:(double)stationary/count);
    }

    static Pair ReadPair(BinaryReader reader,VideoTracks.Header h,Sample[] points,int[] bins,double f)
    {
        var pair=ReadSamples(reader,h,points,bins,f);
        if(pair.Coverage<3||pair.Count<6)return pair;
        var span=points.AsSpan(0,pair.Count);
        return pair with {Pinned=Estimate(span,bins,f,false),Free=Estimate(span,bins,f,true)};
    }

    internal static BinaryReader Open(string folder,VideoTracks.Header h)
    {
        var r=new BinaryReader(new FileStream(Path.Combine(folder,"tracks.bin"),FileMode.Open,FileAccess.Read,FileShare.Read,1<<20));
        if(!r.ReadBytes(4).SequenceEqual("VTR1"u8.ToArray())||
           r.ReadInt32()!=h.Width||r.ReadInt32()!=h.Height||r.ReadInt32()!=h.Frames||
           r.ReadInt32()!=h.RateNumerator||r.ReadInt32()!=h.RateDenominator||r.ReadInt32()!=h.Quantization)
        {
            r.Dispose();
            throw new InvalidDataException("Track layout differs from header");
        }
        return r;
    }

    // During rotations that fill the image, the ratio between constant and
    // quadratic flow terms measures f². Reject translation, zoom and poor fits.
    static (double Lens,int Samples,double Iqr) Lens(string folder,VideoTracks.Header h)
    {
        var values=new List<double>();
        var bins=new int[Cells];var points=new Sample[h.MaxPoints];
        double nominal=h.Height*2.0/3;
        using var r=Open(folder,h);
        var ignored=new byte[h.MaxPoints*8];
        for(int i=0;i<h.Frames;i++)
        {
            if(i%4!=0)
            {
                r.ReadSingle();int skip=r.ReadUInt16();
                r.BaseStream.ReadExactly(ignored.AsSpan(0,skip*8));
                continue;
            }
            var m=ReadPair(r,h,points,bins,nominal);
            var p=m.Pinned;var q=m.Free;
            if(m.Coverage<10||m.Count<35||Math.Abs(p.Yaw)+Math.Abs(p.Pitch)<.8||
               Math.Abs(q.Radial)>.004||q.Error>.85||q.Share<.8||q.Focal<h.Width*.22||q.Focal>h.Width*1.25)continue;
            values.Add(q.Focal);
        }
        values.Sort();
        int n=values.Count;
        return n<15?(nominal,n,0):(values[n/2],n,values[n*3/4]-values[n/4]);
    }

    internal static void Measure(string folder,string output,double overrideLens)
    {
        if(Directory.Exists(output)||File.Exists(output)||!double.IsFinite(overrideLens)||overrideLens<0)
            throw new InvalidDataException("Invalid output folder or lens");
        var h=ReadHeader(folder);
        var timer=Stopwatch.StartNew();
        var lens=Lens(folder,h);
        double focal=overrideLens>0?overrideLens:lens.Lens;
        Directory.CreateDirectory(output);
        string csv=Path.Combine(output,"flow.csv");
        var bins=new int[Cells];var points=new Sample[h.MaxPoints];
        using(var r=Open(folder,h))
        using(var w=new StreamWriter(new FileStream(csv,FileMode.CreateNew,FileAccess.Write,FileShare.Read,1<<20)))
        {
            w.WriteLine("frame,seconds,points,cells,change,stationary,yaw,pitch,roll,radial,error,share,freeYaw,freePitch,freeRoll,freeRadial,slideX,slideY,freeError,freeShare,sceneYaw,scenePitch,sceneRoll,right,down,forward,parallax,sceneError,sceneSupport");
            for(int i=0;i<h.Frames;i++)
            {
                var m=ReadPair(r,h,points,bins,focal);
                var p=m.Pinned;var q=m.Free;
                var scene=CameraRigid.Estimate(points.AsSpan(0,m.Count),bins,focal,m);
                w.WriteLine(FormattableString.Invariant($"{i},{i*(double)h.RateDenominator/h.RateNumerator:F7},{m.Count},{m.Coverage},{m.Change:F4},{m.Stationary:F4},{p.Yaw:F6},{p.Pitch:F6},{p.Roll:F6},{p.Radial:F8},{p.Error:F4},{p.Share:F4},{q.Yaw:F6},{q.Pitch:F6},{q.Roll:F6},{q.Radial:F8},{q.Slip:F4},{q.Rise:F4},{q.Error:F4},{q.Share:F4},{scene.Yaw:F6},{scene.Pitch:F6},{scene.Roll:F6},{scene.Right:F6},{scene.Down:F6},{scene.Forward:F6},{scene.Parallax:F4},{scene.Error:F4},{scene.Support:F4}"));
            }
            if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Trailing motion data");
        }
        var report=new {schema=2,h.SourceSha256,h.Width,h.Height,h.Frames,h.RateNumerator,h.RateDenominator,
            focalPixels=focal,inferred=lens.Lens,lensSamples=lens.Samples,interquartileRange=lens.Iqr,
            fovX=2*Math.Atan(h.Width/(2*focal))*Degrees,fovY=2*Math.Atan(h.Height/(2*focal))*Degrees,hash=Program.Hash(csv)};
        File.WriteAllText(Path.Combine(output,"flow.json"),JsonSerializer.Serialize(report,Program.Json));
        Console.WriteLine(FormattableString.Invariant($"FLOW_OK frames={h.Frames} f={focal:F3} fitted={lens.Lens:F3} samples={lens.Samples} iqr={lens.Iqr:F3} seconds={timer.Elapsed.TotalSeconds:F1}"));
    }
}
#endif
