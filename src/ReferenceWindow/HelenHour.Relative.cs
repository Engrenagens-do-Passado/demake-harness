#if HELEN_PROFILES && HELENUI && LONGPLAY && HELEN_CAMERA
using System.Text.Json;
using System.Text.Json.Serialization;
using CameraTrack;
using PcProfiles;
using Files = PcProfiles.Files;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static partial class HourCamera
{
    // A new coordinate system for every connected reconstruction. The first
    // optical axis becomes +X, left is +Y, up is +Z. No assumption of a level
    // floor, player motion or common scale between disconnected clips.
    static Fit? LocalBasis(List<PoseJson> poses)
    {
        if(poses.Count<10)return null;
        var first=poses[0];
        var origin=Vec(first.C);
        double span=poses.Max(p=>V.Distance(origin,Vec(p.C)));
        if(!double.IsFinite(span) || span<1e-5)return null;
        var rotation=Q.Normalize(Basis(0,0)*Quaternion(first.Q));
        return new Fit(rotation,1/span,-(float)(1/span)*V.Transform(origin,rotation));
    }

    internal sealed record Flow(double H,double P);
    // The annotation timeline is sparse. An unlabelled interval may still
    // supply image motion in a selected clip, never a gameplay action.
    static bool Trackable(string label)=>label is "gameplay" or "vehicle" or "unknown";

    internal static (Flow?[] Samples,bool[] Play,string Hash) ReadFlow(string dir,HelenHour.Source source,int offset,int count)
    {
        var report=Path.Combine(dir,"movimento.json");
        var path=Path.Combine(dir,"movimento.csv");
        using var doc=JsonDocument.Parse(File.ReadAllBytes(report));
        var m=doc.RootElement;
        var hash=Catalog.Hash(path);
        if(m.GetProperty("game").GetString()!=source.Slug || m.GetProperty("sourceSha256").GetString()!=source.Sha256 ||
           m.GetProperty("csvSha256").GetString()!=hash || m.GetProperty("frames").GetInt32()!=source.Frames ||
           Math.Abs(m.GetProperty("fps").GetDouble()-source.Rate)>1e-5)
            throw new InvalidDataException("Wrong optical flow source");
        using var reader=File.OpenText(path);
        if(reader.ReadLine()!="frame,seconds,mode,points,cells,support,yawLeftDeg,pitchUpDeg,movementSupport,forwardDirection,rightDirection")
            throw new InvalidDataException("Unexpected optical flow columns");
        var result=new Flow?[count];
        var play=new bool[count];
        for(int i=0;i<offset+count;i++)
        {
            var row=(reader.ReadLine()??throw new EndOfStreamException()).Split(',');
            if(row.Length!=11 || int.Parse(row[0],Inv)!=i || Math.Abs(double.Parse(row[1],Inv)*source.Rate-i)>.01)
                throw new InvalidDataException("Discontinuous optical flow clock");
            if(i<offset || !Trackable(row[2]))continue;
            play[i-offset]=true;
            if(Number(row[5])<.38 || row[6]=="" || row[7]=="")continue;
            result[i-offset]=new Flow(Number(row[6]),Number(row[7]));
        }
        return(result,play,hash);
    }

    static Flow?[] ReadGuide(TextReader reader,int frames,int offset,bool[] play)
    {
        if(reader.ReadLine()!=HelenHour.MotionColumns || offset<0 || offset>frames-play.Length)
            throw new InvalidDataException("Unexpected depth motion columns or interval");
        var result=new Flow?[play.Length];
        for(int i=0;i<frames;i++)
        {
            var fields=(reader.ReadLine()??throw new EndOfStreamException()).Split(',');
            if(fields.Length!=13 || !int.TryParse(fields[0],Inv,out int frame) || frame!=i ||
               !int.TryParse(fields[1],Inv,out int count) || count is <0 or >4096)
                throw new InvalidDataException("Discontinuous depth motion clock");
            double f=Number(fields[2]),q=Number(fields[3]),h=Number(fields[4]),p=Number(fields[5]),r=Number(fields[6]);
            double m=Number(fields[7]),x=Number(fields[8]),y=Number(fields[9]),z=Number(fields[10]);
            if(f is <120 or >1600 || q is <0 or >1 || m<0 || m>q || x*x+y*y+z*z>1.002 ||
               h*h+p*p+r*r>576.05 || Number(fields[11])<0 || Number(fields[12]) is <0 or >1.25f ||
               (q>0 ? count<24 || i==0 : h!=0 || p!=0 || r!=0))
                throw new InvalidDataException($"Invalid depth motion at frame {i}");
            int k=i-offset;
            if(k>0 && k<play.Length && play[k] && play[k-1] && q>=.38f)result[k]=new Flow(h,p);
        }
        if(reader.ReadLine()!=null)throw new InvalidDataException("Extra depth motion rows");
        return result;
    }

    static TrackJson InPlay(TrackJson track,bool[] play,int step)
    {
        var poses=track.Poses.Where(p=>play[p.Frame]).OrderBy(p=>p.Frame).ToList();
        return Supported(track with {Poses=poses,Registered=poses.Count},step);
    }

    static (double H,double P) Change(PoseJson a,PoseJson b)
    {
        // Transform the next view into the first view. This small increment
        // avoids a wrap at 180 degrees and remains defined after a full turn.
        var rotation=Quaternion(a.Q)*Q.Conjugate(Quaternion(b.Q));
        return Angles(Basis(0,0)*rotation);
    }

    static double[] CompareFlow(List<PoseJson> poses,Flow?[] sample,int step)
    {
        var errors=new List<double>();
        for(int i=1;i<poses.Count;i++)
        {
            var a=poses[i-1];var b=poses[i];
            if(b.Frame-a.Frame!=step)continue;
            double h=0,p=0;
            bool ok=true;
            for(int j=a.Frame+1;j<=b.Frame;j++)
            {
                if(sample[j] is not { } value){ok=false;break;}
                h+=value.H;p+=value.P;
            }
            if(!ok)continue;
            var change=Change(a,b);
            errors.Add(Math.Sqrt(Math.Pow(Wrap(change.H-h),2)+Math.Pow(change.P-p,2)));
        }
        return errors.ToArray();
    }

    sealed record LocalAudit(int Id,int Poses,string Status,int Compared=0,double? MedianAngle=null,
        double? P90Angle=null,int WithDepth=0,double? MedianRank=null);
    static LocalAudit CrossCheck(TrackJson track,double focal,Flow?[] flow,int step)
    {
        var audit=new LocalAudit(track.Id,track.Registered,"insufficient-support");
        if(track.Camera.Model!="SIMPLE_RADIAL" || Math.Abs(track.Camera.Focal/focal-1)>.1 ||
           Math.Abs(track.Camera.K)>.12 || track.MeanReprojectionError>2)
            return audit with {Status="intrinsics-or-reprojection"};
        if(track.Registered<10 || track.Points<100 || LocalBasis(track.Poses)==null)return audit;
        var errors=CompareFlow(track.Poses,flow,step);
        if(errors.Length<8 || 5*errors.Length<track.Registered-1)
            return audit with {Status="insufficient-flow",Compared=errors.Length};
        var median=Percentile(errors);var p90=Percentile(errors,.9);
        return audit with {Status=median>1 || p90>2?"flow-disagreement":"relative",
            Compared=errors.Length,MedianAngle=median,P90Angle=p90};
    }
    static LocalAudit CheckDepth(LocalAudit audit,Dictionary<int,Depth> depth,List<PoseJson> poses)
    {
        var ranks=poses.Where(p=>depth[p.Frame].Rank.HasValue)
            .Select(p=>depth[p.Frame].Rank!.Value).ToArray();
        double? median=ranks.Length==0?null:Percentile(ranks);
        bool pass=ranks.Length>=8 && ranks.Length*2>=poses.Count && median>=.5;
        return audit with {Status=pass?"relative":"depth-disagreement",WithDepth=ranks.Length,MedianRank=median};
    }

    sealed record RelativeAudit(string Schema,int Offset,double Focal,int Frames,double Fps,int Width,int Height,int Step,
        string Game,string SourceSha256,string FlowSha256,string TrackSha256,string DepthSha256,
        List<LocalAudit> Components,Observation[] Poses,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? GuideSha256);

    internal static void Relative(string trackPath,string depthPath,string hour,int offset,double focal,string output,string? guide=null)
    {
        var data=Bundle(trackPath,depthPath,offset,focal);
        var dir=new DirectoryInfo(hour);
        var source=HelenHour.Inspect(dir.Parent!.FullName,dir.Name);
        if(Math.Abs(source.Rate-data.Fps)>1e-5 || data.Frames>source.Frames-offset)
            throw new InvalidDataException("Unmatched local clock");
        var (flow,play,hash)=ReadFlow(hour,source,offset,data.Frames);
        string? guideHash=null;
        if(guide!=null)
        {
            guideHash=HelenHour.GuideEvidence(hour,guide,source,hash);
            using var input=File.OpenText(Path.Combine(guide,"guia.csv"));
            flow=ReadGuide(input,source.Frames,offset,play);
        }
        string folder=Path.Combine(Path.ChangeExtension(trackPath,".colmap"),"text");
        var results=new List<LocalAudit>();
        var observations=new List<Observation>();
        foreach(var track in data.Tracks)
        {
            var supported=InPlay(track,play,data.Step);
            var audit=CrossCheck(supported,focal,flow,data.Step);
            if(audit.Status=="relative")
            {
                var depth=Measure(folder,data,track,depthPath);
                audit=CheckDepth(audit,depth,supported.Poses);
                if(audit.Status=="relative")
                {
                    var keep=supported.Poses.Where(p=>depth[p.Frame].Rank>=.25).ToList();
                    var model=LocalBasis(keep);
                    if(model==null)audit=audit with {Status="insufficient-baseline"};
                    else foreach(var p in keep)observations.Add(Observe(p,model,offset,track.Id,depth[p.Frame]));
                }
            }
            results.Add(audit);
            Console.WriteLine($"HELEN_RELATIVE id={track.Id} result={audit.Status} pairs={audit.Compared} median={audit.MedianAngle:F3} p90={audit.P90Angle:F3} rho={audit.MedianRank:F3}");
        }
        var poses=observations.OrderBy(p=>p.Model).ThenBy(p=>p.Frame).ToArray();
        Files.Save(output,new RelativeAudit("helenui-relative-v1",offset,focal,data.Frames,data.Fps,
            data.Width,data.Height,data.Step,source.Slug,source.Sha256,hash,Catalog.Hash(trackPath),
            Catalog.Hash(depthPath),results,poses,guideHash));
        Console.WriteLine($"HELEN_LOCAL_TRACKS usable={poses.Length} strong={poses.Count(p=>p.Weight>=.5)}");
    }

    static void TestRelative(Action<bool,string> require)
    {
        const string observed=HelenHour.MotionColumns+"\n0,0,240,0,0,0,0,0,0,0,0,0,0\n"+
            "1,95,240,.8,1.2,-.1,0,.4,1,0,0,.16,.5\n2,80,240,.38,-2,1,0,0,0,0,0,.2,0\n"+
            "3,86,240,.379,2,-1,0,0,0,0,0,.2,0\n";
        var directions=ReadGuide(new StringReader(observed),4,1,[true,true,true]);
        require(directions is [null,{H:-2,P:1},null],"absolute frame offset and depth support threshold");
        require(ReadGuide(new StringReader(observed),4,0,[true,false,true,true]).All(v=>v==null),"skip both sides of a menu");
        foreach(string bad in new[]{observed.Replace(".379","NaN"),observed.Replace("2,80","1,80"),
                     observed.Replace("1.2,-.1","100,-.1"),observed+"extra\n"})
        {
            bool failed=false;
            try{ReadGuide(new StringReader(bad),4,0,[true,true,true,true]);}
            catch(InvalidDataException){failed=true;}
            require(failed,"invalid depth motion observations");
        }
        var poses=new List<PoseJson>();
        var flow=new Flow?[24];
        var good=new Dictionary<int,Depth>();
        var start=new V(-5,-6,5);
        Q system=Q.Normalize(new Q(-.22f,.45f,-.71f,.99f));
        for(int i=0;i<24;i++)
        {
            var r=Q.Conjugate(Basis(170+2*i,0))*system;
            if(i%2!=0)r=-r;
            var x=start+V.Transform(V.UnitZ*i,Q.Conjugate(poses.Count==0?r:Quaternion(poses[0].Q)));
            poses.Add(new PoseJson(i,[x.X,x.Y,x.Z],[r.W,r.X,r.Y,r.Z],[]));
            flow[i]=i==0?null:new Flow(2,0);
            good.Add(i,new Depth(15,.8));
        }
        var track=new TrackJson(4,0,23,24,450,.4,new CameraJson("SIMPLE_RADIAL",240,320,180,0),poses,[]);
        var model=LocalBasis(poses)!;
        require(Trackable("unknown") && !Trackable("menu") && !Trackable("loading") &&
            !Trackable("cinematic") && !Trackable("dialogue"),"unlabelled motion versus explicit overlays");
        var visible=InPlay(track,Enumerable.Range(0,24).Select(i=>i<14 || i==23).ToArray(),1);
        require(visible.Registered==14 && visible.Poses[^1].Frame==13,"exclude menu and orphan frames");
        require(V.Distance(model.Position(poses[0]),V.Zero)<1e-5 &&
                V.Distance(model.Position(poses[^1]),V.UnitX)<1e-5 &&
                Math.Abs(model.Orientation(poses[^1]).yaw-46)<.0001,"relative axes and scale");
        var audit=CrossCheck(track,240,flow,1);
        require(audit is {Status:"relative",Compared:23,MedianAngle:<.001},"optical flow and turn across 180");
        require(CheckDepth(audit,good,poses).Status=="relative","depth order");
        require(CheckDepth(audit,good.ToDictionary(x=>x.Key,x=>new Depth(15,-.5)),poses).Status=="depth-disagreement","inverted depth");
        require(CrossCheck(track,240,new Flow?[24],1).Status=="insufficient-flow","missing motion");
        require(CrossCheck(track,240,Enumerable.Repeat(new Flow(-2,0),24).ToArray(),1).Status=="flow-disagreement","wrong turn");
        var sparse=poses.Where(p=>p.Frame%3==0).ToList();
        flow[5]=null;
        var errors=CompareFlow(sparse,flow,3);
        require(errors.Length==6 && errors.Max()<.001,"incomplete image interval");
        require(LocalBasis(Enumerable.Repeat(poses[0],20).ToList())==null,"zero relative span");
    }
}
#endif
