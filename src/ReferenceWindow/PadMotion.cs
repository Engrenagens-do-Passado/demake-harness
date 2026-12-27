using System.Globalization;
using System.Text;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static class PadMotion {
    internal sealed record Segment(string Name,double Start,double End);
    internal sealed record Selection(double DeadZone,int SearchFrames,Segment[] Ranges);
    internal sealed record Vector(double? Dx,double? Dy,bool Reliable);
    internal sealed record Row(int Frame,double Time,Vector? Flow);
    internal sealed record Series(string SourceSha256,int First,int End,int Rate,Row[] Rows);
    readonly record struct Pad(long Ms,double X,double Y,bool Active);
    internal sealed record Candidate(int Shift,double Offset,int Valid,int Moving,double? Horizontal,double? Vertical,double? Score);
    sealed record Evaluation(Segment Range,int Frames,Candidate Creation,Candidate? Best,Candidate[] Trials);

    sealed class Covariance {
        int n;double u,v,uu,vv,uv;
        internal void Add(double x,double y){n++;u+=x;v+=y;uu+=x*x;vv+=y*y;uv+=x*y;}
        internal double? Value(){
            double a=n*uu-u*u,b=n*vv-v*v;
            return n<15||a<.00001||b<.00001?null:Math.Clamp((n*uv-u*v)/Math.Sqrt(a*b),-1,1);
        }
    }
    static void Check(bool condition,string issue){if(!condition)throw new InvalidDataException(issue);}
    static List<Pad> Read(byte[] content,double cutoff){
        var data=new List<Pad>();
        using var reader=new StringReader(new UTF8Encoding(false,true).GetString(content).TrimStart('\uFEFF'));
        if(reader.ReadLine()!=InputClock.PadHeader)throw new InvalidDataException("Controller header expected.");
        int start=InputClock.ContractHeader.Split(',').Length;
        while(reader.ReadLine() is string row){
            var fields=row.Split(',');
            long ms=long.Parse(fields[0],CultureInfo.InvariantCulture);
            double Axis(int i){
                double x=Math.Max(-1,short.Parse(fields[i],CultureInfo.InvariantCulture)/32767d);
                return Math.Abs(x)>cutoff?x:0;
            }
            data.Add(new(ms,Axis(start+4),Axis(start+5),fields[1] is "sample" or "mark"&&fields[start]!="0"));
        }
        return data;
    }

    static Evaluation Compare(Row[] frames,List<Pad> samples,int rate,double estimate,Segment s,int radius){
        Row[] region=frames.Where(f=>f.Time>=s.Start&&f.Time<s.End).ToArray();
        Check(region.Length>0,"empty_range");
        Candidate Measure(int adjustment){
            var h=new Covariance();var v=new Covariance();var both=new Covariance();
            double offset=estimate+adjustment/(double)rate;
            int i=-1,count=0,moving=0;
            foreach(var f in region){
                if(f.Flow is not {Reliable:true,Dx:double dx,Dy:double dy})continue;
                double ms=(f.Time-offset)*1000;
                while(i+1<samples.Count&&samples[i+1].Ms<=ms)i++;
                if(i<0||ms-samples[i].Ms>=50||!samples[i].Active)continue;
                var a=samples[i];
                // Looking right normally moves the scene to the left. The CSV uses upward-positive Y.
                h.Add(a.X,-dx);v.Add(a.Y,dy);
                both.Add(a.X,-dx);both.Add(a.Y,dy);
                count++;
                if(a.X!=0||a.Y!=0)moving++;
            }
            return new(adjustment,offset,count,moving,h.Value(),v.Value(),moving>=10?both.Value():null);
        }
        var trials=Enumerable.Range(-radius,2*radius+1).Select(Measure).ToArray();
        var best=trials.Where(x=>x.Score.HasValue).OrderByDescending(x=>x.Score).ThenBy(x=>Math.Abs(x.Shift)).FirstOrDefault();
        return new(s,region.Length,trials[radius],best,trials);
    }
    internal static int Run(string source,string csv,string series,string intervals,string output){
        if(new[]{source,csv,series,intervals,output}.Any(x=>!Path.IsPathFullyQualified(x)||x.StartsWith(@"\\",StringComparison.Ordinal))||
            Path.Exists(output))throw new ArgumentException("Use absolute local paths and a new report.");
        var pair=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(source));
        var clock=pair.GetProperty("clock").Deserialize<InputClockResult>(Program.Json)!;
        var file=File.ReadAllBytes(csv);
        string game=pair.GetProperty("game").GetString()!;
        var parsed=InputClock.Parse(file,Path.GetFileName(csv),game,clock.VideoStartUtcEstimate,clock.VideoDurationSeconds);
        Check(parsed.StructurallyValid&&parsed.Sha256==clock.Sha256,"wrong_input");
        var data=JsonSerializer.Deserialize<Series>(File.ReadAllBytes(series),Program.Json)!;
        var plan=JsonSerializer.Deserialize<Selection>(File.ReadAllBytes(intervals),Program.Json)!;
        Check(data.SourceSha256==pair.GetProperty("video").GetProperty("sha256").GetString()&&
            data.Rate is >=1 and <=480&&data.Rows.Length==data.End-data.First&&
            data.Rows.Select((f,i)=>f.Frame==i+data.First&&Math.Abs(f.Time-f.Frame/(double)data.Rate)<.00001).All(b=>b),"wrong_motion_series");
        Check(plan.DeadZone is >=0 and <=.95&&plan.SearchFrames is >=0 and <=120&&plan.Ranges is {Length:>0 and <=100}&&
            plan.Ranges.All(s=>s.Start>=data.First/(double)data.Rate&&s.End<=data.End/(double)data.Rate&&s.Start<s.End),"invalid_selection");
        var samples=Read(file,plan.DeadZone);
        var estimate=pair.GetProperty("estimate").GetProperty("creation").GetDouble();
        var results=plan.Ranges.Select(s=>Compare(data.Rows,samples,data.Rate,estimate,s,plan.SearchFrames)).ToArray();
        Program.WriteNew(output,new{game,data.SourceSha256,inputSha256=clock.Sha256,seriesSha256=Program.Hash(series),
            plan,estimate,results,limits="Correlation of right stick and reliable screen displacement only. The offset includes display response. Camera cuts, moving props, rail movement and repeated tests can confound a peak. No gameplay or latency inference."});
        foreach(var r in results)
            Console.WriteLine(FormattableString.Invariant($"MOTION {r.Range.Name} reliable={r.Creation.Valid}/{r.Frames} active={r.Creation.Moving} creation={r.Creation.Score:F3} best={r.Best?.Score:F3} delay={r.Best?.Shift} offset={r.Best?.Offset:F5} x={r.Best?.Horizontal:F3} y={r.Best?.Vertical:F3}"));
        return 0;
    }
    internal static void Tests(){
        var input=Enumerable.Range(0,120).Select(i=>new Pad(i*20,Math.Sin(i*2.01),Math.Cos(i*.723),true)).ToList();
        Row[] frames=input.Select((p,i)=>new Row(i,i/50d+.061,new Vector(-p.X,p.Y,i%5!=0))).ToArray();
        var s=new Segment("synthetic",.07,2.3);
        var e=Compare(frames,input,50,.0005,s,5);
        Check(e.Best is {Shift:3,Score:>.9999}&&e.Creation.Score<.95,"motion_alignment");
        Check(Compare(frames,input.Select(p=>p with{Active=false}).ToList(),50,.0005,s,5).Best==null,"inactive_samples");
        Check(Compare(frames,input.Select(p=>p with{X=0,Y=0}).ToList(),50,.0005,s,5).Best==null,"stationary_input");
        Check(Compare(frames.Select(f=>f with{Flow=null}).ToArray(),input,50,.0005,s,5).Best==null,"missing_vectors");
    }
}
