#if HELEN_PROFILES && HELENUI && LONGPLAY && HELEN_CAMERA
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using CameraTrack;
using PcProfiles;
using Files = PcProfiles.Files;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace helengine.demake.unreal3.ReferenceWindow;

// CameraTrack estimates one arbitrary similarity per connected component.
// Fit orientation from each reference view first, then positive scale and origin
// from useful baselines. This also works on a nearly straight path.
internal static partial class HourCamera
{
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    const double Deg=180/Math.PI;
    static float Number(string s)
    {
        float value=float.Parse(s,NumberStyles.Float,Inv);
        return float.IsFinite(value)?value:throw new InvalidDataException("Nonfinite input");
    }
    static V Vec(double[] v)=>new((float)v[0],(float)v[1],(float)v[2]);
    static Q Quaternion(double[] wxyz)=>Q.Normalize(new Q((float)wxyz[1],(float)wxyz[2],(float)wxyz[3],(float)wxyz[0]));
    // +Z up, azimuth from +X towards +Y, elevation positive upwards.
    // Camera image coordinates run right, down, forward (COLMAP).
    static Q Basis(double yaw,double pitch)
    {
        var (sh,ch)=MathF.SinCos((float)(yaw/Deg));
        var (sp,cp)=MathF.SinCos((float)(pitch/Deg));
        return Q.Normalize(Q.CreateFromRotationMatrix(new Matrix4x4(
            sh,-ch,0,0, sp*ch,sp*sh,-cp,0, cp*ch,cp*sh,sp,0, 0,0,0,1)));
    }
    static (double yaw,double pitch) Angles(Q q)
    {
        var f=V.Transform(V.UnitZ,q);
        return(Math.Atan2(f.Y,f.X)*Deg,Math.Atan2(f.Z,Math.Sqrt(f.X*f.X+f.Y*f.Y))*Deg);
    }
    static double Wrap(double degrees)=>Math.IEEERemainder(degrees,360);
    static double Percentile(IEnumerable<double> source,double fraction=.5)
    {
        var values=source.Order().ToArray();
        double p=(values.Length-1)*fraction;
        int i=(int)Math.Floor(p);
        return values[i]+(values[(int)Math.Ceiling(p)]-values[i])*(p-i);
    }
    sealed record Mark(int Frame,V Eye,double Yaw,double Pitch,double Weight);
    sealed record Pair(PoseJson Pose,Mark Mark);
    sealed record Fit(Q Rotation,double Scale,V Offset)
    {
        public V Position(PoseJson p)=>Offset+(float)Scale*V.Transform(Vec(p.C),Rotation);
        public (double yaw,double pitch) Orientation(PoseJson p)=>Angles(Rotation*Q.Conjugate(Quaternion(p.Q)));
        public double Error(Pair a)=>V.Distance(Position(a.Pose),a.Mark.Eye);
        public double Delta(Pair a)
        {
            var (h,p)=Orientation(a.Pose);
            return Math.Sqrt(Math.Pow(Wrap(h-a.Mark.Yaw),2)+Math.Pow(p-a.Mark.Pitch,2));
        }
    }
    static Fit? Solve(Pair[] pairs)
    {
        if(pairs.Length<4)return null;
        Q q=default;
        foreach(var a in pairs)
        {
            var r=Basis(a.Mark.Yaw,a.Mark.Pitch)*Quaternion(a.Pose.Q);
            q+=Q.Dot(q,r)<0?-r:r;
        }
        q=Q.Normalize(q);
        V x0=V.Zero,y0=V.Zero;
        foreach(var a in pairs)
        {
            x0+=V.Transform(Vec(a.Pose.C),q);
            y0+=a.Mark.Eye;
        }
        x0/=pairs.Length;
        y0/=pairs.Length;
        double dot=0,xx=0,yy=0;
        foreach(var a in pairs)
        {
            var x=V.Transform(Vec(a.Pose.C),q)-x0;
            var y=a.Mark.Eye-y0;
            dot+=V.Dot(x,y);
            xx+=x.LengthSquared();yy+=y.LengthSquared();
        }
        if(xx<1e-9 || yy<64*pairs.Length || dot<=0)return null;
        double scale=dot/xx;
        return double.IsFinite(scale)?new Fit(q,scale,y0-(float)scale*x0):null;
    }
    static Fit? Robust(Pair[] train)
    {
        var keep=train;
        Fit? model=null;
        for(int i=0;i<4;i++)
        {
            model=Solve(keep);
            if(model==null)return null;
            double distance=Math.Max(5,3*Percentile(keep.Select(model.Error)));
            double degrees=Math.Max(2,3*Percentile(keep.Select(model.Delta)));
            var stable=keep.Where(x=>model.Error(x)<=distance && model.Delta(x)<=degrees).ToArray();
            if(stable.Length==keep.Length)return model;
            keep=stable;
        }
        return Solve(keep);
    }

