#if LONGPLAY
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

// Align HELE surface contours to edges observed in a local grayscale recording.
// Projected depth supplies the scale that monocular image motion alone lacks.
// This is an offline measurement. Nothing here moves a simulated player.
internal sealed class SceneRegistration(SurfaceProjection model)
{
    internal readonly record struct Match(CameraPose Pose,double Score,int Candidates,int Inliers,double Error);
    readonly record struct Gradient(float X,float Y,float Strength);
    readonly Gradient[] edges=new Gradient[model.Values.Length];
    readonly Gradient[] reference=new Gradient[model.Values.Length];
    readonly int width=model.Width,height=model.Height;

    void Gradients(byte[] image,Gradient[] field)
    {
        int end=image.Length-width-1;
        for(int i=width+1;i<end;i++)
        {
            int a=i-width,b=i+width;
            float u=image[a+1]-image[a-1]+2*(image[i+1]-image[i-1])+image[b+1]-image[b-1];
            float v=image[b+1]-image[a+1]+2*(image[b]-image[a])+image[b-1]-image[a-1];
            float norm=MathF.Sqrt(u*u+v*v);
            field[i]=norm<1?default:new(u/norm,v/norm,norm*.25f);
        }
    }

    public void Frame(byte[] pixels)
    {
        if(pixels.Length!=width*height)throw new ArgumentException("Bad input size");
        Gradients(pixels,reference);
    }

    static float Offset(float l,float m,float r)=>Math.Clamp(.5f*(r-l)/Math.Max(.001f,2*m-l-r),-.5f,.5f);

    // Each sample constrains displacement along its edge normal, so long
    // parallel contours cannot independently identify all five pose variables.
    Match Measure(CameraPose pose,int radius,Span<double> normal)
    {
        model.Evaluate(pose);
        Gradients(model.Values,edges);
        bool update=normal.Length!=0;
        normal.Clear();
        var (right,down,front)=pose.Basis();
        var (sin,cos)=Math.SinCos(pose.Pitch*Math.PI/180);
        double f=model.Focal,total=0,count=0,error=0,mass=0;
        int candidates=0,hits=0;
        Span<double> j=stackalloc double[5];
        for(int y=4;y<height-4;y++)
        for(int x=4;x<width-4;x++)
        {
            int i=x+y*width;
            var e=edges[i];
            if(e.Strength<15)continue;
            bool horizontal=MathF.Abs(e.X)>MathF.Abs(e.Y);
            int offset=horizontal?1:width;
            var a=edges[i-offset];var b=edges[i+offset];
            if(e.Strength<a.Strength || e.Strength<=b.Strength)continue;
            double inv=Math.Max(model.InverseDepth[i],Math.Max(model.InverseDepth[i-offset],model.InverseDepth[i+offset]));
            if(inv<=0)continue;
            float sub=Offset(a.Strength,e.Strength,b.Strength);
            float px=x+(horizontal?sub:0),py=y+(horizontal?0:sub);
            float weight=Math.Clamp(e.Strength/55,.3f,1);
            mass+=weight;
            candidates++;
            double best=0,distance=0,strength=0;
            for(int d=-radius;d<=radius;d++)
            {
                int ix=(int)MathF.Round(px+d*e.X),iy=(int)MathF.Round(py+d*e.Y);
                if(ix<2 || iy<2 || ix>=width-2 || iy>=height-2)continue;
                int k=ix+width*iy;
                var g=reference[k];
                if(g.Strength<3)continue;
                float align=MathF.Abs(g.X*e.X+g.Y*e.Y);
                if(align<.80f || g.Strength<reference[k-offset].Strength || g.Strength<reference[k+offset].Strength)continue;
                float delta=Offset(reference[k-offset].Strength,g.Strength,reference[k+offset].Strength);
                double gap=(ix-px)*e.X+(iy-py)*e.Y+delta*(horizontal?e.X:e.Y);
                float support=align*align*align*align*Math.Clamp(g.Strength/22,.18f,1);
                double score=support/(1+gap*gap*2/(radius*radius));
                if(score>best){best=score;distance=gap;strength=support;}
            }
            if(best==0)continue;
            double sq=distance*distance;
            total+=weight*strength/(1+sq*.55);
            if(Math.Abs(distance)<1.8)hits++;
            double w=weight*best;
            count+=w;
            error+=w*sq;
            if(!update)continue;
            double u=(px-(width-1)*.5)/f,v=(py-(height-1)*.5)/f;
            double dot=u*e.X+v*e.Y,s=f*inv;
            j[0]=s*(front.X*dot-e.X*right.X-e.Y*down.X);
            j[1]=s*(front.Y*dot-e.X*right.Y-e.Y*down.Y);
            j[2]=s*(front.Z*dot-e.X*right.Z-e.Y*down.Z);
            j[3]=(Math.PI/180)*f*((e.X+u*dot)*cos+(v*e.X-u*e.Y)*sin);
            j[4]=(Math.PI/180)*f*(e.Y+v*dot);
            for(int l=0;l<5;l++)
            {
                double coef=w*j[l];
                for(int k=0;k<5;k++)normal[l*6+k]+=coef*j[k];
                normal[l*6+5]+=coef*distance;
            }
        }
        return new(pose,total/Math.Max(100,mass),candidates,hits,count>0?Math.Sqrt(error/count):radius);
    }

