using System.Globalization;
using System.Text;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

// Private timing evidence. No device ids, printable key sequences, absolute paths or raw samples in output.
internal static class ClockPair {
    internal sealed record Burst(string Kind,long Start,long End,int Samples);
    internal sealed record Gap(long Start,long End);
    internal sealed record Summary(int[] Sources,int StartThreshold,Burst[] Intervals,long[] Marks,Gap[]? Gaps=null);
    internal static Summary Signals(byte[] file) {
        using var reader=new StringReader(new UTF8Encoding(false,true).GetString(file).TrimStart('\uFEFF'));
        var names=reader.ReadLine()??"";
        if(names!=InputClock.ContractHeader&&names!=InputClock.PadHeader)throw new InvalidDataException("Unexpected recorder header.");
        var cols=names.Split(',').Select((n,i)=>(n,i)).ToDictionary(x=>x.n,x=>x.i);
        bool pad=names==InputClock.PadHeader;
        var sources=new int[5];
        var spans=new List<Burst>();
        var opened=new Dictionary<string,(long Start,int Count)>();
        var marks=new List<long>();
        var gaps=new List<Gap>();
        long? activeAt=null;
        const int threshold=9400;
        while(reader.ReadLine() is {} row) {
            var values=row.Split(',');
            if(values.Length!=cols.Count)throw new InvalidDataException("Unexpected sample width.");
            long ms=long.Parse(values[0],CultureInfo.InvariantCulture);
            if(activeAt is long before&&ms-before>100)gaps.Add(new(before,ms));
            activeAt=values[1] is "pause" or "stop"?null:ms;
            int Col(string name)=>cols.TryGetValue(name,out int i)?int.Parse(values[i],CultureInfo.InvariantCulture):0;
            void Update(string kind,bool on) {
                if(!opened.TryGetValue(kind,out var prior)){
                    if(on)opened.Add(kind,(ms,1));
                } else if(on)opened[kind]=(prior.Start,prior.Count+1);
                else {spans.Add(new(kind,prior.Start,ms,prior.Count));opened.Remove(kind);}
            }
            if(values[1] is not ("sample" or "mark")){
                foreach(string key in opened.Keys.ToArray())Update(key,false);
                continue;
            }
            if(values[1]=="mark")marks.Add(ms);
            sources[pad?Col("pad_source"):0]++;
            bool Axis(string prefix)=>Math.Max(Math.Abs(Col(prefix+"x")),Math.Abs(Col(prefix+"y")))>=threshold;
            Update("move",Axis("pad_l")||Col("move_x")!=0||Col("move_y")!=0);
            Update("look",Axis("pad_r")||Math.Abs((long)Col("mouse_dx"))+Math.Abs((long)Col("mouse_dy"))>=4);
            Update("south",Col("pad_a")==1||Col("space")==1);
            Update("east",Col("pad_b")==1);
            Update("top",Col("pad_y")==1);
            Update("west",Col("pad_x")==1);
            Update("left-shoulder",Col("pad_lb")==1);
            Update("left-trigger",Col("pad_lt")>32);
            Update("right-shoulder",Col("pad_rb")==1);
            Update("right-trigger",Col("pad_rt")>32||Col("left_mouse")==1);
            Update("select",Col("pad_back")==1||Col("tab")==1);
            Update("pause",Col("pad_start")==1||Col("escape")==1);
        }
        if(opened.Count!=0)throw new InvalidDataException("A session is still open.");
        return new(sources,threshold,spans.OrderBy(x=>x.Start).ThenBy(x=>x.Kind,StringComparer.Ordinal).ToArray(),marks.ToArray(),gaps.ToArray());
    }

