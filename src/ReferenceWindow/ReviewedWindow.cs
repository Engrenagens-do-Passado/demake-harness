using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

/// <summary>Align previously reviewed image landmarks to a private, structurally validated clock report.</summary>
internal static class ReviewedWindow {
    internal sealed record Anchor(string Name,int Frame,string Kind,string Edge);
    internal sealed record Exclusion(int Start,int End,string Reason);
    internal sealed record Plan(string Game,string VideoSha256,string InputSha256,int Rate,int Start,int Count,
        int AlignmentRadiusMs,int MaxResidualMs,Anchor[] Anchors,Exclusion[] Exclude);
    internal sealed record Window(int Start,int End);
    internal sealed record Matched(string Name,int Frame,double OffsetSeconds,double ResidualMs);
    internal sealed record Result(double OffsetSeconds,double WorstResidualMs,Matched[] Matches,Window[] Windows);

    static void Check(bool ok,string problem){if(!ok)throw new InvalidDataException(problem);}
    static Result Calculate(Plan p,int length,double prior,ClockPair.Burst[] events,ClockSpan[] active,ClockPair.Gap[]? gaps=null) {
        Check(p.Rate is >=1 and <=480&&length>0&&p.Start>=0&&p.Start<length&&p.Count>0&&p.Count<=length-p.Start,
            "invalid_frame_request");
        Check(double.IsFinite(prior)&&p.AlignmentRadiusMs is >0 and <=500&&p.MaxResidualMs>0&&p.MaxResidualMs<=p.AlignmentRadiusMs,
            "invalid_search_range");
        Check(p.Anchors is {Length:>=3 and <=50}&&p.Anchors.Select(a=>a.Name).Distinct().Count()==p.Anchors.Length&&
            p.Anchors.Select(a=>a.Frame).Distinct().Count()==p.Anchors.Length,"ambiguous_anchor_names");
        var matched=new List<Matched>();
        var distinct=new HashSet<(string,string,long)>();
        bool Reliable(double start,double end)=>gaps==null||gaps.All(g=>g.End<=start||g.Start>=end);
        foreach(var a in p.Anchors) {
            Check(a.Frame>=0&&a.Frame<length&&a.Edge is "start" or "end"&&!string.IsNullOrWhiteSpace(a.Name),"invalid_anchor");
            double seconds=a.Frame/(double)p.Rate;
            var timings=events.Where(b=>b.Kind==a.Kind).Select(b=>a.Edge=="start"?b.Start:b.End)
                .Where(ms=>Math.Abs(1000*(seconds-prior)-ms)<=p.AlignmentRadiusMs).ToArray();
            Check(timings.Length==1,"missing_or_ambiguous_transition: "+a.Name);
            Check(Reliable(timings[0]-1,timings[0]+1),"gap_at_anchor");
            Check(distinct.Add((a.Kind,a.Edge,timings[0])),"reused_transition");
            matched.Add(new(a.Name,a.Frame,seconds-timings[0]/1000d,0));
        }
        var sorted=matched.Select(a=>a.OffsetSeconds).Order().ToArray();
        var shift=.5*(sorted[(sorted.Length-1)/2]+sorted[sorted.Length/2]);
        var adjusted=matched.Select(a=>a with{ResidualMs=(a.OffsetSeconds-shift)*1000}).ToArray();
        double worst=adjusted.Max(a=>Math.Abs(a.ResidualMs));
        Check(worst<=p.MaxResidualMs,"inconsistent_anchors");
        int head=p.Start,remaining=p.Count;
        var windows=new List<Window>();
        void Take(int end) {
            int n=Math.Min(remaining,end-head);
            if(n<=0)return;
            double InputMs(int f)=>1000*(f/(double)p.Rate-shift);
            Check(active.Any(s=>s.ClosedByBoundary&&s.StartMs<=InputMs(head)&&s.EndMs>=InputMs(head+n)),"inactive_input_span");
            Check(Reliable(InputMs(head),InputMs(head+n)),"missing_samples_in_window");
            windows.Add(new(head,head+n));head+=n;remaining-=n;
        }
        foreach(var x in p.Exclude) {
            Check(x.Start>=head&&x.Start<x.End&&x.End<=length&&!string.IsNullOrWhiteSpace(x.Reason),"invalid_exclusion");
            Take(x.Start);
            Check(remaining>0,"exclusion_outside_window");
            head=x.End;
        }
        Take(length);
        Check(remaining==0&&windows.Sum(w=>w.End-w.Start)==p.Count,"unavailable_tail");
        return new(shift,worst,adjusted,windows.ToArray());
    }

