using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3.ReferenceWindow;

// Build a review interval solely from a declared, hash-pinned sequence.
// The native writer, verifier and preview decoder remain the ones shipped in Helengine.
internal static class Opening {
    internal sealed record Source(string File,string Sha256,int? AudioIndex = null);
    internal sealed record Plan(string Project,string Evidence,int Seconds,string SourceRoot,Source[] Sources,string Basis);
    internal sealed record Segment(string File,string Sha256,int StartFrame,int Frames,int? AudioIndex,int AudioStreams,
        decimal? SourceVideoSeconds,string? Codec,string? AudioCodec,string? SampleRate);
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static void Check(bool value,string why)=>Program.Require(value,why);
    static string Child(string root,string name) {
        Check(Path.IsPathFullyQualified(root) && !root.StartsWith(@"\\") && Directory.Exists(root),"Use a local source directory");
        Check(Path.GetFileName(name)==name && name.Length>0 && name.IndexOfAny(Path.GetInvalidFileNameChars())<0 &&
            name!="." && name!=".." && name.Trim()==name,"Use a single leaf name");
        string path=Path.Join(root,name);
        Check(File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"Missing or redirected source "+name);
        return path;
    }
    internal static void Validate(Plan plan) {
        Check(Regex.IsMatch(plan.Project,@"\A[a-z][a-z0-9-]{1,60}\z"),"Invalid project");
        Check(plan.Sources is {Length:>0 and <=20} && plan.Seconds is >=1 and <=30,"Bad duration or clip count");
        Check(!string.IsNullOrWhiteSpace(plan.Basis) && plan.Basis.Length<=1400,"Missing evidence statement");
        Check(plan.Evidence is "configured-startup" or "opening-excerpt" or "splash-review" or "emulator-recording","Unsupported evidence category");
        Check(plan.Sources.Length==1 || plan.Evidence=="configured-startup","Only confirmed startup lists may be joined");
        foreach(var s in plan.Sources) {
            Check(Regex.IsMatch(s.Sha256,@"\A[a-f0-9]{64}\z") && (s.AudioIndex is null or >=0),"Invalid digest or audio index");
            Check(Path.GetExtension(s.File).Equals(plan.Evidence switch{"splash-review"=>".bmp","emulator-recording"=>".mp4",_=>".bik"},StringComparison.OrdinalIgnoreCase),"Unexpected source type");
            var path=Child(plan.SourceRoot,s.File);
            Check(Program.Hash(path)==s.Sha256,"Source hash changed: "+s.File);
        }
    }
    internal static Segment Describe(Plan plan,Source s,Media media,int first,decimal cumulative) {
        var video=media.Tracks.Single(t=>t.Type=="video");
        var sounds=media.Tracks.Where(t=>t.Type=="audio").ToArray();
        Check(video.Codec==(plan.Evidence switch{"splash-review"=>"bmp","emulator-recording"=>"h264",_=>"binkvideo"}),"Unexpected video codec");
        Check(sounds.Length<=1 || s.AudioIndex!=null,"Select an explicit audio track for a multitrack source");
        int? audio=sounds.Length==0?null:s.AudioIndex??0;
        Check(!s.AudioIndex.HasValue || s.AudioIndex<sounds.Length,"Audio index outside the selected streams");
        decimal duration=plan.Evidence=="splash-review"?plan.Seconds:video.DurationSeconds??throw new InvalidDataException("Missing video clock");
        Check(duration>0 && duration<=86400,"Source duration out of range");
        int end=(int)Math.Min(plan.Seconds*30,decimal.Round((cumulative+duration)*30,0,MidpointRounding.AwayFromZero));
        Check(end>first,"No video frames in selected segment");
        return new(s.File,s.Sha256,first,end-first,audio,sounds.Length,video.DurationSeconds,video.Codec,
            audio.HasValue?sounds[audio.Value].Codec:null,audio.HasValue?sounds[audio.Value].SampleRate:null);
    }
    internal static string Graph(IReadOnlyList<Segment> parts) {
        var filters=new List<string>();string join="";
        for(int i=0;i<parts.Count;i++){
            var part=parts[i];int samples=part.Frames*1470;
            filters.Add($"[{i}:v:0]setpts=PTS-STARTPTS,fps=30:round=near,tpad=stop_mode=clone:stop=1,trim=end_frame={part.Frames},setpts=N/(30*TB),scale=640:360:force_original_aspect_ratio=decrease:force_divisible_by=2:flags=area,pad=640:360:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p[v{i}]");
            string audio=part.AudioIndex is int index?$"[{i}:a:{index}]aresample=44100,aformat=sample_fmts=s16:channel_layouts=stereo,apad=whole_len={samples}":"anullsrc=r=44100:cl=stereo";
            filters.Add($"{audio},atrim=end_sample={samples},asetpts=N/SR/TB[a{i}]");
            join+=$"[v{i}][a{i}]";
        }
        filters.Add(join+$"concat=n={parts.Count}:v=1:a=1[v][a]");
        return string.Join(';',filters);
    }
    internal static async Task<int> Run(string spec,string ffdir,string script,string encoder,string python,string output) {
        var configId=Program.Identity(spec);
        var plan=JsonSerializer.Deserialize<Plan>(File.ReadAllBytes(spec),Program.Json)??throw new InvalidDataException("Empty opening");
        Validate(plan);
        Check(Path.IsPathFullyQualified(output) && !Path.Exists(output),"Choose a fresh absolute lease directory");
        Directory.CreateDirectory(output);
        string ff=Child(ffdir,"ffmpeg.exe"), fp=Child(ffdir,"ffprobe.exe");
        var commands=new List<Command>();var parts=new List<Segment>();
        async Task<Command> Exec(string exe,params string[] args) {
            var c=await Program.Run(exe,args,900);
            commands.Add(c);
            if(c.ExitCode!=0)Console.Error.WriteLine(c.StandardError[..Math.Min(500,c.StandardError.Length)]);
            Program.Successful(c);return c;
        }
        async Task<Media> Probe(string path)=>Program.Parse((await Exec(fp,"-v","error","-protocol_whitelist","file","-show_format","-show_streams","-of","json",path)).StandardOutput);
        int frames=0;decimal accumulated=0;
        string mp4=Path.Join(output,"abertura-ps1.mp4"),hvd=Path.Join(output,"INTRO.HVD"),av=Path.Join(output,"source.mkv");
        FileIdentity? compressed=null,review=null;
        JsonElement? verified=null;Media? media=null;string? failure=null;string? peak=null;string? mean=null;
        var checkedAt=DateTimeOffset.UtcNow;
        try{
            List<string> args=["-nostdin","-n","-v","error","-xerror","-filter_complex_threads","1"];
            foreach(var s in plan.Sources){
                var origin=Child(plan.SourceRoot,s.File);
                var source=await Probe(origin);
                var row=Describe(plan,s,source,frames,accumulated);parts.Add(row);
                frames+=row.Frames;accumulated+=row.SourceVideoSeconds??plan.Seconds;
                args.AddRange(["-threads","1","-protocol_whitelist","file"]);
                if(plan.Evidence=="splash-review")args.AddRange(["-loop","1","-framerate","30"]);
                args.AddRange(["-i",origin]);
                if(frames>=plan.Seconds*30)break;
            }
            if(plan.Evidence=="emulator-recording") {
                await Exec(ff,"-nostdin","-n","-v","error","-xerror","-threads","1","-filter_threads","1","-protocol_whitelist","file","-i",Child(plan.SourceRoot,plan.Sources[0].File),
                    "-t",plan.Seconds.ToString(Inv),"-map","0:v:0","-map",$"0:a:{parts[0].AudioIndex??0}","-vf","fps=30","-threads","1","-c:v","libx264","-crf","16","-preset","fast","-pix_fmt","yuv420p","-c:a","aac","-b:a","160k","-movflags","+faststart",mp4);
            } else {
                args.AddRange(["-filter_complex",Graph(parts),"-map","[v]","-map","[a]","-c:v","ffv1","-level","3","-threads","1","-c:a","pcm_s16le",av]);
                await Exec(ff,args.ToArray());
                await Exec(python,"-B",script,"encode",av,hvd,"--platform","ps1","--size","320x240","--fps","30","--quality","100","--max-sectors","4","--psxavenc",encoder,"--ffmpeg",ff,"--ffprobe",fp);
                var verify=await Exec(python,"-B",script,"verify",hvd,"--platform","ps1");
                var meta=JsonSerializer.Deserialize<JsonElement>(verify.StandardOutput);
                verified=meta;
                Check(meta.GetProperty("valid").GetBoolean() && meta.GetProperty("frame_count").GetInt32()==frames &&
                    meta.GetProperty("duration_samples").GetInt32()==frames*735 && meta.GetProperty("max_sectors_per_frame").GetInt32()<=4,"Unverified PS1 picture or clock");
                compressed=Program.Identity(hvd);
                await Exec(python,"-B",script,"decode",hvd,mp4);
            }
            media=await Probe(mp4);
            var v=media.Tracks.Single(t=>t.Type=="video");
            var a=media.Tracks.Single(t=>t.Type=="audio");
            Check(v.FrameCount==frames.ToString(Inv) && v.Codec=="h264" && a.Codec=="aac" && v.AverageFrameRate=="30/1","Unexpected preview stream");
            Check(v.DurationSeconds!=null && Math.Abs(v.DurationSeconds.Value-frames/30m)<.001m && a.DurationSeconds!=null && Math.Abs(a.DurationSeconds.Value-frames/30m)<.055m,"Preview clock changed");
            var levels=await Exec(ff,"-nostdin","-v","info","-xerror","-threads","1","-filter_threads","1","-protocol_whitelist","file","-i",mp4,"-map","0:v:0","-map","0:a:0","-vf","blackdetect=d=0.5","-af","volumedetect","-threads","1","-f","null","NUL");
            peak=Regex.Match(levels.StandardError,@"max_volume: ([^\r\n]+)").Groups[1].Value.Trim();
            mean=Regex.Match(levels.StandardError,@"mean_volume: ([^\r\n]+)").Groups[1].Value.Trim();
            Check(peak.Length>0 && mean.Length>0,"Missing audio level report");
            Validate(plan);
            Check(Program.Identity(spec)==configId,"Plan changed during conversion");
            review=Program.Identity(mp4);
        }catch(Exception error){failure=error.Message;}
        Program.WriteNew(Path.Join(output,"opening.json"),new{
            schema=1,checkedAt,finishedUtc=DateTimeOffset.UtcNow,plan,configuration=configId,parts,frames,seconds=frames/30m,
            step=plan.Evidence=="emulator-recording"?"verified-recording-excerpt":"helengine-hvid-decode",timingMeasuredInGame=plan.Evidence=="emulator-recording",
            sampleClock=44100,previewSha256=review?.Sha256,ps1Sha256=compressed?.Sha256,verified,media,mean,peak,
            tools=new[]{typeof(Opening).Assembly.Location,ff,fp,script,encoder,python}.Select(Program.Identity),commands,failure,
            limitations=new[]{"The duration of a splash review is an editorial choice.","A configured movie list does not prove actual selection, skips, language, menu input or load time.",
            "An opening excerpt may come later in the game. It does not identify the boot order.","In a conversion, source intervals without audio remain silent. Audio is trimmed or zero-padded to the 30 Hz boundaries before conversion.",
            "Only an emulator recording indicates execution. No hardware result or real-time performance is inferred."}});
        if(failure!=null)throw new InvalidDataException(failure);
        Console.WriteLine($"OPENING {plan.Project} {plan.Evidence} frames={frames} peak={peak} mean={mean} sha256={review!.Sha256}");return 0;
    }
}
