using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3.ReferenceWindow;

internal sealed record ClockIssue(string Code, long Count);
internal sealed record ClockSpan(long StartMs, long EndMs, bool ClosedByBoundary);
internal sealed record ClockDistribution(long Count, long? MinimumMs, double? MeanMs, long? P50Ms,
    long? P95Ms, long? P99Ms, long? MaximumMs, long Zero, long OneTo16, long From17To33,
    long From34To100, long From101To1000, long Over1000);
internal sealed record InputClockWindow(string Origin, double RequestedStartVideoSeconds, double RequestedEndVideoSeconds,
    double? AvailableStartVideoSeconds, double? AvailableEndVideoSeconds, long Expected30HzTicks,
    long ObservedSample30HzTicks, long FullyActive30HzTicks, long Samples, long Markers,
    double ActiveSeconds, long ActiveEventlessGapsOver100Ms, double? FirstSampleVideoSeconds,
    double? LastSampleVideoSeconds);
internal sealed partial record InputClockResult(string Schema, string GameId, string Sha256, long Bytes,
    string HeaderSha256, bool StructurallyValid, ClockIssue[] Issues, DateTimeOffset? InputNameStartUtc,
    DateTimeOffset VideoStartUtcEstimate, double VideoDurationSeconds, double? InputStartOffsetVideoSeconds,
    long Rows, long Samples, long Markers, long Starts, long Stops, long Pauses, long Resumes,
    long EqualTimestampPairs, long DecreasingTimestampPairs, long? FirstTimestampMs, long? LastTimestampMs,
    long? FirstSampleMs, long? LastSampleMs, long? StopMs, double RecordedSpanSeconds,
    double ObservedActiveSeconds, double ObservedPausedSeconds, bool ActiveTailUnclosed,
    ClockDistribution RowIntervals, ClockDistribution SampleIntervalsWithinActiveSegments,
    ClockDistribution ActiveEventlessIntervals, long ActiveEventlessGapsOver100Ms,
    long ActiveEventlessGapTotalMs, ClockSpan[] ActiveIntervals, InputClockWindow[] Windows, string[] Limits);

