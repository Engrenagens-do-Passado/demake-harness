using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

internal enum AudioAnchorStatus { Ready, NoAudio, Insufficient, Error, Ambiguous, NoMatch, Correlated }
internal sealed record AudioAnchorOptions(int SampleRate=2000, double MaximumDecodeSeconds=660, double AnchorSeconds=2,
    int AnchorCount=6, int MinimumPoints=3, double MinimumPointSeparationSeconds=3, double MinimumCorrelation=.55,
    double OffsetToleranceSeconds=.12, int EnvelopeCandidates=10, int TimeoutSeconds=120,int MaximumManagedMemoryMiB=256,
    int SourceAudioStreamIndex=0,int WindowAudioStreamIndex=0);
internal sealed record AudioAnchorPoint(double SourceSeconds,double WindowSeconds,double Correlation,double EnvelopeCorrelation);
internal sealed record AudioAnchorHypothesis(double SourceZeroInWindowSeconds,double UncertaintySeconds,
    double PointSpanSeconds,bool SufficientSupport,AudioAnchorPoint[] Points);
internal sealed record AudioAnchorFile(string File,string Sha256,int AudioStreamIndex,AudioAnchorStatus Status,string? Diagnostic,
    string? Codec,double? StreamStartSeconds,double? FirstDecodedSeconds,double? DurationSeconds,double DecodedSeconds,
    bool DecodeTruncated,AudioAnchorHypothesis[] Hypotheses);
internal sealed record AudioAnchorReport(string FfmpegPath,string FfmpegSha256,string FfprobePath,string FfprobeSha256,
    string WindowFile,string WindowSha256,AudioAnchorStatus WindowStatus,string? WindowDiagnostic,
    double? WindowStreamStartSeconds,double? WindowFirstDecodedSeconds,double WindowDecodedSeconds,
    AudioAnchorOptions Options,AudioAnchorFile[] Sources,string[] Limits);

/// <summary>Read-only, bounded audio measurements. Matching copies stay in memory and never replace source audio.</summary>
internal static class AudioAnchors {
    internal static async Task<AudioAnchorReport> Measure(string ffmpegPath,string ffprobePath,string verifiedWindowPath,
        string[] verifiedSourcePaths,AudioAnchorOptions? options=null,CancellationToken cancellationToken=default) {
        var o=options??new();Validate(o);Local(ffmpegPath);Local(ffprobePath);Local(verifiedWindowPath);
        var windowHash=Digest(verifiedWindowPath);var window=await Decode(ffmpegPath,ffprobePath,verifiedWindowPath,o.WindowAudioStreamIndex,o,cancellationToken);
        var results=new List<AudioAnchorFile>();
        foreach(var file in verifiedSourcePaths) {
            try {
            Local(file);
            var hash=Digest(file);var source=await Decode(ffmpegPath,ffprobePath,file,o.SourceAudioStreamIndex,o,cancellationToken);
            var status=source.Status;var diagnostic=source.Diagnostic;AudioAnchorHypothesis[] hypotheses=[];
            if(status==AudioAnchorStatus.Ready && window.Status==AudioAnchorStatus.Ready) {
                var m=Match(window.Samples,source.Samples,window.Origin,source.Origin,o);
                status=m.Status;hypotheses=m.Hypotheses;diagnostic=m.Diagnostic;
            } else if(status==AudioAnchorStatus.Ready) {status=window.Status;diagnostic="Reference window: "+window.Diagnostic;}
            if(Digest(file)!=hash){status=AudioAnchorStatus.Error;diagnostic="Source changed during measurement.";hypotheses=[];}
            results.Add(new(file,hash,o.SourceAudioStreamIndex,status,diagnostic,source.Codec,source.StreamStart,source.FirstDecoded,source.Duration,
                source.Samples.Length/(double)o.SampleRate,source.Truncated,hypotheses));
            }catch(OperationCanceledException)when(cancellationToken.IsCancellationRequested){throw;}
            catch(Exception error){results.Add(new(file,"",o.SourceAudioStreamIndex,AudioAnchorStatus.Error,error.GetType().Name+": "+error.Message,null,null,null,null,0,false,[]));}
        }
        if(Digest(verifiedWindowPath)!=windowHash)throw new InvalidDataException("Reference window changed during measurement.");
        return new(ffmpegPath,Digest(ffmpegPath),ffprobePath,Digest(ffprobePath),verifiedWindowPath,windowHash,window.Status,window.Diagnostic,window.StreamStart,window.FirstDecoded,
            window.Samples.Length/(double)o.SampleRate,o,results.ToArray(),[
                "Only the explicitly selected audio stream (default a:0) is measured, downmixed to mono; unselected streams are not a negative result and original files are unchanged.",
                "FFmpeg/FFprobe are external codecs/tools; every input permits only the file protocol and uses one thread.",
                "Whitening (.91) and signed normalized waveform projection reuse CampaignDialogue.Audio / RouteDialogue.Metrics techniques.",
                "Envelope candidates bound the search. A negative result does not prove absence outside the decoded interval or candidate budget.",
                "Multiple separated waveform anchors demonstrate timing correspondence, not visual identity, gameplay order or asset conversion.",
                "Uncertainty is observed offset spread plus sample quantization; it excludes unmeasured clock drift or incorrect source timestamps.",
                "Absent first-frame timestamp falls back to declared stream start; absent both is an error, never a zero-time assumption.",
                "No decoded samples, fingerprints or source byte excerpts are included in this report.",
                "Sources are processed sequentially. Managed measurement buffers are conservatively budgeted; external codec process total RAM is not an OS-enforced limit." ]);
    }

