#if LONGPLAY
using System.Numerics;
using System.Diagnostics;
using System.Globalization;

namespace helengine.demake.unreal3.ReferenceWindow;

// Transport a registered camera through a sequence of observed feature pairs.
// Depth is resampled from HELE in each new view. Missing surfaces (including
// open windows) provide no depth and therefore no vote for the movement.
// Caller chooses the two endpoints independently when checking for drift.
internal sealed class LocalPoseTracker(SurfaceProjection model)
{
    internal readonly record struct Point(Vector3 World,Vector2 Pixel,float Reliability,int Cell);
    internal readonly record struct Result(CameraPose Pose,int Used,int Inliers,int Cells,double Error);
    const double Rad=Math.PI/180;
    const int Cols=8,Rows=5;
    readonly Point[] points=new Point[4096];
    readonly int[] votes=new int[Cols*Rows];

    // The pose has five degrees of freedom. A bob or step can change height.
    // Roll is omitted here, so shake and tilted scenes increase the residual.
    internal static Result Step(ReadOnlySpan<Point> pairs,CameraPose start,double lens,
        bool level,double maxTravel,double maxTurn)
    {
        Span<double> jx=stackalloc double[5],jy=stackalloc double[5],m=stackalloc double[30],x=stackalloc double[5];
        var p=start;
        double error=0;
        int inliers=0;
        ulong mask=0;
        for(int iteration=0;iteration<=8;iteration++)
        {
            (double sa,double ca)=Math.SinCos(p.Pitch*Rad);
            var center=p.Center;
            var (right,down,front)=p.Basis();
            double scale=iteration switch { 0=>10,1=>5,2=>2.8,3=>1.6,4=>1.05,_=>.75 };
            m.Clear();
            error=0;inliers=0;mask=0;
            foreach(ref readonly var pair in pairs)
            {
                var world=pair.World-center;
                double depth=Vector3.Dot(front,world);
                if(depth<=1)continue;
                double u=Vector3.Dot(right,world)/depth,v=Vector3.Dot(down,world)/depth;
                double dx=pair.Pixel.X-u*lens,dy=pair.Pixel.Y-v*lens;
                double r=dx*dx+dy*dy;
                if(r<=2.25){error+=r;inliers++;mask|=1UL<<pair.Cell;}
                if(iteration==8)continue;
                double s=lens/depth;
                var stepX=(front*(float)u-right)*(float)s;
                var stepY=(front*(float)v-down)*(float)s;
                jx[0]=stepX.X;jx[1]=stepX.Y;jx[2]=stepX.Z;
                jy[0]=stepY.X;jy[1]=stepY.Y;jy[2]=stepY.Z;
                jx[3]=Rad*lens*((1+u*u)*ca+v*sa);
                jy[3]=Rad*lens*(u*v*ca-u*sa);
                jx[4]=Rad*lens*u*v;
                jy[4]=Rad*lens*(1+v*v);
                double ratio=1+r/(scale*scale);
                double w=pair.Reliability/(iteration<2?Math.Sqrt(ratio):ratio);
                for(int k=0;k<5;k++)
                {
                    double a=w*jx[k],b=w*jy[k];
                    for(int l=0;l<5;l++)m[k*6+l]+=a*jx[l]+b*jy[l];
                    m[k*6+5]+=a*dx+b*dy;
                }
            }
            if(iteration==8)break;
            // Physical plausibility is a weak prior, strongest in views with
            // limited parallax. It never supplies a missing measurement.
            for(int i=0;i<5;i++)
            {
                double prior=i switch { 0 or 1=>.023,2=>level?1e12:.09,_=>.015 };
                double diff=i switch { 0=>p.X-start.X,1=>p.Y-start.Y,2=>p.Z-start.Z,
                    3=>p.Yaw-start.Yaw,_=>p.Pitch-start.Pitch };
                m[i*7]+=Math.Max(.0001,m[i*7]*1e-5)+prior;
                m[i*6+5]-=prior*diff;
                for(int l=i+1;l<5;l++)
                {
                    double f=m[l*6+i]/m[i*7];
                    for(int n=i+1;n<6;n++)m[l*6+n]-=f*m[i*6+n];
                }
            }
            for(int i=4;i>=0;i--)
            {
                double sum=m[i*6+5];
                for(int j=i+1;j<5;j++)sum-=m[i*6+j]*x[j];
                x[i]=sum/m[i*7];
            }
            double radius=Math.Sqrt(x[0]*x[0]+x[1]*x[1]+x[2]*x[2]);
            double gain=Math.Min(1,maxTravel/Math.Max(.01,radius));
            p=new(p.X+gain*x[0],p.Y+gain*x[1],level?start.Z:p.Z+gain*x[2],
                p.Yaw+x[3],Math.Clamp(p.Pitch+x[4],-89,89));
            var change=p.Center-start.Center;
            if(change.Length()>maxTravel)
            {
                var d=Vector3.Normalize(change)*(float)maxTravel;
                p=p with { X=start.X+d.X,Y=start.Y+d.Y,Z=start.Z+d.Z };
            }
            p=p with { Yaw=Math.Clamp(p.Yaw,start.Yaw-maxTurn,start.Yaw+maxTurn),
                Pitch=Math.Clamp(p.Pitch,start.Pitch-maxTurn,start.Pitch+maxTurn) };
        }
        return new(p,pairs.Length,inliers,BitOperations.PopCount(mask),inliers>0?Math.Sqrt(error/inliers):999);
    }

