using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static class CapturePairs {
    internal sealed record Pair(string Game,string Receipt,string Video,string Csv,DateTimeOffset StartFromName,string SourcePlan,double Seconds=90);
    internal sealed record App(string Id,string Exe);
    internal sealed record Moment(long Timestamp,string Action,double? FromName,double? FromFile);
    internal static string Platform(Stream stream) {
        using var exe=new PEReader(stream,PEStreamOptions.LeaveOpen);
        var hdr=exe.PEHeaders;
        if(hdr.PEHeader==null)throw new InvalidDataException("Missing PE optional header");
        return hdr.CoffHeader.Machine switch {
            Machine.I386 when hdr.PEHeader.Magic==PEMagic.PE32=>"x86",
            Machine.Amd64 when hdr.PEHeader.Magic==PEMagic.PE32Plus=>"x64",
            _=>throw new InvalidDataException("Unsupported PE machine or mismatched PE header")
        };
    }
    internal static int Inspect(string list,string output) {
        var rows=new List<object>();var inputs=JsonSerializer.Deserialize<App[]>(File.ReadAllBytes(list),Program.Json)!;
        Program.Require(inputs.Length>0&&inputs.Select(x=>x.Id).Distinct().Count()==inputs.Length,"Unique program IDs are required");
        foreach(var a in inputs) {
            Program.Require(Path.IsPathFullyQualified(a.Exe)&&Path.GetExtension(a.Exe).Equals(".exe",StringComparison.OrdinalIgnoreCase),"Supply a local Windows executable path");
            using var file=File.OpenRead(a.Exe);
            var machine=Platform(file);
            rows.Add(new{a.Id,machine,bytes=file.Length,sha256=Program.Hash(a.Exe)});
            Console.WriteLine(a.Id+" "+machine);
        }
        Program.WriteNew(output,new{checkedUtc=DateTimeOffset.UtcNow,scope="Windows executable headers only, no code executed or exported",rows});return 0;
    }
    internal static List<Moment> Moments(TextReader reader,double? one,double? two,double seconds) {
        string? header=reader.ReadLine();
        Program.Require(header==InputClock.ContractHeader || header==InputClock.PadHeader,"Wrong input format");
        var names=header!.Split(',');
        // Only menu-related edges. No typed text, printable key sequence, pointer coordinates or identifiers in output.
        string[] selected=["enter","escape","up","down","left","right","left_mouse","right_mouse",
            "pad_a","pad_b","pad_start","pad_back","pad_up","pad_down","pad_left","pad_right"];
        var indices=selected.Where(names.Contains).ToDictionary(s=>s,s=>Array.IndexOf(names,s));
        var prev=new HashSet<string>();var moments=new List<Moment>();bool first=true;
        while(reader.ReadLine() is {} row){
            string[] fields=row.Split(',');
            if(fields[1] is not ("sample" or "mark")){prev.Clear();first=true;continue;}
            long ms=long.Parse(fields[0],CultureInfo.InvariantCulture);double sec=ms/1000d;
            if(sec>=seconds)break;
            foreach(var k in indices) {
                if(fields[k.Value]=="0") {prev.Remove(k.Key);continue;}
                if(!prev.Add(k.Key)||first)continue;
                string label=k.Key switch {
                    "enter" or "pad_a"=>"accept candidate",
                    "escape" or "pad_b" or "pad_back"=>"back candidate",
                    "left_mouse" or "right_mouse"=>"pointer button",
                    "pad_start"=>"start button",
                    _=>"navigation candidate"
                };
                moments.Add(new(ms,label,one+sec,two+sec));
            }
            first=false;
        }
        return moments;
    }
    internal static async Task<int> Measure(string selection,string ffdir,string output) {
        var pair=JsonSerializer.Deserialize<Pair>(File.ReadAllBytes(selection),Program.Json)!;
        var id=Program.Identity(pair.Receipt);
        var root=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(pair.Receipt));
        Program.Require(root.GetProperty("config").GetProperty("sourceKind").GetString()=="user-recording" &&
            root.GetProperty("decodePassed").GetBoolean() && root.GetProperty("status").GetInt32() is 0 or 2,"Verified private recording required");
        var tracks=root.GetProperty("sourceMedia").GetProperty("tracks").EnumerateArray();
        double duration=tracks.Single(t=>t.GetProperty("type").GetString()=="video").GetProperty("durationSeconds").GetDouble();
        string window=Path.Join(Path.GetDirectoryName(Path.GetFullPath(pair.Receipt))!,"initial-window.mkv");
        var sha=root.GetProperty("window").GetProperty("sha256").GetString();
        Program.Require(Program.Hash(pair.Video)==root.GetProperty("source").GetProperty("sha256").GetString() &&
            Program.Hash(window)==sha,"Video hash mismatch");
        var plan=JsonSerializer.Deserialize<Opening.Plan>(File.ReadAllBytes(pair.SourcePlan),Program.Json)!;
        Opening.Validate(plan);
        Program.Require(plan.Project==pair.Game && plan.Evidence=="configured-startup" && pair.Seconds is >0 and <=600,"Wrong source project or duration");
        var nameClock=InputClock.Measure(pair.Csv,pair.Game,pair.StartFromName,duration);
        var fileClock=InputClock.Measure(pair.Csv,pair.Game,File.GetCreationTimeUtc(pair.Video),duration);
        Program.Require(nameClock.StructurallyValid && fileClock.StructurallyValid && nameClock.Sha256==fileClock.Sha256,"Invalid or incomplete input");
        using var rows=File.OpenText(pair.Csv);
        var moments=Moments(rows,nameClock.InputStartOffsetVideoSeconds,fileClock.InputStartOffsetVideoSeconds,pair.Seconds);
        string[] movies=plan.Sources.Select(s=>Path.Join(plan.SourceRoot,s.File)).ToArray();
        string ff=Path.Join(ffdir,"ffmpeg.exe"),fp=Path.Join(ffdir,"ffprobe.exe");
        var audio=await AudioAnchors.Measure(ff,fp,window,movies,new(MaximumDecodeSeconds:pair.Seconds,AnchorSeconds:.75,MinimumPointSeparationSeconds:1,TimeoutSeconds:400));
        var pics=await FrameAnchors.Measure(ff,fp,window,movies,new(WindowSeconds:pair.Seconds,FramesPerSecond:4,TimeoutSeconds:400));
        Program.Require(audio.WindowSha256==sha && pics.WindowSha256==sha && Program.Identity(pair.Receipt)==id &&
            nameClock.Sha256==Program.Hash(pair.Csv) && Program.Hash(window)==sha,"Evidence changed");
        Opening.Validate(plan);
        int errors=audio.Sources.Count(s=>s.Status==AudioAnchorStatus.Error)+pics.Sources.Count(s=>s.Status=="Error");
        var settings=new JsonSerializerOptions(Program.Json);settings.Converters.Add(new JsonStringEnumConverter());
        using(var stream=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            JsonSerializer.Serialize(stream,new{pair.Game,createdUtc=DateTimeOffset.UtcNow,receiptSha256=id.Sha256,nameClock,fileClock,moments,
                limit="The clock estimates and possible menu actions are separate from the media matches. No causality or exact delay is implied.",
                audio,pics,errors},settings);
        Console.WriteLine($"PAIR {pair.Game} input={fileClock.Samples} actions={moments.Count} errors={errors}");
        for(int i=0;i<movies.Length;i++){
            var a=audio.Sources[i];var v=pics.Sources[i];
            Console.WriteLine($"{Path.GetFileName(movies[i])} audio={a.Status} {a.Hypotheses.FirstOrDefault()?.SourceZeroInWindowSeconds:F3} image={v.Status} {v.Starts.FirstOrDefault()?.SourceZeroInWindowSeconds:F3}");
        }
        return errors==0?0:2;
    }
    internal static async Task<int> Test(string test,string ffdir) {
        Directory.CreateDirectory(test);
        string ff=Path.Join(ffdir,"ffmpeg.exe"),fp=Path.Join(ffdir,"ffprobe.exe");
        int total=InputClockTests.Run()+AudioAnchorTests.Run()+FrameAnchorTests.Run()+CaptureTimingTests.Run(test);
        total+=await AudioAnchorTests.RunMedia(ff,fp,Path.Join(test,"audio"));
        total+=await FrameAnchorTests.RunMedia(ff,fp,Path.Join(test,"video"));
        using var self=File.OpenRead(typeof(CapturePairs).Assembly.Location);
        Program.Require(Platform(self) is "x86" or "x64","PE self-test");total++;
        try{Platform(new MemoryStream([0,1,2]));throw new InvalidDataException("Invalid PE accepted");}catch(BadImageFormatException){total++;}
        var names=InputClock.PadHeader.Split(',');
        string Row(string ms,string kind,params string[] down)=>ms+","+kind+","+string.Join(",",names.Skip(2).Select(n=>down.Contains(n)?"1":"0"));
        var simulated=string.Join("\n",InputClock.PadHeader,Row("0","start"),Row("1","sample","enter"),Row("2","sample"),
            Row("7","sample","pad_a","e"),Row("18","sample","pad_a"),Row("19","pause"),Row("20","resume"),
            Row("23","sample","escape"),Row("29","sample"),Row("67","sample","down"),Row("1000","sample","left_mouse"));
        var m=Moments(new StringReader(simulated),.1,.2,1);
        Program.Require(m.Count==2 && m[0].Timestamp==7 && m[1].Timestamp==67 && m[1].Action=="navigation candidate","Edges, pauses and limit");total++;
        Console.WriteLine("PAIR_TESTS PASS checks="+total);return 0;
    }
}