    internal static async Task<int> Run(string game,string video,string csv,string kit,string output) {
        if(new[]{video,csv,kit,output}.Any(p=>!Path.IsPathFullyQualified(p)||p.StartsWith(@"\\",StringComparison.Ordinal))||
            Path.Exists(output)||!RecentCaptures.Video(video))throw new ArgumentException("Use absolute local paths and a new output file.");
        var named=RecentCaptures.LocalStart(Path.GetFileName(video))??throw new InvalidDataException("Unrecognized local capture clock.");
        var inputStart=InputClock.FilenameUtc(Path.GetFileName(csv),game)??throw new InvalidDataException("No matching game input.");
        using var lockedVideo=new FileStream(video,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var lockedCsv=new FileStream(csv,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(lockedCsv.Length>256L*1024*1024)throw new InvalidDataException("CSV exceeds the clock audit limit.");
        var probe=Path.Combine(kit,"ffprobe.exe");
        var result=await Program.Run(probe,["-v","error","-protocol_whitelist","file","-show_entries",
            "format=start_time,duration,format_name:stream=index,codec_type,codec_name,duration,start_time,time_base,nb_frames,avg_frame_rate,r_frame_rate,width,height,sample_rate,channels",
            "-of","json",video],90);
        if(result.ExitCode!=0||result.TimedOut||result.OutputTruncated)throw new InvalidDataException("Local probe failed.");
        var media=Program.Parse(result.StandardOutput);
        var vid=media.Tracks.Single(t=>t.Type=="video");
        var length=(double)(vid.DurationSeconds??media.DurationSeconds??throw new InvalidDataException("Unknown video duration."));
        var created=new DateTimeOffset(File.GetCreationTimeUtc(video));
        var changed=new DateTimeOffset(File.GetLastWriteTimeUtc(video));
        var ended=new DateTimeOffset(File.GetLastWriteTimeUtc(csv));
        var bytes=new byte[(int)lockedCsv.Length];lockedCsv.ReadExactly(bytes);
        var clock=InputClock.ParseRecording(bytes,csv,game,created,length);
        if(!clock.StructurallyValid||clock.Stops!=1||clock.ActiveTailUnclosed||clock.StopMs==null)
            throw new InvalidDataException("Input clock incomplete: "+string.Join(',',clock.Issues.Select(i=>i.Code)));
        var signals=Signals(bytes);
        if(signals.Gaps!.Length!=clock.ActiveEventlessGapsOver100Ms||
            signals.Gaps.Sum(g=>g.End-g.Start)!=clock.ActiveEventlessGapTotalMs)
            throw new InvalidDataException("Inconsistent sample gap audit.");
        var estimate=new{filename=(inputStart-named).TotalSeconds,creation=(inputStart-created).TotalSeconds,
            videoEndMinusDuration=(inputStart-changed).TotalSeconds+length,
            closure=(ended-changed).TotalSeconds+length-clock.StopMs.Value/1000d};
        if(estimate.creation>=length || estimate.creation+clock.StopMs.Value/1000d<=0)throw new InvalidDataException("No overlapping clock interval.");
        var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(lockedVideo));
        Program.WriteNew(output,new {game,sourceKind="user-recording",video=new{sha256=hash,bytes=lockedVideo.Length,named,created,changed,media=media.Raw},
            probeHash=Program.Hash(probe),clock,signals,estimate,ended,firstActionProven=false,
            limits="Clock hypotheses using local filename, creation and file closure. Focus is not gameplay. Sources 0 none, 1 XInput, 2 Sony USB, 3 enhanced Bluetooth, 4 basic Bluetooth. Activity spans are half-open in input milliseconds, not a gameplay classification."});
        Console.WriteLine($"CLOCK_PAIR_OK game={game} duration={length:F3} fps={vid.AverageFrameRate} frames={vid.FrameCount} csvSeconds={clock.RecordedSpanSeconds:F3} samples={clock.Samples} pads={string.Join('/',signals.Sources)} pauses={clock.Pauses} gaps={clock.ActiveEventlessGapsOver100Ms} markers={clock.Markers} offsets={JsonSerializer.Serialize(estimate)} sha256={hash}");
        return 0;
    }

    internal static void Tests(){
        string Row(int ms,string kind,int axis=0,bool down=false)=>ms+","+kind+","+string.Join(',',InputClock.PadHeader.Split(',').Skip(2)
            .Select(n=>n switch{"pad_lx"=>axis,"pad_a"=>down?1:0,"pad_source"=>kind is "mark" or "sample"?3:0,"pad_slot"=>kind is "mark" or "sample"?1:0,_=>0}));
        var input=Encoding.UTF8.GetBytes(string.Join('\n',InputClock.PadHeader,Row(0,"start"),Row(1,"mark",9400,true),
            Row(7,"sample",9399,true),Row(15,"pause"),Row(22,"resume"),Row(31,"sample",-9500),Row(50,"stop")));
        var s=Signals(input);
        if(s.Sources[3]!=3||!s.Marks.SequenceEqual([1L])||!s.Intervals.SequenceEqual([new Burst("move",1,7,1),new Burst("south",1,15,2),new Burst("move",31,50,1)]))
            throw new InvalidDataException("Activity interval test failed.");
        var gaps=Signals(Encoding.UTF8.GetBytes(string.Join('\n',InputClock.PadHeader,Row(0,"start"),Row(100,"sample"),
            Row(204,"sample"),Row(206,"pause"),Row(999,"resume"),Row(1010,"sample"),Row(1121,"stop"))));
        if(!gaps.Gaps!.SequenceEqual([new Gap(100,204),new Gap(1010,1121)]))throw new InvalidDataException("Gap test failed.");
    }
}