    static Mark[] Landmarks(string csv)
    {
        using var reader=File.OpenText(csv);
        if(reader.ReadLine()!="frame,x,y,z,yaw,pitch,weight")throw new InvalidDataException("Anchor header");
        var marks=new List<Mark>();
        while(reader.ReadLine() is { } line)
        {
            var p=line.Split(',');
            if(p.Length!=7)throw new InvalidDataException("Expected 7 columns");
            var item=new Mark(int.Parse(p[0],Inv),new V(Number(p[1]),Number(p[2]),Number(p[3])),Number(p[4]),Number(p[5]),Number(p[6]));
            if(item.Frame<0 || item.Pitch is < -90 or > 90 || item.Weight is <0 or >1)
                throw new InvalidDataException("Bad landmark");
            marks.Add(item);
        }
        if(marks.Select(a=>a.Frame).Distinct().Count()!=marks.Count)throw new InvalidDataException("Duplicate frame");
        return marks.ToArray();
    }
    sealed record Audit(int Id,int Poses,int Overlap,string Status,int Test=0,
                        double? MedianError=null,double? P90Error=null,double? MedianAngle=null,
                        double? P90Angle=null,double? Scale=null);
    sealed record Observation(int Frame,int Model,double X,double Y,double Z,double Yaw,double Pitch,
                              int Features,int DepthSamples,double? DepthRho,double Weight);
    static (Audit Audit,Fit? Transform) Calibrate(TrackJson t,int start,Mark[] anchors,double focal)
    {
        var matches=t.Poses.Join(anchors.Where(a=>a.Weight>=.45),p=>start+p.Frame,a=>a.Frame,(p,a)=>new Pair(p,a)).OrderBy(a=>a.Mark.Frame).ToArray();
        var baseResult=new Audit(t.Id,t.Registered,matches.Length,"insufficient-support");
        if(t.Camera.Model!="SIMPLE_RADIAL" || Math.Abs(t.Camera.Focal/focal-1)>.1 || Math.Abs(t.Camera.K)>.12 ||
           t.MeanReprojectionError>2)
            return(baseResult with {Status="intrinsics-or-reprojection"},null);
        if(matches.Length<8 || t.Registered<10 || t.Points<100)return(baseResult,null);
        // Keep every third matching landmark completely outside fitting.
        var test=matches.Where((_,i)=>i%3==0).ToArray();
        var train=matches.Where((_,i)=>i%3!=0).ToArray();
        var check=Robust(train);
        if(check==null)return(baseResult with {Status="degenerate-baseline"},null);
        var errors=test.Select(check.Error).ToArray();
        var angles=test.Select(check.Delta).ToArray();
        var r=baseResult with {Test=test.Length,MedianError=Percentile(errors),P90Error=Percentile(errors,.9),
            MedianAngle=Percentile(angles),P90Angle=Percentile(angles,.9),Scale=check.Scale};
        if(r.MedianError>6 || r.P90Error>12 || r.MedianAngle>1 || r.P90Angle>2)
            return(r with {Status="held-out-error"},null);
        var final=Robust(matches);
        if(final==null || Math.Abs(final.Scale/check.Scale-1)>.05)return(r with {Status="unstable-scale"},null);
        return(r with {Status="accepted",Scale=final.Scale},final);
    }

    // A landmark can be matched again after a cut or a return to the same
    // corridor. Require at least three nearby registrations on this track.
    // This keeps a lone false match out of both the fit and the directions.
    static bool Connected(ISet<int> frames,int frame,int step)
    {
        if(step<=0 || !frames.Contains(frame))return false;
        int count=1;
        for(int sign=-1;sign<=1;sign+=2)
        {
            int current=frame;
            for(int missing=0;missing<3;)
            {
                current+=sign*step;
                if(!frames.Contains(current)){missing++;continue;}
                if(++count==3)return true;
                missing=0;
            }
        }
        return false;
    }

    static TrackJson Supported(TrackJson track,int step)
    {
        // Small components always fail the support gate. Preserve their
        // raw counts in the audit to explain why they did not qualify.
        if(track.Registered<10)return track;
        var frames=track.Poses.Select(p=>p.Frame).ToHashSet();
        var usable=track.Poses.Where(p=>Connected(frames,p.Frame,step)).ToList();
        return track with {Registered=usable.Count,Poses=usable};
    }