    internal sealed record MatchResult(AudioAnchorStatus Status,string Diagnostic,AudioAnchorHypothesis[] Hypotheses);
    internal static MatchResult Match(float[] window,float[] source,double windowOrigin,double sourceOrigin,AudioAnchorOptions o) {
        Validate(o);int rate=o.SampleRate,n=(int)Math.Round(o.AnchorSeconds*rate),block=Math.Max(1,rate/100);
        if(source.Length<n*3||window.Length<n)return new(AudioAnchorStatus.Insufficient,"Insufficient decoded duration for separated anchors.",[]);
        if(source.Any(x=>!float.IsFinite(x))||window.Any(x=>!float.IsFinite(x)))return new(AudioAnchorStatus.Error,"Non-finite decoded samples.",[]);
        var track=Whiten(window);var clip=Whiten(source);var te=Envelope(track,block);var ce=Envelope(clip,block);
        int en=n/block;var starts=new List<int>();
        for(int a=0;a<o.AnchorCount;a++) {
            int center=(int)((clip.Length-n)*(a+.5)/o.AnchorCount),best=-1;double energy=1e-9;
            for(int s=Math.Max(0,center-rate);s<=Math.Min(clip.Length-n,center+rate);s+=block*5) {
                if(starts.Any(x=>Math.Abs(x-s)<o.MinimumPointSeparationSeconds*rate))continue;
                double e=Dot(clip,s,clip,s,n);if(e>energy){energy=e;best=s;}
            }
            if(best>=0)starts.Add(best);
        }
        if(starts.Count<o.MinimumPoints)return new(AudioAnchorStatus.Insufficient,"Too few separated non-silent source anchors.",[]);
        var points=new List<AudioAnchorPoint>();double bestWave=0;int tested=0;
        foreach(int start in starts) {
            int ei=start/block;var candidates=EnvelopePeaks(te,ce,ei,en,o.EnvelopeCandidates);
            foreach(var candidate in candidates) {
                int expected=candidate.At*block+(start%block),radius=(int)(rate*.06);
                var peak=WavePeak(track,clip,start,n,expected,radius);
                bestWave=Math.Max(bestWave,peak.Score);tested++;
                if(peak.Score>=o.MinimumCorrelation)points.Add(new(sourceOrigin+start/(double)rate,
                    windowOrigin+peak.At/(double)rate,peak.Score,candidate.Score));
            }
        }
        var groups=new List<List<AudioAnchorPoint>>();
        foreach(var point in points.OrderByDescending(x=>x.Correlation)) {
            double offset=point.WindowSeconds-point.SourceSeconds;
            var group=groups.FirstOrDefault(g=>Math.Abs(g.Average(x=>x.WindowSeconds-x.SourceSeconds)-offset)<=o.OffsetToleranceSeconds);
            if(group==null){group=[];groups.Add(group);}
            if(!group.Any(x=>Math.Abs(x.SourceSeconds-point.SourceSeconds)<1d/rate))group.Add(point);
        }
        var hypotheses=groups.Select(g=> {
            var offsets=g.Select(x=>x.WindowSeconds-x.SourceSeconds).Order().ToArray();double center=offsets[offsets.Length/2];
            double span=g.Max(x=>x.SourceSeconds)-g.Min(x=>x.SourceSeconds);
            return new AudioAnchorHypothesis(center,(offsets.Max()-offsets.Min())/2+1d/rate,span,
                g.Count>=o.MinimumPoints&&span>=o.MinimumPointSeparationSeconds*(o.MinimumPoints-1),g.OrderBy(x=>x.SourceSeconds).ToArray());
        })
            .OrderByDescending(h=>h.Points.Length).ThenByDescending(h=>h.Points.Average(p=>p.Correlation)).ToArray();
        var sufficient=hypotheses.Where(x=>x.SufficientSupport).ToArray();
        return sufficient.Length switch {
            >1=>new(AudioAnchorStatus.Ambiguous,"Multiple offsets have independently supported anchors; repetition is unresolved.",sufficient),
            1=>new(AudioAnchorStatus.Correlated,"One offset is supported by multiple separated waveform anchors.",sufficient),
            _ when points.Count>0=>new(AudioAnchorStatus.Insufficient,"Some waveform anchors matched, but no offset has enough separated support; partial hypotheses are not accepted timings.",hypotheses.Take(5).ToArray()),
            _=>new(AudioAnchorStatus.NoMatch,$"No accepted waveform correspondence in bounded search; best signed correlation={bestWave.ToString("F6",CultureInfo.InvariantCulture)}, candidates={tested}, threshold={o.MinimumCorrelation.ToString(CultureInfo.InvariantCulture)}.",[])
        };
    }
    static float[] Whiten(float[] input) {var a=(float[])input.Clone();for(int i=a.Length-1;i>0;i--)a[i]-=.91f*a[i-1];return a;}
    static float[] Envelope(float[] samples,int block) {
        var e=new float[samples.Length/block];for(int i=0;i<e.Length;i++)e[i]=(float)Math.Log(1+100*Math.Sqrt(Dot(samples,i*block,samples,i*block,block)/block));return e;
    }
    readonly record struct Peak(int At,double Score);
    static Peak[] EnvelopePeaks(float[] track,float[] clip,int start,int n,int count) {
        if(start+n>clip.Length||track.Length<n)return [];
        var reference=new float[n];double mean=0;for(int j=0;j<n;j++)mean+=clip[start+j];mean/=n;
        for(int j=0;j<n;j++)reference[j]=(float)(clip[start+j]-mean);
        double xx=Dot(reference,0,reference,0,n);if(xx<1e-12)return [];
        var peaks=new List<Peak>();double sum=0,yy=Dot(track,0,track,0,n);for(int j=0;j<n;j++)sum+=track[j];
        for(int i=0;i<=track.Length-n;i++) {
            double power=yy-sum*sum/n;double score=power>1e-12?Dot(track,i,reference,0,n)/Math.Sqrt(power*xx):0;
            peaks.Add(new(i,score));
            if(i<track.Length-n){sum+=track[i+n]-track[i];yy+=(double)track[i+n]*track[i+n]-(double)track[i]*track[i];}
        }
        var chosen=new List<Peak>();foreach(var p in peaks.OrderByDescending(x=>x.Score)) {
            if(chosen.All(x=>Math.Abs(x.At-p.At)>50))chosen.Add(p);if(chosen.Count==count)break;
        }
        return chosen.ToArray();
    }
    static Peak WavePeak(float[] track,float[] clip,int start,int n,int center,int radius) {
        double xx=Dot(clip,start,clip,start,n);var best=new Peak(0,0);
        for(int i=Math.Max(0,center-radius);i<=Math.Min(track.Length-n,center+radius);i++) {
            double yy=Dot(track,i,track,i,n),score=yy>1e-12?Dot(track,i,clip,start,n)/Math.Sqrt(xx*yy):0;
            if(score>best.Score)best=new(i,score);
        }
        return best;
    }
    static double Dot(float[] a,int ai,float[] b,int bi,int count) {
        var sum=Vector<float>.Zero;int i=0;for(;i<=count-Vector<float>.Count;i+=Vector<float>.Count)sum+=new Vector<float>(a,ai+i)*new Vector<float>(b,bi+i);
        double result=Vector.Sum(sum);for(;i<count;i++)result+=(double)a[ai+i]*b[bi+i];return result;
    }
    static void Validate(AudioAnchorOptions o) {
        if(o.SampleRate is <1000 or >12000||o.MaximumDecodeSeconds is <1 or >3600||o.AnchorSeconds is <.5 or >10||o.AnchorCount is <3 or >20||o.MinimumPoints<2||o.MinimumPoints>o.AnchorCount||o.MinimumPointSeparationSeconds<o.AnchorSeconds||o.MinimumCorrelation is <.1 or >1||o.OffsetToleranceSeconds is <=0 or >1||o.EnvelopeCandidates is <2 or >100||o.TimeoutSeconds is <1 or >600)throw new ArgumentException("Invalid audio anchor options.");
        if(o.MaximumManagedMemoryMiB<32||o.MaximumManagedMemoryMiB>2048||o.MaximumDecodeSeconds*o.SampleRate*4*12+(16<<20)>o.MaximumManagedMemoryMiB*1048576d)throw new ArgumentException("Requested audio buffers exceed managed memory budget.");
        if(o.SourceAudioStreamIndex is <0 or >63||o.WindowAudioStreamIndex is <0 or >63)throw new ArgumentException("Invalid audio stream index.");
    }
    static void Local(string file) {
        if(!Path.IsPathFullyQualified(file)||file.StartsWith("\\\\",StringComparison.Ordinal)||file.Contains("://",StringComparison.Ordinal)||!File.Exists(file))throw new InvalidDataException("Expected existing verified local file: "+file);
        FileSystemInfo? cursor=new FileInfo(file);while(cursor!=null){if((cursor.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Redirected media/tool paths are not accepted.");cursor=cursor is FileInfo f?f.Directory:((DirectoryInfo)cursor).Parent;}
    }
    static string Digest(string file){using var input=File.OpenRead(file);return Convert.ToHexStringLower(SHA256.HashData(input));}
    sealed record Decoded(AudioAnchorStatus Status,string? Diagnostic,string? Codec,double? StreamStart,double? FirstDecoded,double? Duration,float[] Samples,bool Truncated) {
        internal double Origin=>FirstDecoded??StreamStart??throw new InvalidDataException("Unknown audio origin.");
    }
    static double? Number(JsonElement e,string name) => e.TryGetProperty(name,out var v)&&double.TryParse(v.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out double n)&&double.IsFinite(n)?n:null;
    static async Task<Decoded> Decode(string ffmpeg,string ffprobe,string file,int streamIndex,AudioAnchorOptions o,CancellationToken token) {
        try {
            var probe=await Run(ffprobe,["-v","error","-protocol_whitelist","file","-threads","1","-select_streams","a:"+streamIndex,"-read_intervals","%+0.25","-show_frames","-show_entries","frame=best_effort_timestamp_time,pts_time:stream=codec_name,start_time,duration:format=duration","-of","json",file],o.TimeoutSeconds,2<<20,token);
            using var document=JsonDocument.Parse(probe);var root=document.RootElement;var streams=root.GetProperty("streams");
            if(streams.GetArrayLength()==0)return new(AudioAnchorStatus.NoAudio,"No selected audio stream a:"+streamIndex+".",null,null,null,null,[],false);
            var stream=streams[0];string? codec=stream.TryGetProperty("codec_name",out var c)?c.GetString():null;
            double? origin=Number(stream,"start_time"),first=null,duration=Number(stream,"duration");
            if(root.TryGetProperty("format",out var format))duration??=Number(format,"duration");
            if(root.TryGetProperty("frames",out var frames))foreach(var frame in frames.EnumerateArray()){first=Number(frame,"best_effort_timestamp_time")??Number(frame,"pts_time");if(first!=null)break;}
            if(first==null&&origin==null)return new(AudioAnchorStatus.Error,"Audio timestamp origin unavailable.",codec,origin,first,duration,[],false);
            var bytes=await Run(ffmpeg,["-nostdin","-v","error","-protocol_whitelist","file","-threads","1","-filter_threads","1","-i",file,"-map","0:a:"+streamIndex,"-vn","-t",o.MaximumDecodeSeconds.ToString(CultureInfo.InvariantCulture),"-ac","1","-ar",o.SampleRate.ToString(CultureInfo.InvariantCulture),"-threads","1","-f","f32le","pipe:1"],o.TimeoutSeconds,checked((int)Math.Ceiling((o.MaximumDecodeSeconds+1)*o.SampleRate*4)),token);
            if(bytes.Length%4!=0)throw new InvalidDataException("Incomplete PCM sample.");
            float[] samples=MemoryMarshal.Cast<byte,float>(bytes.AsSpan()).ToArray();bool truncated=duration>o.MaximumDecodeSeconds||(duration==null&&samples.Length>=o.MaximumDecodeSeconds*o.SampleRate-1);
            return new(samples.Length<o.SampleRate*o.AnchorSeconds*3?AudioAnchorStatus.Insufficient:AudioAnchorStatus.Ready,
                samples.Length<o.SampleRate*o.AnchorSeconds*3?"Decoded audio is too short for multiple anchors.":null,codec,origin,first,duration,samples,truncated);
        }catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}
        catch(Exception error){return new(AudioAnchorStatus.Error,error.GetType().Name+": "+error.Message,null,null,null,null,[],false);}
    }
    static async Task<byte[]> Run(string executable,string[] args,int timeout,int maximumBytes,CancellationToken token) {
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(token);linked.CancelAfter(TimeSpan.FromSeconds(timeout));
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in args)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Could not start local media tool.");
        using var registration=linked.Token.Register(()=>{try{process.Kill(true);}catch(InvalidOperationException){}});
        var stderr=BoundedError(process.StandardError,linked.Token);using var result=new MemoryStream();var buffer=new byte[65536];
        int n;while((n=await process.StandardOutput.BaseStream.ReadAsync(buffer,linked.Token))>0){if(result.Length+n>maximumBytes){process.Kill(true);throw new InvalidDataException("Media tool exceeded bounded output.");}result.Write(buffer,0,n);}
        await process.WaitForExitAsync(linked.Token);string error=await stderr;
        if(process.ExitCode!=0)throw new InvalidDataException("Local media tool exit "+process.ExitCode+": "+error[..Math.Min(error.Length,1500)]);
        return result.ToArray();
    }
    static async Task<string> BoundedError(StreamReader reader,CancellationToken token) {
        var text=new System.Text.StringBuilder();var chars=new char[2048];int n;bool truncated=false;
        while((n=await reader.ReadAsync(chars,token))>0){int keep=Math.Min(n,16384-text.Length);if(keep>0)text.Append(chars,0,keep);if(keep<n)truncated=true;}
        if(truncated)text.Append(" [stderr truncated]");return text.ToString();
    }
}
