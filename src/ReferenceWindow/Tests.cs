using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static class Tests {
    internal static async Task<int> Run(string folder, string tools) {
        Program.Require(Path.IsPathFullyQualified(folder) && !Directory.Exists(folder),"Use a fresh directory inside your lease");
        Directory.CreateDirectory(folder);
        int count = 0;
        void Check(bool value,string detail) { count++; Program.Require(value,"Regression: " + detail); }
        async Task Generate(string path, bool audio) {
            var args = new List<string> { "-nostdin","-n","-v","error","-threads","1","-filter_threads","1","-f","lavfi","-i","testsrc2=size=96x64:rate=30000/1001" };
            if(audio) args.AddRange(["-f","lavfi","-i","sine=frequency=440:sample_rate=48000"]);
            args.AddRange(["-t","3.2","-c:v","libx264","-threads","1","-bf","2","-g","60"]);
            if(audio) args.AddRange(["-c:a","aac","-b:a","64k"]);
            args.Add(path);
            Program.Successful(await Program.Run(Path.Combine(tools,"ffmpeg.exe"),args.ToArray(),60));
        }
        string source = Path.Combine(folder,"synthetic av ; literal.mp4");
        await Generate(source,true);
        var original = Program.Identity(source);
        var config = new Settings(source,tools,"synthetic01",Title:"Synthetic fixture",DeclaredDurationSeconds:3.2m,MetadataOnly:false,DurationSeconds:1.5m,TimeoutSeconds:60);
        int result = await Program.Audit(config,Path.Combine(folder,"window"));
        Check(result is 0 or 2,"valid stream copy completes");
        var receipt = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(folder,"window/receipt.json")));
        Check(receipt.GetProperty("decodePassed").GetBoolean(),"window decodes");
        Check(!receipt.GetProperty("recoded").GetBoolean(),"window is not reencoded");
        Check(receipt.GetProperty("sourceMedia").GetProperty("tracks").GetArrayLength() == 2,"audio and video metadata");
        Check(receipt.GetProperty("frameBoundaries").GetArrayLength() == 2,"audio and video decoded frame clocks");
        Check(receipt.GetProperty("commands").EnumerateArray().Any(c => c.GetProperty("arguments").EnumerateArray().Any(a => a.GetString() == "copy")),"explicit stream copy");
        Check(receipt.GetProperty("commands").EnumerateArray().Where(c => c.GetProperty("arguments")[0].GetString() != "-version").All(c => c.GetProperty("arguments").EnumerateArray().Any(a => a.GetString() == "-protocol_whitelist")),"all media commands prohibit network protocols");
        Check(original == Program.Identity(source),"source bytes preserved");
        string inventory=Path.Combine(folder,"inventory.json");
        Check(await ReferenceInventory.Run(tools,inventory,[folder,source])==0,"library receipt hashes and overlapping roots");
        var checkedSet=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(inventory));
        Check(checkedSet.GetProperty("verified").GetInt32()==2 && checkedSet.GetProperty("entries").GetArrayLength()==3,
            "verified source, window and receipt");
        var selection=new Dictionary<string,FileIdentity> { [source]=original };
        Check(ReferenceInventory.Match(original with {Path=source+".other"},selection)=="outside-selection",
            "receipt paths never expand the selection");
        Check(ReferenceInventory.Match(original with {Sha256=new string('0',64)},selection)=="changed",
            "changed content with the same file size");
        bool protectedOutput=false;
        try { await ReferenceInventory.Run(tools,inventory,[source]); } catch(InvalidDataException) { protectedOutput=true; }
        Check(protectedOutput,"do not overwrite an existing inventory");
        Check(receipt.GetProperty("sourceMedia").GetProperty("durationSeconds").GetDecimal() > 3,"observed source duration is retained");
        result = await Program.Audit(config with { MetadataOnly = true,DeclaredDurationSeconds = 123 },Path.Combine(folder,"metadata"));
        Check(result == 2 && !File.Exists(Path.Combine(folder,"metadata/initial-window.mkv")),"metadata mode creates no media");
        receipt = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(folder,"metadata/receipt.json")));
        Check(receipt.GetProperty("gaps").GetArrayLength() >= 2,"declared duration mismatch and metadata-only gap");
        bool overwriteRejected = false;
        try { await Program.Audit(config,Path.Combine(folder,"window")); } catch(InvalidDataException) { overwriteRejected = true; }
        Check(overwriteRejected,"existing output rejected");
        bool invalidId = false;
        try { Program.Validate(config with { YouTubeId = "https://youtube.com/example" }); } catch(InvalidDataException) { invalidId = true; }
        Check(invalidId,"URL rejected as provenance ID");
        var personal = config with { SourceKind = "user-recording", YouTubeId = null };
        Program.Validate(personal);
        Check(personal.YouTubeId == null,"personal recordings stay separate");
        foreach(var bad in new [] { config with { YouTubeId = null }, config with { SourceKind = "user-recording" },
                                   config with { SourceKind = "unknown" }, config with { YouTubeId = "synthetic01\n" } }) {
            bool rejected = false;
            try { Program.Validate(bad); } catch(InvalidDataException) { rejected = true; }
            Check(rejected,"ambiguous source declarations rejected");
        }
        string silent = Path.Combine(folder,"silent.mp4"); await Generate(silent,false);
        result = await Program.Audit(config with { Input = silent,DurationSeconds = 600 },Path.Combine(folder,"short-silent"));
        Check(result == 2,"short source and absent audio are incomplete");
        receipt = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(folder,"short-silent/receipt.json")));
        Check(receipt.GetProperty("decodePassed").GetBoolean(),"silent remux still decodes");
        Check(receipt.GetProperty("gaps").GetArrayLength() >= 2,"short source and audio diagnostics retained");
        string corrupt = Path.Combine(folder,"invalid.mp4"); File.WriteAllText(corrupt,"synthetic invalid media");
        result = await Program.Audit(config with { Input = corrupt },Path.Combine(folder,"invalid"));
        Check(result == 1,"invalid media fails instead of reporting absence");
        receipt = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(folder,"invalid/receipt.json")));
        Check(receipt.GetProperty("failure").ValueKind == JsonValueKind.String && receipt.GetProperty("commands").GetArrayLength() > 0,"failed command and reason preserved");
        var frames = new Dictionary<int,FrameBoundary>();
        Program.Frame("stream_index=0|best_effort_timestamp_time=599.99|duration_time=0.04",frames,600);
        Program.Frame("stream_index=0|best_effort_timestamp_time=600.03|duration_time=0.04",frames,600);
        Program.Frame("stream_index=0|best_effort_timestamp_time=N/A",frames,600);
        Check(frames[0].FramesCrossingLimit == 1 && frames[0].FramesAtOrAfterLimit == 1 && frames[0].MissingTimestamps == 1,"boundary crossings and missing timestamps");
        string tool = Path.Combine(tools,"ffmpeg.exe");
        var timeout = await Program.Run(tool,["-nostdin","-v","error","-re","-f","lavfi","-i","sine=sample_rate=8000","-t","20","-threads","1","-f","null","NUL"],1);
        Check(timeout.TimedOut,"external command timeout terminates process");
        string longFixture = Path.Combine(folder,"synthetic-602s.mkv");
        Program.Successful(await Program.Run(tool,["-nostdin","-n","-v","error","-threads","1","-filter_threads","1","-f","lavfi","-i","testsrc2=size=32x32:rate=1","-t","602","-c:v","ffv1","-threads","1",longFixture],60));
        result = await Program.Audit(config with { Input = longFixture,DurationSeconds = 600,DeclaredDurationSeconds = 602 },Path.Combine(folder,"full-600s"));
        Check(result == 2,"600-second source window reports absent audio");
        receipt = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(folder,"full-600s/receipt.json")));
        Check(receipt.GetProperty("windowMedia").GetProperty("durationSeconds").GetDecimal() == 600,"actual remux is 600 seconds");
        Check(receipt.GetProperty("frameBoundaries")[0].GetProperty("decodedFrames").GetInt64() == 600,"all 600 one-Hz frames decoded");
        Check(receipt.GetProperty("decodePassed").GetBoolean(),"full ten-minute synthetic window decodes");
        string offset = Path.Combine(folder,"offset.mp4");
        Program.Successful(await Program.Run(tool,["-nostdin","-n","-v","error","-i",source,"-c","copy","-output_ts_offset","7",offset],60));
        result = await Program.Audit(config with { Input = offset },Path.Combine(folder,"offset-window"));
        Check(result is 0 or 2,"nonzero source clock remux succeeds");
        receipt = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(folder,"offset-window/receipt.json")));
        Check(receipt.GetProperty("sourceMedia").GetProperty("startSeconds").GetDecimal() > 6,"source clock offset recorded");
        Check(receipt.GetProperty("frameBoundaries").EnumerateArray().All(f => Math.Abs(f.GetProperty("firstPts").GetDecimal()) < .1m),"window timestamps start near relative origin");
        var badCallback = await Program.Run(Path.Combine(tools,"ffprobe.exe"),["-version"],10,_ => throw new InvalidDataException("synthetic callback failure"));
        Check(badCallback.ExitCode == -1 && badCallback.StandardError.Contains("synthetic callback failure"),"reader failures drain and surface safely");
        Program.WriteNew(Path.Combine(folder,"tests.json"),new { passed = count, source = original, fixture = "FFmpeg lavfi synthetic video and sine audio; no game media" });
        Console.WriteLine("REFERENCE_WINDOW_TESTS passed=" + count);
        return 0;
    }
}