    Result Follow(BinaryReader input,CameraPose origin,bool backward,float quant,bool level,double dt)
    {
        var diff=input.ReadSingle();
        int count=input.ReadUInt16();
        if(!float.IsFinite(diff)||count>points.Length)throw new InvalidDataException("Invalid frame");
        if(count==0 && diff is >=0 and <=.0081f)return new(origin,0,0,0,0);
        if(count<5)return new(origin,0,0,0,999);
        model.Evaluate(origin);
        var eye=origin.Center;
        var (right,down,front)=origin.Basis();
        float f=(float)model.Focal;
        int w=model.Width,h=model.Height,used=0;
        Vector2 center=new((w-1)*.5f,(h-1)*.5f);
        Vector2 Read()=>new(input.ReadUInt16()/quant,input.ReadUInt16()/quant);
        Array.Clear(votes);
        for(int k=0;k<count;k++)
        {
            var a=Read();var b=Read();
            if(backward)(a,b)=(b,a);
            int x=(int)MathF.Round(a.X),y=(int)MathF.Round(a.Y);
            if(x<2||x>=w-2||y<2||y>=h-2)continue;
            int offset=x+w*y;
            var inv=model.InverseDepth;
            float depth=inv[offset];
            if(depth<=0)continue;
            float reliability=1;
            if(MathF.Abs(inv[offset-1]-depth)>.2f*depth||MathF.Abs(inv[offset+1]-depth)>.2f*depth||
                MathF.Abs(inv[offset-w]-depth)>.2f*depth||MathF.Abs(inv[offset+w]-depth)>.2f*depth)
                reliability=.4f;
            int cell=x*Cols/w+(y*Rows/h)*Cols;
            votes[cell]++;
            var local=(a-center)/f;
            var world=eye+(front+local.X*right+local.Y*down)/depth;
            points[used++]=new(world,b-center,reliability,cell);
        }
        for(int k=0;k<used;k++)
        {
            ref var pair=ref points[k];
            pair=pair with {Reliability=pair.Reliability/MathF.Sqrt(votes[pair.Cell])};
        }
        return used<5?new(origin,used,0,0,999):
            Step(points.AsSpan(0,used),origin,model.Focal,level,dt*470+.7,dt*730+.5);
    }

    public static void Propagate(string mesh,string group,string folder,string seeds,string result,string focal)
    {
        var ic=CultureInfo.InvariantCulture;
        var clock=Stopwatch.StartNew();
        var h=CameraFlow.ReadHeader(folder);
        using var input=CameraFlow.Open(folder,h);
        long[] offsets=new long[h.Frames];
        for(int k=0;k<h.Frames;k++)
        {
            offsets[k]=input.BaseStream.Position;
            input.ReadSingle();
            var pairs=input.ReadUInt16();
            if(pairs>h.MaxPoints)throw new InvalidDataException("Too many pairs");
            input.BaseStream.Position+=pairs*8L;
        }
        if(input.BaseStream.Position!=input.BaseStream.Length)throw new InvalidDataException("Incomplete pairs");
        var model=new SurfaceProjection(mesh,group,h.Width,h.Height,double.Parse(focal,ic));
        var tracker=new LocalPoseTracker(model);
        double dt=(double)h.RateDenominator/h.RateNumerator;
        int lines=0,samples=0,weak=0;
        using var output=new StreamWriter(File.Open(result,FileMode.CreateNew,FileAccess.Write));
        output.WriteLine("span,frame,x,y,z,yaw,pitch,matched,inliers,cells,rms");
        foreach(string row in File.ReadLines(seeds))
        {
            if(row.StartsWith('#')||string.IsNullOrWhiteSpace(row))continue;
            double[] a=row.Split(',').Select(s=>double.Parse(s,ic)).ToArray();
            if(a.Length!=8||a.Any(x=>!double.IsFinite(x))||a[0]<0||a[1]<0||a[0]>=h.Frames||a[1]>=h.Frames||
                a[0]%1!=0||a[1]%1!=0||Math.Abs(a[6])>89||a[7] is not (0 or 1))
                throw new InvalidDataException("Expected first,last,x,y,z,yaw,pitch,level");
            int first=(int)a[0],last=(int)a[1],direction=Math.Sign(last-first);
            var p=new CameraPose(a[2],a[3],a[4],a[5],a[6]);
            for(int k=first;k!=last;k+=direction)
            {
                input.BaseStream.Position=offsets[Math.Max(k,k+direction)];
                var m=tracker.Follow(input,p,direction<0,h.Quantization,a[7]>0,dt);
                bool repeated=m.Used==0 && m.Error==0;
                if(!repeated && (m.Inliers<5||m.Cells<3)){weak++;break;}
                p=m.Pose;
                output.WriteLine(FormattableString.Invariant($"{lines},{k+direction},{p.X:F4},{p.Y:F4},{p.Z:F4},{p.Yaw:F4},{p.Pitch:F4},{m.Used},{m.Inliers},{m.Cells},{m.Error:F4}"));
                samples++;
            }
            lines++;
            if(lines%100==0)Console.WriteLine($"PROPAGATE spans={lines} frames={samples} interrupted={weak}");
        }
        Console.WriteLine(FormattableString.Invariant($"PROPAGATE_OK spans={lines} frames={samples} interrupted={weak} elapsed={clock.Elapsed.TotalSeconds:F2}s"));
    }
}
#endif
