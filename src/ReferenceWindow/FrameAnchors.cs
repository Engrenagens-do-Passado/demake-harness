using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;
internal sealed record FrameAnchorOptions(double WindowSeconds=30,double SourceSeconds=30,int FramesPerSecond=4,
    int Width=96,int Height=54,double MinimumCorrelation=.94,double MaximumMeanAbsoluteError=12,
    double MinimumStandardDeviation=4,int TimeoutSeconds=120,int MaximumManagedMemoryMiB=128);
internal sealed record FrameAnchorPoint(double SourceSeconds,double WindowSeconds,double Correlation,double MeanAbsoluteError);
internal sealed record FrameAnchorInterval(double FirstMatchedSampleSeconds,double LastMatchedSampleSeconds,int MatchedSamples);
internal sealed record FrameAnchorStart(double SourceZeroInWindowSeconds,double UncertaintySeconds,int DistinctSourceImages,FrameAnchorPoint[] Points);
internal sealed record FrameAnchorFile(string File,string Sha256,string Status,string? Diagnostic,double? StreamStartSeconds,
    double? FirstDecodedSeconds,int DecodedFrames,int InformativeFrames,FrameAnchorPoint? StrongestCandidate,FrameAnchorInterval[] Intervals,FrameAnchorStart[] Starts);
internal sealed record FrameAnchorReport(string FfmpegPath,string FfmpegSha256,string FfprobePath,string FfprobeSha256,
    string WindowFile,string WindowSha256,double? WindowStreamStartSeconds,
    double? WindowFirstDecodedSeconds,int WindowFrames,FrameAnchorOptions Options,FrameAnchorFile[] Sources,string[] Limits);