    public Match Align(CameraPose initial,int radius,int iterations,int locked=0)
    {
        if(radius is <1 or >36 || iterations is <0 or >100 || locked is <0 or >31)
            throw new ArgumentException("Invalid fitting budget");
        var current=initial;
        Span<double> normal=stackalloc double[30],change=stackalloc double[5];
        for(int k=0;k<iterations;k++)
        {
            int r=3+(int)Math.Round((radius-3)*Math.Pow(1-k/(double)iterations,1.5));
            var fit=Measure(current,r,normal);
            if(fit.Candidates<100 || fit.Inliers<12)break;
            for(int i=0;i<5;i++)
            {
                normal[i*7]+=(locked&(1<<i))!=0?1e18:Math.Max(5,normal[i*7]*.003);
                for(int l=i+1;l<5;l++)
                {
                    double pivot=normal[l*6+i]/normal[i*7];
                    for(int n=i+1;n<6;n++)normal[6*l+n]-=normal[6*i+n]*pivot;
                }
            }
            for(int i=4;i>=0;i--)
            {
                double value=normal[6*i+5];
                for(int l=i+1;l<5;l++)value-=normal[6*i+l]*change[l];
                change[i]=value/normal[7*i];
            }
            double delta=0;
            for(int i=0;i<5;i++)delta+=Math.Abs(change[i]);
            if(delta<.002 && r<=4)break;
            double gain=Math.Min(1.22,r*1.6/delta);
            current=new(current.X+gain*change[0],current.Y+gain*change[1],current.Z+gain*change[2],
                current.Yaw+gain*change[3],current.Pitch+gain*change[4]);
        }
        return Measure(current,3,Span<double>.Empty);
    }

    public static void Fit(string cache,string group,string raw,string seeds,string result,string lens)
    {
        const int w=512,h=288;
        var ic=CultureInfo.InvariantCulture;
        var model=new SurfaceProjection(cache,group,w,h,double.Parse(lens,ic));
        var registration=new SceneRegistration(model);
        var clock=Stopwatch.StartNew();
        using var input=File.OpenRead(raw);
        using var output=new StreamWriter(File.Open(result,FileMode.CreateNew,FileAccess.Write));
        var pixels=new byte[w*h];
        int previous=-1,rows=0;
        output.WriteLine("frame,x,y,z,yaw,pitch,score,features,inliers,rms");
        foreach(string row in File.ReadLines(seeds))
        {
            if(row.StartsWith('#') || string.IsNullOrWhiteSpace(row))continue;
            var p=row.Split(',').Select(x=>double.Parse(x,ic)).ToArray();
            if(p.Length!=9 || p.Any(x=>!double.IsFinite(x)) || p[0]<0 || p[0]%1!=0)
                throw new InvalidDataException("Use frame,x,y,z,yaw,pitch,radius,steps,locks");
            int frame=checked((int)p[0]);
            if(frame!=previous)
            {
                input.Position=(long)frame*pixels.Length;
                input.ReadExactly(pixels);
                registration.Frame(pixels);
                previous=frame;
            }
            var m=registration.Align(new(p[1],p[2],p[3],p[4],p[5]),(int)p[6],(int)p[7],(int)p[8]);
            var d=m.Pose;
            output.WriteLine(FormattableString.Invariant($"{frame},{d.X:F4},{d.Y:F4},{d.Z:F4},{d.Yaw:F4},{d.Pitch:F4},{m.Score:F5},{m.Candidates},{m.Inliers},{m.Error:F4}"));
            rows++;
        }
        Console.WriteLine(FormattableString.Invariant($"REGISTER_OK samples={rows} time={clock.Elapsed.TotalSeconds:F2}s scene={model.Revision}"));
    }

    // A bank of visibility probes supports global relocalization after cuts.
    // Each entry is independent and holds paired luminance and inverse depth.
    internal static void Atlas(string path,string group,string centers,string output,string lens)
    {
        var ic=CultureInfo.InvariantCulture;
        var model=new SurfaceProjection(path,group,512,288,double.Parse(lens,ic));
        using var w=new BinaryWriter(File.Open(output,FileMode.CreateNew,FileAccess.Write));
        w.Write("HVA1"u8);
        w.Write(model.Width);w.Write(model.Height);w.Write(model.Focal);
        int count=0;
        foreach(string row in File.ReadLines(centers))
        {
            if(row.StartsWith('#') || string.IsNullOrWhiteSpace(row))continue;
            var p=row.Split(',').Select(x=>double.Parse(x,ic)).ToArray();
            if(p.Length!=5 || p.Any(x=>!double.IsFinite(x)))throw new InvalidDataException("Invalid camera center");
            model.Evaluate(new(p[0],p[1],p[2],p[3],p[4]));
            foreach(double value in p)w.Write(value);
            w.Write(model.Values);
            w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>(model.InverseDepth));
            count++;
        }
        Console.WriteLine($"VISIBILITY_OK probes={count} scene={model.Revision}");
    }
}
#endif