    static DocumentJson Bundle(string trackPath,string depthPath,int offset,double focal)
    {
        var data=Files.Read<DocumentJson>(trackPath);
        if(data.Schema!=TrackDocument.Schema || data.Frames<=0 || data.Width*9!=data.Height*16 ||
           data.Fps<=0 || data.Step<=0 || offset<0 || !double.IsFinite(focal) || focal<=0 ||
           data.Tracks.Select(t=>t.Id).Distinct().Count()!=data.Tracks.Count)
            throw new InvalidDataException("Unexpected CameraTrack document");
        Clock(depthPath,data);
        foreach(var track in data.Tracks)
        {
            if(track.Poses.Count!=track.Registered || track.Poses.Any(p=>p.Frame<0 || p.Frame>=data.Frames ||
                 p.Frame%data.Step!=0 || p.Q.Length!=4 || p.C.Length!=3 || p.C.Any(v=>!double.IsFinite(v)) ||
                 p.Q.Any(v=>!double.IsFinite(v)) || Math.Abs(p.Q.Sum(v=>v*v)-1)>.0001) ||
                 track.Poses.Select(p=>p.Frame).Distinct().Count()!=track.Registered)
                throw new InvalidDataException("Bad poses");
        }
        return data;
    }

    static Observation Observe(PoseJson p,Fit model,int offset,int id,Depth d)
    {
        V eye=model.Position(p);
        var (yaw,pitch)=model.Orientation(p);
        // Near/far ordering helps reject a geometrically plausible pose over
        // the wrong parts of the image. Depth has no metric scale here.
        double confidence=d.Rank switch {
            null=>0, <.25=>0, <.5=>.2, <.7=>.5, _=>.88 };
        double weight=confidence*Math.Min(1,Math.Sqrt(d.Count/42d));
        return new Observation(offset+p.Frame,id,eye.X,eye.Y,eye.Z,
            yaw,pitch,p.Pts.Length,d.Count,d.Rank,weight);
    }
    internal static void Align(string trackPath,string depthPath,string marksPath,int offset,double focal,string output)
    {
        var data=Bundle(trackPath,depthPath,offset,focal);
        var marks=Landmarks(marksPath);
        string folder=Path.Combine(Path.ChangeExtension(trackPath,".colmap"),"text");
        var results=new List<Audit>();
        var observations=new List<Observation>();
        foreach(var track in data.Tracks)
        {
            var supported=Supported(track,data.Step);
            var (audit,model)=Calibrate(supported,offset,marks,focal);
            results.Add(audit);
            Console.WriteLine($"HELEN_ALIGNMENT id={track.Id} result={audit.Status} landmarks={audit.Overlap} heldout={audit.Test} median={audit.MedianError:F3} angle={audit.MedianAngle:F3}");
            if(model==null)continue;
            var depth=Measure(folder,data,track,depthPath);
            foreach(var p in supported.Poses)
                observations.Add(Observe(p,model,offset,track.Id,depth[p.Frame]));
        }
        var selected=observations.GroupBy(p=>p.Frame).Select(g=>g.OrderByDescending(p=>p.Weight)
            .ThenByDescending(p=>p.DepthSamples).First()).OrderBy(p=>p.Frame).ToArray();
        Files.Save(output,new {
            schema="helenui-alignment-v1",offset,focal,data.Frames,data.Fps,data.Width,data.Height,data.Step,
            trackSha256=Catalog.Hash(trackPath),depthSha256=Catalog.Hash(depthPath),marksSha256=Catalog.Hash(marksPath),
            components=results,poses=selected
        });
        Console.WriteLine($"HELEN_GUIDES accepted={results.Count(r=>r.Status=="accepted")} registered={selected.Length} usable={selected.Count(p=>p.Weight>0)} strong={selected.Count(p=>p.Weight>=.5)}");
    }