/// <summary>Mathematical frame correspondence only; it does not interpret images or infer menu input.</summary>
internal static class FrameAnchors {
    internal static async Task<FrameAnchorReport> Measure(string ffmpeg,string ffprobe,string verifiedWindow,string[] verifiedSources,
        FrameAnchorOptions? options=null,CancellationToken token=default) {
        var o=options??new();Validate(o);CheckLocal(ffmpeg);CheckLocal(ffprobe);CheckLocal(verifiedWindow);
        var windowHash=Digest(verifiedWindow);var window=await Decode(ffmpeg,ffprobe,verifiedWindow,o.WindowSeconds,o,token);
        var results=new List<FrameAnchorFile>();
        foreach(string path in verifiedSources) {
            string hash="";
            try {
                CheckLocal(path);hash=Digest(path);var source=await Decode(ffmpeg,ffprobe,path,o.SourceSeconds,o,token);
                var match=Match(window.Frames,source.Frames,window.First,source.First,o);
                if(Digest(path)!=hash)throw new InvalidDataException("Source changed during frame measurement.");
                results.Add(new(path,hash,match.Status,match.Diagnostic,source.Start,source.First,source.Frames.Length,match.Informative,match.StrongestCandidate,match.Intervals,match.Starts));
            }catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}
            catch(Exception error){results.Add(new(path,hash,"Error",error.GetType().Name+": "+error.Message,null,null,0,0,null,[],[]));}
        }
        if(Digest(verifiedWindow)!=windowHash)throw new InvalidDataException("Window changed during frame measurement.");
        return new(ffmpeg,Digest(ffmpeg),ffprobe,Digest(ffprobe),verifiedWindow,windowHash,window.Start,window.First,window.Frames.Length,o,results.ToArray(),[
            "CPU FFmpeg/FFprobe are external codecs; inputs permit file protocol only, decoder/filter/encoder threads=1.",
            "Frames stay in memory, are normalized to a fixed grayscale measurement plane, and are not exported or included in reports.",
            "Sampling grid is relative to the first decoded frame; declared stream start and first decoded timestamp are retained separately.",
            "Intervals describe matched sampled frames, not exact playback boundaries or configured boot order.",
            "Almost uniform images are rejected; repeated/static images can establish sample intervals but not a unique start.",
            "Start hypotheses require multiple distinct source images at consistent offsets. Multiple hypotheses remain ambiguous.",
            "Only the requested initial windows are searched; a NoMatch result is limited to those samples and thresholds.",
            "This is mathematical correspondence, not visual interpretation, menu selection, input responsiveness or gameplay evidence." ]);
    }
    internal sealed record MatchResult(string Status,string Diagnostic,int Informative,FrameAnchorPoint? StrongestCandidate,FrameAnchorInterval[] Intervals,FrameAnchorStart[] Starts);
    internal static MatchResult Match(byte[][] window,byte[][] source,double windowOrigin,double sourceOrigin,FrameAnchorOptions o) {
        Validate(o);int size=o.Width*o.Height;
        if(window.Concat(source).Any(f=>f.Length!=size))throw new InvalidDataException("Incorrect grayscale plane size.");
        var informative=source.Select((frame,index)=>new{frame,index}).Where(x=>Deviation(x.frame)>=o.MinimumStandardDeviation).ToArray();
        if(informative.Length==0)return new("Insufficient","No sufficiently informative source frames (uniform/black samples are not anchors).",0,null,[],[]);
        var pairs=new List<FrameAnchorPoint>();var hits=new SortedSet<int>();FrameAnchorPoint? strongest=null;
        foreach(var sourceFrame in informative)foreach(var windowFrame in window.Select((frame,index)=>new{frame,index})) {
            var score=Score(windowFrame.frame,sourceFrame.frame);
            if(strongest==null||score.Correlation>strongest.Correlation)strongest=new(sourceOrigin+sourceFrame.index/(double)o.FramesPerSecond,windowOrigin+windowFrame.index/(double)o.FramesPerSecond,score.Correlation,score.Error);
            if(score.Correlation>=o.MinimumCorrelation&&score.Error<=o.MaximumMeanAbsoluteError) {
                hits.Add(windowFrame.index);pairs.Add(new(sourceOrigin+sourceFrame.index/(double)o.FramesPerSecond,
                    windowOrigin+windowFrame.index/(double)o.FramesPerSecond,score.Correlation,score.Error));
            }
        }
        var intervals=new List<FrameAnchorInterval>();
        foreach(int hit in hits){double t=windowOrigin+hit/(double)o.FramesPerSecond;if(intervals.Count>0&&t-intervals[^1].LastMatchedSampleSeconds<=1.5/o.FramesPerSecond)intervals[^1]=intervals[^1] with{LastMatchedSampleSeconds=t,MatchedSamples=intervals[^1].MatchedSamples+1};else intervals.Add(new(t,t,1));}
        var groups=new Dictionary<long,List<FrameAnchorPoint>>();
        foreach(var pair in pairs){long bin=(long)Math.Round((pair.WindowSeconds-pair.SourceSeconds)*o.FramesPerSecond);if(!groups.TryGetValue(bin,out var g)){g=[];groups.Add(bin,g);}g.Add(pair);}
        var starts=new List<FrameAnchorStart>();
        foreach(var group in groups.Values) {
            var distinct=new List<FrameAnchorPoint>();
            foreach(var point in group.OrderByDescending(p=>p.Correlation)) {
                int at=(int)Math.Round((point.SourceSeconds-sourceOrigin)*o.FramesPerSecond);
                if(distinct.All(p=>MeanAbsolute(source[at],source[(int)Math.Round((p.SourceSeconds-sourceOrigin)*o.FramesPerSecond)])>=4))distinct.Add(point);
            }
            if(distinct.Count<2||distinct.Max(x=>x.SourceSeconds)-distinct.Min(x=>x.SourceSeconds)<1d/o.FramesPerSecond)continue;
            double offset=group.Average(x=>x.WindowSeconds-x.SourceSeconds);
            starts.Add(new(offset,1d/o.FramesPerSecond,distinct.Count,distinct.OrderBy(x=>x.SourceSeconds).Take(12).ToArray()));
        }
        var ordered=starts.OrderByDescending(s=>s.DistinctSourceImages).ToArray();
        // Nearby grid cells describe the same quantized offset. Distinct far-apart offsets remain ambiguity.
        var independent=new List<FrameAnchorStart>();foreach(var start in ordered)if(independent.All(s=>Math.Abs(s.SourceZeroInWindowSeconds-start.SourceZeroInWindowSeconds)>1.5/o.FramesPerSecond))independent.Add(start);
        string status=hits.Count==0?"NoMatch":independent.Count==1?"Correspondence":"Ambiguous";
        return new(status,status=="Ambiguous"?"Matched samples exist, but a unique dynamic start is not demonstrated.":status=="NoMatch"?"No informative sampled-frame correspondence passed both gates.":"Distinct source images support one quantized start.",informative.Length,strongest,intervals.ToArray(),independent.Take(12).ToArray());
    }
    internal static (double Correlation,double Error) Score(byte[] a,byte[] b) {
        if(a.Length!=b.Length||a.Length==0)throw new InvalidDataException("Plane shape mismatch.");double sa=0,sb=0,aa=0,bb=0,ab=0,error=0;
        for(int i=0;i<a.Length;i++){double x=a[i],y=b[i];sa+=x;sb+=y;aa+=x*x;bb+=y*y;ab+=x*y;error+=Math.Abs(x-y);}
        double n=a.Length,xvar=aa-sa*sa/n,yvar=bb-sb*sb/n;
        return(xvar>1e-9&&yvar>1e-9?(ab-sa*sb/n)/Math.Sqrt(xvar*yvar):0,error/n);
    }
    static double MeanAbsolute(byte[] a,byte[] b){double sum=0;for(int i=0;i<a.Length;i++)sum+=Math.Abs(a[i]-b[i]);return sum/a.Length;}
    static double Deviation(byte[] a){double sum=0,squares=0;foreach(byte b in a){sum+=b;squares+=b*b;}return Math.Sqrt(Math.Max(0,squares/a.Length-sum*sum/a.Length/a.Length));}
    static void Validate(FrameAnchorOptions o) {
        if(o.WindowSeconds is <=0 or >600||o.SourceSeconds is <=0 or >600||o.FramesPerSecond is <1 or >10||o.Width is <16 or >256||o.Height is <16 or >256||o.MinimumCorrelation is <.5 or >1||o.MaximumMeanAbsoluteError is <=0 or >30||o.MinimumStandardDeviation<=0||o.TimeoutSeconds is <1 or >600||o.MaximumManagedMemoryMiB is <32 or >1024||
            o.WindowSeconds*o.FramesPerSecond>600||o.SourceSeconds*o.FramesPerSecond>600||
            (o.WindowSeconds+o.SourceSeconds)*o.FramesPerSecond*o.Width*o.Height*6+48*1048576d>o.MaximumManagedMemoryMiB*1048576d)throw new ArgumentException("Invalid frame anchor options or managed buffer budget.");
    }
    sealed record Video(double? Start,double First,byte[][] Frames);
    static async Task<Video> Decode(string ffmpeg,string ffprobe,string file,double seconds,FrameAnchorOptions o,CancellationToken token) {
        var probe=await Run(ffprobe,["-v","error","-threads","1","-protocol_whitelist","file","-select_streams","v:0","-read_intervals","%+0.1","-show_frames","-show_entries","frame=best_effort_timestamp_time,pts_time:stream=start_time","-of","json",file],o.TimeoutSeconds,4<<20,token);
        using var doc=JsonDocument.Parse(probe);var root=doc.RootElement;if(root.GetProperty("streams").GetArrayLength()==0)throw new InvalidDataException("No video stream.");
        double? start=Number(root.GetProperty("streams")[0],"start_time"),first=null;
        foreach(var frame in root.GetProperty("frames").EnumerateArray()){first=Number(frame,"best_effort_timestamp_time")??Number(frame,"pts_time");if(first.HasValue)break;}
        first??=start;if(first==null)throw new InvalidDataException("Video timestamp origin is unavailable.");
        string filter=$"setpts=PTS-STARTPTS,fps=fps={o.FramesPerSecond}:start_time=0,scale={o.Width}:{o.Height}:flags=area,format=gray";
        int plane=o.Width*o.Height,maximum=checked((int)(Math.Ceiling(seconds*o.FramesPerSecond)+2)*plane);
        var raw=await Run(ffmpeg,["-nostdin","-v","error","-threads","1","-filter_threads","1","-protocol_whitelist","file","-i",file,"-map","0:v:0","-an","-sn","-dn","-t",seconds.ToString(CultureInfo.InvariantCulture),"-vf",filter,"-threads","1","-f","rawvideo","-pix_fmt","gray","pipe:1"],o.TimeoutSeconds,maximum,token);
        if(raw.Length%plane!=0)throw new InvalidDataException("Incomplete grayscale plane.");
        var frames=new byte[raw.Length/plane][];for(int i=0;i<frames.Length;i++)frames[i]=raw.AsSpan(i*plane,plane).ToArray();return new(start,first.Value,frames);
    }
    static double? Number(JsonElement e,string key)=>e.TryGetProperty(key,out var v)&&double.TryParse(v.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out double x)&&double.IsFinite(x)?x:null;
    static string Digest(string file){using var f=File.OpenRead(file);return Convert.ToHexStringLower(SHA256.HashData(f));}
    static void CheckLocal(string file){
        if(!Path.IsPathFullyQualified(file)||file.StartsWith("\\\\")||!File.Exists(file))throw new InvalidDataException("Expected a verified existing local file.");
        FileSystemInfo? cursor=new FileInfo(file);while(cursor!=null){if((cursor.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Redirected image/tool path is not accepted.");cursor=cursor is FileInfo f?f.Directory:((DirectoryInfo)cursor).Parent;}
    }
    static async Task<byte[]> Run(string tool,string[] arguments,int timeout,int maximum,CancellationToken token) {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);stop.CancelAfter(TimeSpan.FromSeconds(timeout));
        var info=new ProcessStartInfo(tool){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in arguments)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)!;using var callback=stop.Token.Register(()=>{try{process.Kill(true);}catch(InvalidOperationException){}});
        var error=ReadError(process.StandardError,stop.Token);using var bytes=new MemoryStream();var buffer=new byte[65536];int n;
        while((n=await process.StandardOutput.BaseStream.ReadAsync(buffer,stop.Token))>0){if(bytes.Length+n>maximum){process.Kill(true);throw new InvalidDataException("Bounded image decoder output exceeded.");}bytes.Write(buffer,0,n);}
        await process.WaitForExitAsync(stop.Token);string errors=await error;if(process.ExitCode!=0)throw new InvalidDataException("Local decoder exit "+process.ExitCode+": "+errors[..Math.Min(errors.Length,1200)]);return bytes.ToArray();
    }
    static async Task<string> ReadError(StreamReader reader,CancellationToken token) {
        var text=new System.Text.StringBuilder();var chars=new char[2048];int n;bool truncated=false;
        while((n=await reader.ReadAsync(chars,token))>0){int keep=Math.Min(n,16384-text.Length);if(keep>0)text.Append(chars,0,keep);if(keep<n)truncated=true;}
        if(truncated)text.Append(" [stderr truncated]");return text.ToString();
    }
}