    internal static int Run(string input,string selection,string output) {
        if(new[]{input,selection,output}.Any(x=>!Path.IsPathFullyQualified(x)||x.StartsWith(@"\\",StringComparison.Ordinal))||
            Path.Exists(output))throw new ArgumentException("Use absolute local paths and a new report.");
        var pair=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(input));
        var planBytes=File.ReadAllBytes(selection);
        var p=JsonSerializer.Deserialize<Plan>(planBytes,Program.Json)??throw new InvalidDataException("missing_plan");
        var clock=pair.GetProperty("clock").Deserialize<InputClockResult>(Program.Json)??throw new InvalidDataException("missing_clock");
        var events=pair.GetProperty("signals").Deserialize<ClockPair.Summary>(Program.Json)??throw new InvalidDataException("missing_events");
        var video=pair.GetProperty("video");
        var media=Program.Parse(video.GetProperty("media").GetRawText());
        var v=media.Tracks.Single(x=>x.Type=="video");
        Check(clock.StructurallyValid&&clock.Stops==1&&!clock.ActiveTailUnclosed&&
            (events.Gaps??[]).Length==clock.ActiveEventlessGapsOver100Ms&&
            (events.Gaps??[]).All(g=>g.Start>=0&&g.End-g.Start>100)&&
            (events.Gaps??[]).Sum(g=>g.End-g.Start)==clock.ActiveEventlessGapTotalMs&&
            p.Game==clock.GameId&&p.Game==pair.GetProperty("game").GetString()&&p.InputSha256==clock.Sha256&&
            p.VideoSha256==video.GetProperty("sha256").GetString()&&p.VideoSha256.Length==64&&p.InputSha256.Length==64&&
            events.Sources.Sum()==clock.Samples,"source_mismatch");
        Check(v.StartSeconds==0&&v.AverageFrameRate==p.Rate+"/1"&&v.NominalFrameRate==p.Rate+"/1"&&
            int.TryParse(v.FrameCount,out _),"expected_integer_frame_rate_and_zero_origin");
        var length=int.Parse(v.FrameCount!,System.Globalization.CultureInfo.InvariantCulture);
        var result=Calculate(p,length,pair.GetProperty("estimate").GetProperty("creation").GetDouble(),events.Intervals,clock.ActiveIntervals,events.Gaps);
        Program.WriteNew(output,new {
            version=1,p.Game,p.VideoSha256,p.InputSha256,verifiedFrames=length,clock.Samples,events.Sources,
            clock.ObservedActiveSeconds,clock.ObservedPausedSeconds,clock.ActiveEventlessGapsOver100Ms,
            planSha256=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(planBytes)),
            p.Rate,p.Count,seconds=p.Count/(double)p.Rate,p.Exclude,result,
            limits="Manually reviewed frame markers. Median response offset includes rendering and polling delay. " +
                "Frame counts use half-open intervals. File metadata does not verify decoded PTS. Active recording and image changes alone cannot establish gameplay."
        });
        Console.WriteLine(FormattableString.Invariant($"REVIEW_OK marks={result.Matches.Length} shift={result.OffsetSeconds:F6} maxMs={result.WorstResidualMs:F3} windows={result.Windows.Length} frames={p.Count} end={result.Windows[^1].End}"));
        return 0;
    }

    internal static void Tests(){
        var p=new Plan("g","v","c",10,20,30,100,40,
            [new("a",12,"a","start"),new("b",17,"b","end"),new("c",20,"c","start")],
            [new(21,26,"test"),new(35,44,"test")]);
        ClockPair.Burst[] entries=[new("a",190,330,1),new("b",600,700,1),new("c",1010,1350,1)];
        ClockSpan[] active=[new(0,6000,true)];
        var result=Calculate(p,70,1,entries,active);
        Check(Math.Abs(result.OffsetSeconds-1)<1e-8&&Math.Abs(result.WorstResidualMs-10)<1e-7&&
            result.Windows.SequenceEqual([new Window(20,21),new Window(26,35),new Window(44,64)]),"bad_synthetic_window");
        Calculate(p,70,1,entries,active,[new(5580,5890)]);
        void Reject(Plan request,int length=70,ClockPair.Burst[]? data=null,ClockSpan[]? spans=null,ClockPair.Gap[]? gaps=null){
            try{Calculate(request,length,1,data??entries,spans??active,gaps);}
            catch(InvalidDataException){return;}throw new InvalidDataException("accepted_invalid_review");
        }
        Reject(p,63);
        Reject(p with{MaxResidualMs=5});
        Reject(p with{Exclude=[new(21,26,"a"),new(25,27,"b")]});
        Reject(p with{Exclude=[new(65,67,"b")]});
        Reject(p with{Anchors=p.Anchors[..2]});
        Reject(p with{Anchors=[p.Anchors[0],p.Anchors[1],p.Anchors[0]]});
        Reject(p,data:[..entries,entries[0]]);
        Reject(p,data:entries[1..]);
        Reject(p,spans:[new(0,3333,true),new(3500,6200,true)]);
        Reject(p,spans:[new(0,6000,false)]);
        Reject(p,gaps:[new(1950,2190)]);
        Reject(p,gaps:[new(550,700)]);
    }
}
