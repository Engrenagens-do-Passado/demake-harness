#if HELEN_PROFILES && HELENUI && LONGPLAY && HELEN_CAMERA
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using PcProfiles;
using Files = PcProfiles.Files;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static partial class HelenHour
{
    internal const string MotionColumns="frame,features,focal640,support,yawLeftDeg,pitchUpDeg,rollDeg,movementSupport,forward,right,down,errorPx,offset";

    // A camera bundle may be compared to either the original image flow or
    // the motion decomposed with inverse depth. Reuse the original timestamps
    // and scene exclusions in both cases. A guide is never a substitute video.
    internal static string GuideEvidence(string hour,string guide,Source src,string flowHash)
    {
        string root=Path.Combine(hour,"helenui"),scanPath=Path.Combine(root,"helenui.json");
        var scan=Files.Read<Report>(scanPath);
        using var json=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(guide,"guia.json")));
        var m=json.RootElement;
        string sha=Catalog.Hash(Path.Combine(guide,"guia.csv"));
        if(m.GetProperty("schema").GetString()!="helenui-guide-v1" ||
           m.GetProperty("game").GetString()!=src.Slug || m.GetProperty("sourceSha256").GetString()!=src.Sha256 ||
           m.GetProperty("frames").GetInt32()!=src.Frames || m.GetProperty("numerator").GetInt32()!=src.Numerator ||
           m.GetProperty("denominator").GetInt32()!=src.Denominator || m.GetProperty("flowSha256").GetString()!=flowHash ||
           m.GetProperty("csvSha256").GetString()!=sha || m.GetProperty("scanSha256").GetString()!=Catalog.Hash(scanPath) ||
           scan.Source!=src || scan.First!=0 || scan.End!=src.Frames || scan.Samples!=src.Frames || scan.Stride!=1 ||
           m.GetProperty("profileSha256").GetString()!=scan.ProfileSha256 ||
           m.GetProperty("lensSha256").GetString()!=GuideLens(Path.Combine(root,"lente.json"),src,m.GetProperty("nominal640").GetDouble()).LensSha ||
           m.GetProperty("depthSha256").GetString()!=CheckRangeFile(root,src,Path.Combine(root,"profundidade.mp4")))
            throw new InvalidDataException("Depth motion belongs to another reference or measurement run");
        return sha;
    }

    // Focal lengths are supplied at a reference width of 640. A calibration
    // outside its reviewed interval is a prior, never a verified zoom curve.
    static (double[] Focal,string? LensSha) GuideLens(string path,Source src,double nominal)
    {
        static bool Reasonable(double f)=>f>=120 && f<=1600;
        if(!Reasonable(nominal))throw new ArgumentException("Invalid base focal length");
        var result=Enumerable.Repeat(nominal,src.Frames).ToArray();
        if(!File.Exists(path))return(result,null);
        var reviewed=new bool[src.Frames];
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        var lens=doc.RootElement;
        if(lens.GetProperty("game").GetString()!=src.Slug || lens.GetProperty("sourceSha256").GetString()!=src.Sha256 ||
           lens.GetProperty("width").GetInt32()!=640 || lens.GetProperty("height").GetInt32()!=360)
            throw new InvalidDataException("Lens calibration belongs to another reference");
        foreach(string mode in new[]{"windows","running"})
        {
            if(!lens.TryGetProperty(mode,out var windows))continue;
            foreach(var a in windows.EnumerateArray())
            {
                int first=a.GetProperty("first").GetInt32(),end=a.GetProperty("end").GetInt32();
                double f=a.GetProperty("focal").GetDouble();
                if(!Reasonable(f)||first<0||first>=end||end>src.Frames)
                    throw new InvalidDataException("Bad focal interval");
                for(int i=first;i<end;i++)
                {
                    if(reviewed[i])throw new InvalidDataException("Overlapping lens calibration");
                    reviewed[i]=true;result[i]=f;
                }
            }
        }
        return (result,Catalog.Hash(path));
    }

    static string CheckRangeFile(string folder,Source src,string movie)
    {
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder,"profundidade.json")));
        var range=doc.RootElement;
        if(range.GetProperty("sourceSha256").GetString()!=src.Sha256 ||
           range.GetProperty("frames").GetInt32()!=src.Frames ||
           range.GetProperty("audioStreams").GetInt32()!=0 ||
           range.GetProperty("signal").GetString()!="relative inverse depth" ||
           new FileInfo(movie).Length!=range.GetProperty("size").GetInt64())
            throw new InvalidDataException("Depth receipt belongs to another reference");
        string sha=Catalog.Hash(movie);
        if(range.GetProperty("sha256").GetString()!=sha)throw new InvalidDataException("Changed depth movie");
        HourCamera.Clock(movie,src.Frames,src.Rate);
        return sha;
    }

    internal static int JoinDepth(ReadOnlySpan<CameraFlow.Sample> points,double f,int w,int h,
        byte[] before,byte[] after,byte[] oldMask,byte[] mask,Span<DepthFlow.Feature> dst)
    {
        // The two depths are in independently normalised coordinates. Average
        // them at the two ends of the correspondence, not at the midpoint pixel.
        int count=0;
        foreach(var p in points)
        {
            double x=p.X*f+w*.5,y=p.Y*f+h*.5;
            int x0=(int)Math.Round(x-.5*p.U),y0=(int)Math.Round(y-.5*p.V);
            int x1=(int)Math.Round(x+.5*p.U),y1=(int)Math.Round(y+.5*p.V);
            if((uint)x0>=w || (uint)y0>=h || (uint)x1>=w || (uint)y1>=h ||
               oldMask[y0*w+x0]==0 || mask[y1*w+x1]==0)continue;
            int d0=before[(y0/2)*(w/2)+x0/2],d1=after[(y1/2)*(w/2)+x1/2];
            if(Math.Abs(d0-d1)>70)continue;
            dst[count++]=new DepthFlow.Feature(p.X,p.Y,p.U,p.V,(d0+d1)/510d,p.Cell);
        }
        return count;
    }

    static void Guide(string compiled,string hour,string tracks,double nominal,string destination)
    {
        if(Path.Exists(destination))throw new IOException("Choose a fresh directory for depth motion");
        var folder=new DirectoryInfo(hour);
        var (src,plan)=Validated(compiled,folder.Name);
        var hours=folder.Parent!.FullName;
        var root=Path.Combine(hour,"helenui");
        var scanPath=Path.Combine(root,"helenui.json");
        var scan=Files.Read<Report>(scanPath);
        if(Inspect(hours,folder.Name)!=src || scan.Source!=src || scan.First!=0 || scan.End!=src.Frames ||
            scan.Stride!=1 || scan.Samples!=src.Frames || scan.ProfileSha256!=Catalog.Hash(Project(compiled,src)) ||
            scan.ArchiveSha256!=Catalog.Hash(Archive(compiled,src)))
            throw new InvalidDataException("Unmatched full-rate HelenUI scan");
        var known=plan.Anchors.Select(a=>a.Id).ToHashSet();
        int ends=0;
        foreach(var part in scan.Runs)
        {
            if(part.Start!=ends || part.End<=ends || part.End>src.Frames ||
               part.Signals.Any(id=>!known.Contains(id)))throw new InvalidDataException("Broken cue timeline");
            ends=part.End;
        }
        if(ends!=src.Frames)throw new InvalidDataException("Incomplete cue timeline");
        var meta=CameraFlow.ReadHeader(tracks);
        if(meta.SourceSha256!=src.Sha256 || meta.Frames!=src.Frames ||
            meta.RateNumerator*(long)src.Denominator!=meta.RateDenominator*(long)src.Numerator ||
            meta.Width*9!=meta.Height*16 || meta.Height%2!=0)
            throw new InvalidDataException("Unmatched feature tracks");
        string movie=Path.Combine(root,"profundidade.mp4");
        var depthSha256=CheckRangeFile(root,src,movie);
        var (focal,lensSha256)=GuideLens(Path.Combine(root,"lente.json"),src,nominal);
        var (flow,play,flowSha256)=HourCamera.ReadFlow(hour,src,0,src.Frames);
        int w=meta.Width,h=meta.Height;
        var before=new byte[w*h/4];var after=new byte[w*h/4];
        var points=new CameraFlow.Sample[meta.MaxPoints];
        var observations=new DepthFlow.Feature[meta.MaxPoints];
        var bins=new int[24];
        var oldMask=new byte[w*h];var mask=new byte[w*h];
        int run=0,usable=0,strong=0,moving=0,checkedPairs=0,consistent=0;
        Directory.CreateDirectory(destination);
        string csv=Path.Combine(destination,"guia.csv");
        var timer=Stopwatch.StartNew();
        using var stream=CameraFlow.Open(tracks,meta);
        using var decode=PcProfiles.Media.Start("ffmpeg","-v","error","-nostdin","-threads","2","-filter_threads","1",
            "-i",Path.GetFullPath(movie),"-map","0:v:0","-an","-sn","-dn","-fps_mode","passthrough",
            "-vf",$"scale={w/2}:{h/2}:flags=bilinear,format=gray","-threads","1","-f","rawvideo","-");
        try
        {
            var pixels=decode.StandardOutput.BaseStream;
            using var writer=new StreamWriter(File.Open(csv,FileMode.CreateNew,FileAccess.Write,FileShare.Read));
            writer.WriteLine(MotionColumns);
            for(int i=0;i<src.Frames;i++)
            {
                pixels.ReadExactly(after);
                if(i==scan.Runs[run].End)run++;
                var part=scan.Runs[run];
                bool newMask=i==part.Start;
                if(newMask)
                {
                    (oldMask,mask)=(mask,oldMask);
                    using var image=MaskImage(src.Slug,plan,part.Signals.ToHashSet(),w);
                    if(image.Rows!=h || !image.IsContinuous())throw new InvalidDataException("Bad HelenUI mask stride");
                    Marshal.Copy(image.Data,mask,0,mask.Length);
                }
                double f=focal[i]*w/640;
                var m=CameraFlow.ReadSamples(stream,meta,points,bins,f);
                var fit=default(DepthFlow.Fit);
                int count=0;
                if(i>0 && play[i-1] && play[i] && focal[i]==focal[i-1])
                {
                    count=JoinDepth(points.AsSpan(0,m.Count),f,w,h,before,after,newMask?oldMask:mask,mask,observations);
                    fit=DepthFlow.Estimate(observations.AsSpan(0,count),f);
                }
                (before,after)=(after,before);
                if(fit.Support>0)usable++;
                if(fit.Move>=.38)moving++;
                if(fit.Support>=.38)
                {
                    strong++;
                    if(flow[i] is {} refFit)
                    {
                        checkedPairs++;
                        double dx=fit.Yaw-refFit.H,dy=fit.Pitch-refFit.P;
                        if(dx*dx+dy*dy<1)consistent++;
                    }
                }
                writer.WriteLine(FormattableString.Invariant($"{i},{count},{focal[i]:F6},{fit.Support:F5},{fit.Yaw:F6},{fit.Pitch:F6},{fit.Roll:F6},{fit.Move:F5},{fit.Forward:F5},{fit.Right:F5},{fit.Down:F5},{fit.Error:F4},{fit.Shift:F4}"));
                if((i+1)%18000==0)Console.WriteLine($"HELEN_GUIDE {src.Slug} {i+1}/{src.Frames} strong={strong} elapsed={timer.Elapsed.TotalSeconds:F1}");
            }
            if(stream.BaseStream.Position!=stream.BaseStream.Length || pixels.ReadByte()!=-1)
                throw new InvalidDataException("Extra depth or feature frames");
            decode.WaitForExit();
            if(decode.ExitCode!=0)throw new IOException("Depth decode failed");
        }
        finally { if(!decode.HasExited){decode.Kill();decode.WaitForExit();} }
        Files.Save(Path.Combine(destination,"guia.json"),new {
            schema="helenui-guide-v1",game=src.Slug,sourceSha256=src.Sha256,src.Frames,src.Numerator,src.Denominator,
            scan.ProfileSha256,scanSha256=Catalog.Hash(scanPath),meta.TracksSha256,flowSha256,depthSha256,
            nominal640=nominal,lensSha256,analysisWidth=w,csvSha256=Catalog.Hash(csv),
            usable,strong,moving,checkedPairs,consistent
        });
        Console.WriteLine($"HELEN_GUIDE_OK {src.Slug} usable={usable} strong={strong} moving={moving} agree={consistent}/{checkedPairs}");
    }
}
#endif
