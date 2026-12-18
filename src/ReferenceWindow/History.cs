using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3.ReferenceWindow;

// Join an immutable source list, the Helengine writer output, the exact disc and the emulator take.
// Only the MP4 recordings go to the archive. The inputs, binaries, original assets and logs stay local.
internal static class History {
    internal sealed record Project(string ProjectId,string Disc,string TakeRoot,string DiscRoot,string VideoRoot,
        string Destination,string Plan,string? Exact=null,string? ExactSha256=null);
    internal sealed record Batch(Project[] Projects,string ScreenRoot,string ScreenDestination,string Ssh,string Host,
        string LinuxRoot,string Media,string Drive,string Ffprobe);
    internal sealed record Stage(string File,string Sha256,long Bytes,string Role);
    internal sealed record Copies(string Source,string Linux,string Media,string Drive,string Sha256,long Bytes);
    static void Check(bool ok,string reason)=>Program.Require(ok,reason);
    static string S(JsonElement e,string name)=>e.GetProperty(name).GetString()??throw new InvalidDataException(name);
    static long N(JsonElement e,string name)=>e.GetProperty(name).GetInt64();
    static JsonElement Read(string file)=>JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(file));
    internal static void Leaf(string name) {
        Check(Regex.IsMatch(name,@"\A[a-zA-Z0-9][a-zA-Z0-9_.-]{0,120}\z")&&!name.EndsWith('.'),"Invalid leaf name");
    }
    internal static Stage Preserve(string source,string dest,string? expected,string role) {
        var current=Program.Identity(source);
        Check(current.Bytes>0 && (expected==null || current.Sha256==expected),"Unverified source "+source);
        Check((File.GetAttributes(source)&FileAttributes.ReparsePoint)==0,"Redirected source");
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if(!File.Exists(dest))File.Copy(source,dest,false);
        Check((File.GetAttributes(dest)&FileAttributes.ReparsePoint)==0 && new FileInfo(dest).Length==current.Bytes &&
            Program.Hash(dest)==current.Sha256 && current==Program.Identity(source),"Archive mismatch "+dest);
        return new(dest,current.Sha256,current.Bytes,role);
    }
    internal static double Clock(long shown,long missed,long frames,long samples,long total,long elapsed) {
        Check(frames is >0 and <=900 && shown is >0 and <=900 && missed is >=0 and <=900 && shown+missed==frames &&
            samples==total && total==735*frames && elapsed>0,"Inconsistent frame or SPU counters");
        return shown*1_000_000d/elapsed;
    }
    static string[] Args(Batch b,string remote)=>["-T","-o","BatchMode=yes","-o","ConnectTimeout=10","-o","ServerAliveInterval=8",
        "-o","ServerAliveCountMax=3",b.Host,remote];
    static async Task<Command> Remote(Batch b,string remote) {
        var c=await Program.Run(b.Ssh,Args(b,remote),90);Program.Successful(c);return c;
    }
    static async Task Linux(Batch b,Stage video,string dir,string leaf) {
        string remote=dir+"/"+leaf;
        await Remote(b,"mkdir -p -- "+dir);
        var exists=await Program.Run(b.Ssh,Args(b,"test -f "+remote),45);
        Check(!exists.TimedOut && exists.ExitCode is 0 or 1,"Cannot inspect remote archive");
        if(exists.ExitCode==1){
            var psi=new ProcessStartInfo(b.Ssh){CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,
                RedirectStandardError=true,RedirectStandardOutput=true};
            foreach(var arg in Args(b,"dd of="+remote+" conv=excl status=none"))psi.ArgumentList.Add(arg);
            using var child=Process.Start(psi)??throw new IOException("SSH startup");
            using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();
            try {
                await using(var input=File.OpenRead(video.File))await input.CopyToAsync(child.StandardInput.BaseStream,limit.Token);
                child.StandardInput.Close();
                await child.WaitForExitAsync(limit.Token);await stdout;
                Check(child.ExitCode==0,"Remote exclusive write failed "+await stderr);
            }finally{if(!child.HasExited)child.Kill(true);}
        }
        string digest=(await Remote(b,"sha256sum -- "+remote)).StandardOutput.Split(' ')[0];
        Check(digest==video.Sha256,"Linux hash mismatch");
    }
    internal static void Connection(Batch b){
        Check(Regex.IsMatch(b.Host,@"\A[A-Za-z0-9_][A-Za-z0-9_.-]*@[A-Za-z0-9][A-Za-z0-9.-]*\z"),"Invalid SSH endpoint");
        Check(Regex.IsMatch(b.LinuxRoot,@"\A/(?:[A-Za-z0-9_-]+/)*[A-Za-z0-9_-]+\z"),"Invalid archive directory");
        Check(Path.IsPathFullyQualified(b.Ssh)&&File.Exists(b.Ssh) && Path.GetFileName(b.Ssh)=="ssh.exe","SSH client");
        Check(Directory.Exists(b.Drive) && Directory.Exists(b.Media),"Mounted archive not found");
    }
    static async Task<Copies> Archive(Batch b,Project p,Stage video,string stamp) {
        Leaf(p.ProjectId);Leaf(stamp);Leaf(Path.GetFileName(video.File));
        Check(video.Role is "emulator" or "original-capture" or "trim" && Path.GetExtension(video.File)==".mp4","Only reviewed recordings may leave the project");
        string name=stamp+"-"+video.Sha256[..12]+".mp4";
        Leaf(name);
        string relative=Path.Join("projetos",p.ProjectId,"ps1",name);
        string remote=b.LinuxRoot+"/"+p.ProjectId+"/footage/ps1";
        string media=Path.Join(b.Media,relative),drive=Path.Join(b.Drive,relative);
        Check(Program.Hash(video.File)==video.Sha256,"Source changed before archive");
        await Linux(b,video,remote,name);
        Preserve(video.File,media,video.Sha256,"mirror");
        Preserve(video.File,drive,video.Sha256,"mirror");
        return new(video.File,remote+"/"+name,media,drive,video.Sha256,video.Bytes);
    }
    static async Task<Stage[]> Local(Batch b,Project p) {
        Leaf(p.ProjectId);Leaf(p.Disc);
        string stamp=Path.GetFileName(p.TakeRoot);
        Leaf(stamp);
        var match=Regex.Match(stamp,@"\A[a-z0-9]+-(\d{8}-\d{6}-\d{7})\z");
        Check(match.Success,"Unknown session name");
        var recorded=DateTimeOffset.ParseExact(match.Groups[1].Value,"yyyyMMdd-HHmmss-fffffff",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal);
        string source=Path.Join(p.Destination,"ps1-001"),take=Path.Join(p.Destination,"ps1-002-duckstation");
        var plan=JsonSerializer.Deserialize<Opening.Plan>(File.ReadAllBytes(p.Plan),Program.Json)!;
        Opening.Validate(plan);Check(plan.Project==p.ProjectId,"Project mismatch");
        var report=Read(Path.Join(p.TakeRoot,"review.json"));var launch=Read(Path.Join(p.DiscRoot,"launch-artifact.json"));
        Check(report.GetProperty("complete").GetBoolean() && report.GetProperty("failure").ValueKind==JsonValueKind.Null &&
            N(report,"ramMiB")==2 && N(report,"cpuPercent")==100 && N(report,"loops")==0 && N(report,"underruns")==0,"Capture incomplete");
        Check(launch.GetProperty("standalone").GetBoolean() && S(launch,"entryPoint")==p.Disc+".cue" && S(launch,"discImagePath")==p.Disc+".bin","Disc mismatch");
        var logHash=File.ReadAllLines(Path.Join(p.TakeRoot,"remote-input-hashes.txt"));
        foreach(string file in new[]{p.Disc+".bin",p.Disc+".cue","launch-artifact.json"})
            Check(logHash.Contains(Program.Hash(Path.Join(p.DiscRoot,file))+"  "+file),"Remote input mismatch "+file);
        Check(N(Read(Path.Join(p.DiscRoot,p.Disc+".json")),"sectorBytes")==2048,"Disc sector mismatch");
        var video=Preserve(Path.Join(p.VideoRoot,"INTRO.HVD"),Path.Join(source,"INTRO.HVD"),S(launch,"videoSha256"),"hvid");
        var bytes=File.ReadAllBytes(video.File);
        Check(bytes.Length>=96 && bytes.AsSpan(0,4).SequenceEqual("HVID"u8),"Invalid HVID header");
        string description=plan.Basis;
        int frames=(int)(N(report,"duration")/735);
        string? previewHash=null;
        string info=Path.Join(p.VideoRoot,"opening.json");
        if(File.Exists(info)){
            var opening=Read(info);
            Check(opening.GetProperty("failure").ValueKind==JsonValueKind.Null && N(opening,"frames")==frames &&
                S(opening,"ps1Sha256")==video.Sha256 && S(opening.GetProperty("configuration"),"sha256")==Program.Hash(p.Plan),"Wrong conversion");
            previewHash=S(opening,"previewSha256");
            Preserve(info,Path.Join(source,"opening.json"),null,"conversion");
        } else Check(Program.Hash(Path.Join(p.DiscRoot,"INTRO.HVD"))==video.Sha256 && plan.Sources.Length==1,"Missing conversion report");
        var original=Preserve(Path.Join(p.VideoRoot,"abertura-ps1.mp4"),Path.Join(source,"abertura-ps1.mp4"),previewHash,"decoder");
        Preserve(p.Plan,Path.Join(source,"source-plan.json"),null,"manifest");
        var orig=await Probe(b,original.File);
        Check(orig.Tracks.Single(t=>t.Type=="video").FrameCount==frames.ToString(CultureInfo.InvariantCulture),"Decoder frames");
        double fps=Clock(N(report,"displayed"),N(report,"dropped"),frames,N(report,"sample"),N(report,"duration"),N(report,"elapsedUs"));
        Check(Math.Abs(report.GetProperty("presentedFps").GetDouble()-fps)<.0001 && N(report,"lastFrame")<frames && N(report,"lastFrame")>=0,"Playback metrics mismatch");
        bool silent=plan.Evidence=="splash-review";
        var evidence=new List<Stage>();
        foreach(string file in new[]{"review.json","emulator.log","hvid-audio.json","hvid-audio.wav","remote-input-hashes.txt","ffprobe-queue.json","transport.json"}){
            string input=Path.Join(p.TakeRoot,file);
            if(!silent || file is not ("hvid-audio.wav" or "hvid-audio.json")) Preserve(input,Path.Join(take,file),null,"diagnostics");
        }
        foreach(string file in new[]{p.Disc+".bin",p.Disc+".cue",p.Disc+".json","launch-artifact.json"}){
            var hash=file.EndsWith(".bin")?S(launch,"discImageSha256"):file.EndsWith(".cue")?S(launch,"artifactSha256"):null;
            Preserve(Path.Join(p.DiscRoot,file),Path.Join(take,"disco",file),hash,"disc");
        }
        var raw=Preserve(Path.Join(p.TakeRoot,"hvid.mp4"),Path.Join(take,"hvid.mp4"),S(report,"rawSha256"),"original-capture");evidence.Add(raw);
        var trimName=Path.GetFileName(S(report,"queue"));Leaf(trimName);
        var trim=Preserve(Path.Join(p.TakeRoot,trimName),Path.Join(take,trimName),S(report,"queueSha256"),p.Exact==null?"emulator":"trim");
        evidence.Add(trim);
        if(p.Exact!=null){
            Leaf(p.Exact);Check(p.ExactSha256!=null,"Missing exact digest");
            evidence.Add(Preserve(Path.Join(p.TakeRoot,p.Exact),Path.Join(take,p.Exact),p.ExactSha256,"emulator"));
        }
        foreach(var mp4 in Directory.EnumerateFiles(p.TakeRoot,"*.mp4"))
            Check(evidence.Any(s=>Path.GetFileName(s.File)==Path.GetFileName(mp4)),"Unclassified recording "+mp4);
        var clip=evidence.Single(f=>f.Role=="emulator");
        var playback=await Probe(b,clip.File);
        long? peak=silent?null:N(Read(Path.Join(take,"hvid-audio.json")),"peak");
        var picture=playback.Tracks.Single(t=>t.Type=="video");var sound=playback.Tracks.SingleOrDefault(t=>t.Type=="audio");
        Check(picture.Codec=="h264" && picture.DurationSeconds!=null && Math.Abs(picture.DurationSeconds.Value-frames/30m)<.055m,"Clip timing");
        Check(silent ? sound==null && S(report,"kind")=="splash-presentation-test" : sound?.Codec=="aac" && sound.DurationSeconds!=null &&
            Math.Abs(sound.DurationSeconds.Value-frames/30m)<.055m && peak>0,"Audio evidence");
        var manifest=new{schema=1,game=p.ProjectId,take=stamp,recordedUtc=recorded,stage=plan.Evidence,description,
            source=plan.Sources,conversion=video,decoderPreview=original,recordings=evidence,preferredVideo=clip.File,
            disc=Path.Join(take,"disco",p.Disc+".cue"),discHash=S(launch,"discImageSha256"),player=S(launch,"playerSha256"),
            emulator="DuckStation",ramMiB=2,cpuPercent=100,sourceFrames=frames,sourceFps=30,displayed=N(report,"displayed"),
            dropped=N(report,"dropped"),lastFrame=N(report,"lastFrame"),presentationFps=fps,elapsedUs=N(report,"elapsedUs"),
            spuSamples=N(report,"sample"),spuPeak=peak,underruns=N(report,"underruns"),picture,sound,
            frameZeroConfirmed=false,hardwareTested=false,menuTested=false,gameplayTested=false,
            limitation="Recorder starts after playback begins. The capture may show DuckStation's recording indicator. The source and encoder frame rates differ from the measured presentation rate."};
        string summary=Path.Join(take,"history.json");
        if(!File.Exists(summary))Program.WriteNew(summary,manifest);
        Check(File.ReadAllText(summary)==JsonSerializer.Serialize(manifest,Program.Json),"History mismatch");
        Console.WriteLine($"HISTORY_OK {p.ProjectId} frames={frames} shown={N(report,"displayed")} fps={fps:F2} path={clip.File}");
        return evidence.ToArray();
    }
    static async Task<Media> Probe(Batch b,string path){
        var c=await Program.Run(b.Ffprobe,["-v","error","-protocol_whitelist","file","-show_format","-show_streams","-of","json",path],120);
        Program.Successful(c);return Program.Parse(c.StandardOutput);
    }
    internal static async Task<int> Run(string config,bool mirrors){
        var batch=JsonSerializer.Deserialize<Batch>(File.ReadAllBytes(config),Program.Json)!;
        if(mirrors)Connection(batch);
        int failures=0;
        foreach(var p in batch.Projects){
            try{
                var recordings=await Local(batch,p);
                if(!mirrors)continue;
                var receipts=new List<Copies>();
                foreach(var video in recordings){
                    var entry=await Archive(batch,p,video,Path.GetFileName(p.TakeRoot));receipts.Add(entry);
                    Console.WriteLine($"ARCHIVE_OK game={p.ProjectId} role={video.Role} copies=4 sha256={entry.Sha256}");
                }
                string target=Path.Join(p.Destination,"ps1-002-duckstation","archive.json");
                if(!File.Exists(target))Program.WriteNew(target,receipts);
                Check(File.ReadAllText(target)==JsonSerializer.Serialize(receipts,Program.Json),"Conflicting archive receipt");
            }catch(Exception e){Console.Error.WriteLine(p.ProjectId+" "+e.Message);failures++;}
        }
        if(batch.ScreenRoot.Length>0) {
            var info=Read(Path.Join(batch.ScreenRoot,"opening.json"));
            Check(info.GetProperty("failure").ValueKind==JsonValueKind.Null && S(info,"step")=="verified-recording-excerpt","Unverified old take");
            Preserve(Path.Join(batch.ScreenRoot,"abertura-ps1.mp4"),Path.Join(batch.ScreenDestination,"abertura-ps1.mp4"),S(info,"previewSha256"),"archived-clip");
            Preserve(Path.Join(batch.ScreenRoot,"opening.json"),Path.Join(batch.ScreenDestination,"opening.json"),null,"archive-report");
        }
        return failures==0?0:1;
    }
}