// Reads only snapshot structure and clocks. No input values, paths or raw rows enter a result or exception.
internal static partial class InputClock {
    // Campaign players also link this file alone for the CSV contract. Only the review tool reads a sidecar.
    static partial void AttachTiming(string inputCsv,byte[] bytes,ref InputClockResult result);
    internal const string ContractHeader = "ms,event,move_x,move_y,mouse_dx,mouse_dy,space,e,r,shift,left_mouse,right_mouse,q,g,c,f,t,ctrl,one,two,three,four,middle_mouse,mouse4,mouse5,wheel,wheel_x,w,a,s,d,tab,enter,escape,pause,up,down,left,right,b,h,i,j,k,l,m,n,o,p,u,v,x,y,z,zero,five,six,seven,eight,nine,left_shift,right_shift,right_ctrl,left_alt,right_alt,backspace,insert,delete,home,end,page_up,page_down,caps_lock,num_lock,scroll_lock,f1,f2,f3,f4,f5,f6,f7,f10,f11,f12,num0,num1,num2,num3,num4,num5,num6,num7,num8,num9,num_plus,num_minus,num_multiply,num_divide,num_decimal,num_separator,oem_minus,oem_plus,oem_comma,oem_period,oem1,oem2,oem3,oem4,oem5,oem6,oem7,oem8,oem102";
    internal const string PadTail="pad_source,pad_slot,pad_lx,pad_ly,pad_rx,pad_ry,pad_lt,pad_rt,pad_up,pad_down,pad_left,pad_right,pad_start,pad_back,pad_ls,pad_rs,pad_lb,pad_rb,pad_a,pad_b,pad_x,pad_y,pad_touch,pad_mute,pad_home";
    internal const string PadHeader=ContractHeader+","+PadTail;
    internal static bool InDomain(int i,int value) {
        if(i<Columns.Length)return i is 2 or 3 ? value is >=-1 and <=1 : IntegerMotionColumns.Contains(i) || value is 0 or 1;
        return (i-Columns.Length) switch {
            0 or 1=>value is >=0 and <=4,
            2 or 3 or 4 or 5=>value is >=short.MinValue and <=short.MaxValue,
            6 or 7=>value is >=0 and <=255,
            _=>value is 0 or 1
        };
    }
    static readonly string[] Columns=ContractHeader.Split(',');
    static readonly HashSet<int> IntegerMotionColumns=[4,5,25,26];
    internal static string Digest(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static DateTimeOffset? FilenameUtc(string filename,string gameId) {
        if(!Regex.IsMatch(gameId,"^[a-z0-9-]+$",RegexOptions.CultureInvariant))return null;
        var suffix="-"+gameId+".csv";
        if(!filename.EndsWith(suffix,StringComparison.Ordinal))return null;
        return DateTimeOffset.TryParseExact(filename[..^suffix.Length],"yyyyMMdd-HHmmssfffffff'Z'",CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var parsed)?parsed:null;
    }
    internal static ClockDistribution Distribution(IEnumerable<long> source) {
        var values=source.Order().ToArray();
        if(values.Length==0)return new(0,null,null,null,null,null,null,0,0,0,0,0,0);
        long P(double p)=>values[Math.Max(0,(int)Math.Ceiling(values.Length*p)-1)];
        return new(values.LongLength,values[0],values.Average(x=>(double)x),P(.50),P(.95),P(.99),values[^1],
            values.LongCount(x=>x==0),values.LongCount(x=>x is >=1 and <=16),values.LongCount(x=>x is >=17 and <=33),
            values.LongCount(x=>x is >=34 and <=100),values.LongCount(x=>x is >=101 and <=1000),values.LongCount(x=>x>1000));
    }
    internal static InputClockResult Measure(string inputCsv,string gameId,DateTimeOffset videoStartUtc,double videoDurationSeconds) {
        if(!double.IsFinite(videoDurationSeconds)||videoDurationSeconds<=0||videoDurationSeconds>86400)
            throw new InvalidDataException("invalid_video_duration");
        if(!Regex.IsMatch(gameId,"^[a-z0-9-]+$",RegexOptions.CultureInvariant))throw new InvalidDataException("invalid_game_id");
        byte[] bytes;
        try { using var file=new FileStream(inputCsv,FileMode.Open,FileAccess.Read,FileShare.Read);using var memory=new MemoryStream();file.CopyTo(memory);bytes=memory.ToArray(); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException) {throw new InvalidDataException("input_clock_read_failed");}
        return ParseRecording(bytes,inputCsv,gameId,videoStartUtc,videoDurationSeconds);
    }
    internal static InputClockResult ParseRecording(byte[] bytes,string inputCsv,string gameId,DateTimeOffset videoStartUtc,double videoDurationSeconds) {
        var result=Parse(bytes,Path.GetFileName(inputCsv),gameId,videoStartUtc,videoDurationSeconds);
        if(result.StructurallyValid && result.Schema=="input-clock-v2")AttachTiming(inputCsv,bytes,ref result);
        return result;
    }
    internal static InputClockResult Parse(byte[] bytes,string filename,string gameId,DateTimeOffset videoStartUtc,double duration) {
        var issues=new SortedDictionary<string,long>(StringComparer.Ordinal);
        void Issue(string code)=>issues[code]=issues.GetValueOrDefault(code)+1;
        var nameUtc=FilenameUtc(filename,gameId);if(nameUtc==null)Issue("invalid_input_filename_utc");
        string text;
        try{text=new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');}
        catch(DecoderFallbackException){throw new InvalidDataException("invalid_csv_utf8");}
        using var reader=new StringReader(text);
        var header=reader.ReadLine()??"";
        bool gamepad=header==PadHeader;
        int expectedColumns=gamepad?Columns.Length+25:Columns.Length;
        if(!gamepad && header!=ContractHeader)Issue("header_contract_mismatch");
        var samples=new List<long>();var marks=new HashSet<int>();
        var active=new List<ClockSpan>();var eventless=new List<ClockSpan>();
        var rowIntervals=new List<long>();var sampleIntervals=new List<long>();
        long rows=0,starts=0,stops=0,pauses=0,resumes=0,equal=0,decrease=0;
        long? first=null,last=null,stop=null,activeStart=null,lastActiveEvent=null,lastSample=null;
        bool begun=false,paused=false,stopped=false;
        void CloseActive(long ms,bool boundary) {
            if(activeStart is long a && ms>=a)active.Add(new(a,ms,boundary));
            if(lastActiveEvent is long e && ms>=e)eventless.Add(new(e,ms,boundary));
            activeStart=null;lastActiveEvent=null;lastSample=null;
        }
        string? line;
        while((line=reader.ReadLine())!=null) {
            rows++;
            var fields=line.Split(',');
            if(fields.Length!=expectedColumns){Issue("column_count_mismatch");continue;}
            if(!long.TryParse(fields[0],NumberStyles.None,CultureInfo.InvariantCulture,out long ms)||ms<0||ms>86_400_000){Issue("invalid_timestamp");continue;}
            bool boundary=fields[1] is "start" or "stop" or "pause" or "resume";
            if(fields[1] is not ("start" or "stop" or "pause" or "resume" or "sample" or "mark")){Issue("unknown_event_kind");continue;}
            bool validValues=true;
            for(int i=2;i<fields.Length;i++) {
                if(!int.TryParse(fields[i],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out int value)||
                    fields[i]!=value.ToString(CultureInfo.InvariantCulture)||
                    !InDomain(i,value))validValues=false;
                else if(boundary&&value!=0)validValues=false;
            }
            if(gamepad && validValues) {
                int ix=Columns.Length;
                if(fields[ix]=="0"){
                    for(int j=ix+1;j<fields.Length;j++)if(fields[j]!="0")validValues=false;
                } else if(fields[ix+1]=="0" || (fields[ix]!="1" && fields[ix+1]!="1"))validValues=false;
                if(fields[ix]=="1" && (fields[^1]!="0" || fields[^2]!="0" || fields[^3]!="0"))validValues=false;
                if(fields[ix]=="4" && fields[^2]!="0")validValues=false;
            }
            if(!validValues){Issue("invalid_snapshot_structure");continue;}
            if(first==null)first=ms;
            if(last is long previous) {
                if(ms<previous){Issue("decreasing_timestamp");decrease++;}
                else {rowIntervals.Add(ms-previous);if(ms==previous)equal++;}
            }
            last=ms;
            if(stopped)Issue("row_after_stop");
            switch(fields[1]) {
                case "start":
                    starts++;if(begun||rows!=1||ms!=0)Issue("invalid_start_boundary");
                    if(!begun){begun=true;activeStart=ms;lastActiveEvent=ms;}break;
                case "pause":
                    pauses++;if(!begun||paused||stopped)Issue("invalid_pause_transition");
                    else {CloseActive(ms,true);paused=true;}break;
                case "resume":
                    resumes++;if(!begun||!paused||stopped)Issue("invalid_resume_transition");
                    else {paused=false;activeStart=ms;lastActiveEvent=ms;lastSample=null;}break;
                case "stop":
                    stops++;if(!begun||stopped)Issue("invalid_stop_boundary");
                    else {if(!paused)CloseActive(ms,true);stopped=true;stop=ms;}break;
                case "sample": case "mark":
                    if(!begun||paused||stopped){Issue("snapshot_outside_active_interval");break;}
                    if(lastSample is long p&&ms>=p)sampleIntervals.Add(ms-p);
                    if(lastActiveEvent is long e&&ms>=e)eventless.Add(new(e,ms,false));
                    samples.Add(ms);if(fields[1]=="mark")marks.Add(samples.Count-1);
                    lastActiveEvent=ms;lastSample=ms;break;
            }
        }
        if(starts!=1)Issue("start_count_mismatch");
        if(stops!=1)Issue("stop_count_mismatch");
        bool unclosed=activeStart!=null;
        if(unclosed&&last is long end)CloseActive(end,false);
        if(samples.Count==0)Issue("no_active_snapshots");
        // Invalid order/structure cannot safely map a timeline. Keep counters but omit derived active windows.
        bool valid=issues.Count==0;
        double? offset=nameUtc==null?null:(nameUtc.Value-videoStartUtc).TotalSeconds;
        double span=first==null||last==null?0:Math.Max(0,last.Value-first.Value)/1000.0;
        double activeSeconds=active.Sum(a=>(double)(a.EndMs-a.StartMs))/1000;
        var windows=new List<InputClockWindow>();
        if(valid&&offset is double shift) {
            windows.Add(Window("video-f0",0,600,shift,duration,active,eventless,samples,marks));
            windows.Add(Window("input-start",shift,shift+600,shift,duration,active,eventless,samples,marks));
        }
        return new(gamepad?"input-clock-v2":"input-clock-v1",gameId,Digest(bytes),bytes.LongLength,Digest(Encoding.UTF8.GetBytes(header)),valid,
            issues.Select(i=>new ClockIssue(i.Key,i.Value)).ToArray(),nameUtc,videoStartUtc.ToUniversalTime(),duration,offset,
            rows,samples.Count,marks.Count,starts,stops,pauses,resumes,equal,decrease,first,last,
            samples.Count==0?null:samples[0],samples.Count==0?null:samples[^1],stop,span,
            activeSeconds,Math.Max(0,span-activeSeconds),unclosed,Distribution(rowIntervals),Distribution(sampleIntervals),
            Distribution(eventless.Select(s=>s.EndMs-s.StartMs)),eventless.LongCount(s=>s.EndMs-s.StartMs>100),
            eventless.Where(s=>s.EndMs-s.StartMs>100).Sum(s=>s.EndMs-s.StartMs),valid?active.ToArray():[],windows.ToArray(),[
                "UTC filename and supplied video start are estimates, not measured audiovisual synchronization.",
                "Stopwatch milliseconds are separate from UTC and video clocks; clock drift is not measured.",
                "Samples are snapshots; no state, action, interpolation or missing event is synthesized.",
                "Observed sample ticks count bins with actual snapshots; fully active ticks mean recorder state only, not continuous input evidence.",
                "Intervals are half-open. Each 30 Hz grid is anchored to its requested window origin. Active eventless gaps include segment edges.",
                "Nearest-rank interval percentiles retain zero-length pairs; pauses split sample cadence.",
                "Invalid structural timelines retain diagnostic counters but omit active interval and window mappings."
            ]);
    }
    static InputClockWindow Window(string origin,double requestStart,double requestEnd,double offset,double videoDuration,
        List<ClockSpan> active,List<ClockSpan> gaps,List<long> samples,HashSet<int> marks) {
        decimal start=Math.Max(0,(decimal)requestStart),end=Math.Min((decimal)videoDuration,(decimal)requestEnd),shift=(decimal)offset,grid=(decimal)requestStart;
        bool available=end>start;
        var bins=new HashSet<long>();long count=0,markers=0;decimal? first=null,last=null;
        for(int i=0;i<samples.Count;i++) {
            decimal at=shift+samples[i]/1000m;
            if(!available||at<start||at>=end)continue;
            bins.Add((long)decimal.Floor((at-grid)*30));count++;if(marks.Contains(i))markers++;
            first??=at;last=at;
        }
        decimal activeSeconds=0;long fullyActive=0,gapCount=0;
        if(available) {
            foreach(var interval in active) {
                decimal a=Math.Max(start,shift+interval.StartMs/1000m),b=Math.Min(end,shift+interval.EndMs/1000m);
                if(b<=a)continue;
                activeSeconds+=b-a;
                fullyActive+=Math.Max(0,(long)decimal.Floor((b-grid)*30)-(long)decimal.Ceiling((a-grid)*30));
            }
            foreach(var gap in gaps) {
                decimal a=Math.Max(start,shift+gap.StartMs/1000m),b=Math.Min(end,shift+gap.EndMs/1000m);
                if(b-a>.1m)gapCount++;
            }
        }
        long expected=available?Math.Max(0,(long)decimal.Ceiling((end-grid)*30)-(long)decimal.Floor((start-grid)*30)):0;
        return new(origin,requestStart,requestEnd,available?(double)start:null,available?(double)end:null,expected,bins.Count,
            fullyActive,count,markers,(double)activeSeconds,gapCount,first==null?null:(double)first,last==null?null:(double)last);
    }
}