    internal static void Test()
    {
        static void Require(bool ok,string name)
        {
            if(!ok)throw new InvalidDataException("Camera regression failed "+name);
        }
        var rotation=Q.Normalize(new Q(.22f,-.62f,.093f,.7f));
        var origin=new V(511,942,245);
        var marks=new List<Mark>();
        var poses=new List<PoseJson>();
        for(int i=0;i<30;i++)
        {
            V c=new V(2*i,MathF.Sin(i),MathF.Cos(i));
            var yaw=169+3*i;
            var pitch=-50+2*i;
            var q=Q.Conjugate(Basis(yaw,pitch))*rotation;
            if(i%2==1)q=-q;
            marks.Add(new Mark(500+i,origin+V.Transform(c,rotation)*3,yaw,pitch,1));
            poses.Add(new PoseJson(i,[c.X,c.Y,c.Z],[q.W,q.X,q.Y,q.Z],[]));
        }
        var track=new TrackJson(0,0,29,30,320,.7,new CameraJson("SIMPLE_RADIAL",240,320,180,0),poses,[]);
        var (audit,fit)=Calibrate(track,500,marks.ToArray(),240);
        Require(audit is {Status:"accepted",Test:10,MedianError:<.001,MedianAngle:<.001} &&
                fit!=null && Math.Abs(fit.Scale-3)<.0001,"similarity and orientation");
        Require(Calibrate(track,500,marks.Select(m=>m with {Eye=origin}).ToArray(),240).Transform==null,"static view");
        Require(Calibrate(track,500,marks.Select(m=>m with {Eye=-m.Eye}).ToArray(),240).Transform==null,"negative scale");
        Require(Calibrate(track,500,marks.ToArray(),480).Transform==null,"bad intrinsics");
        Require(Calibrate(track,500,marks.Select((m,i)=>i%3==0?m with {Eye=m.Eye+new V(70,0,0)}:m).ToArray(),240)
                    .Transform==null,"held-out mismatch");
        var xs=Enumerable.Range(0,36).Select(i=>(double)(i/2)).ToArray();
        Require(Spearman(xs,xs)==1 && Spearman(xs,xs.Reverse().ToArray())==-1 &&
            Spearman(xs,new double[36])==null && Spearman(xs[..8],xs[..8])==null,"relative depth");
        var support=new HashSet<int>{0,3,6,15,468,471};
        Require(Connected(support,0,3) && Connected(support,6,3) && Connected(support,15,3)
            && !Connected(support,468,3) && !Connected(support,471,3)
            && !Connected(support,9,3),"fragment cannot support a camera correction");
        TestRelative(Require);
        TestDepthFlow(Require);
        Console.WriteLine("HELEN_GEOMETRY_OK");
    }

    static void TestDepthFlow(Action<bool,string> require)
    {
        const double f=240,one=f*Math.PI/180;
        var features=new List<DepthFlow.Feature>();
        for(int i=0;i<160;i++)
        {
            double x=(i%16-7.5)/7,y=(i/16-4.5)/7;
            double d=(i*37%161)/164d;
            double u=one*(1.25*(1+x*x)-.6*x*y+.18*y)+(5*x-3)*(d+.18);
            double v=one*(-.6*(1+y*y)+1.25*x*y-.18*x)+(5*y+1.5)*(d+.18);
            int cell=i%16*6/16+6*(i/16*4/10);
            features.Add(new(x,y,u,v,d,cell));
        }
        var raw=features.ToArray();
        var fit=DepthFlow.Estimate(raw,f);
        require(fit.Support>.65 && Math.Abs(fit.Yaw-1.25)<.02 && Math.Abs(fit.Pitch+.6)<.02 &&
            Math.Abs(fit.Roll-.18)<.02 && fit.Right>.47 && fit.Down<-.2 && fit.Forward>.78,
            "separate camera rotation and translation under affine inverse depth");
        for(int i=0;i<raw.Length;i+=7)raw[i]=raw[i] with {U=21,V=-17};
        fit=DepthFlow.Estimate(raw,f);
        require(fit.Support>.55 && Math.Abs(fit.Yaw-1.25)<.08 && Math.Abs(fit.Pitch+.6)<.08,
            "moving foreground");
        require(DepthFlow.Estimate(raw[..12],f).Support==0 &&
            DepthFlow.Estimate(raw.Select(p=>p with {Near=.1}).ToArray(),f).Support==0 &&
            DepthFlow.Estimate(raw.Select(p=>p with {Cell=4}).ToArray(),f).Support==0,
            "no depth motion without spatial support");
        var resting=features.Select(p=>p with {U=0,V=0}).ToArray();
        fit=DepthFlow.Estimate(resting,f);
        require(fit.Support>.6 && fit.Yaw==0 && fit.Pitch==0 && fit.Move==0,"static camera");
        var pan=features.Select(p=>p with {U=-2*one*(1+p.X*p.X),V=-2*one*p.X*p.Y}).ToArray();
        fit=DepthFlow.Estimate(pan,f);
        require(fit.Support>.6 && Math.Abs(fit.Yaw+2)<.01 && fit.Move==0,"pure turn without travel");
    }
}
#endif
