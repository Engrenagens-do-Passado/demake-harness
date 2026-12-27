#if LONGPLAY
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using OpenCvSharp;

namespace helengine.demake.unreal3.ReferenceWindow;

// Reuse the bidirectional Lucas-Kanade checks of doom3-harness/Motion/Flow.
// Keep the correspondences, including independent motion near the edges.
// Different lenses and modes can then be tested against the same measurements.
internal static class VideoTracks
{
    internal const int Width=512, Quant=32;
    internal readonly record struct Match(double X,double Y,double U,double V);
    internal sealed record Header(int Version,string SourceSha256,int VideoWidth,int VideoHeight,
        int Width,int Height,int Frames,int RateNumerator,int RateDenominator,int MaxPoints,int Quantization,
        string TracksSha256,long PairsWithEvidence,long TotalMatches);

    static Process Run(string executable,params string[] args)
    {
        var start=new ProcessStartInfo(executable) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(var arg in args)start.ArgumentList.Add(arg);
        return Process.Start(start)??throw new IOException("Could not start "+executable);
    }

    static (int Width,int Height,int Num,int Den,int Count) Inspect(string movie)
    {
        using var probe=Run("ffprobe","-v","error","-select_streams","v:0","-show_entries",
            "stream=width,height,avg_frame_rate,nb_frames,duration,start_time","-of","json",movie);
        var err=probe.StandardError.ReadToEndAsync();
        var body=probe.StandardOutput.ReadToEnd();probe.WaitForExit();
        if(probe.ExitCode!=0)throw new IOException(err.GetAwaiter().GetResult());
        using var doc=JsonDocument.Parse(body);
        var video=doc.RootElement.GetProperty("streams")[0];
        var rate=video.GetProperty("avg_frame_rate").GetString()!.Split('/');
        int w=video.GetProperty("width").GetInt32(),h=video.GetProperty("height").GetInt32(),
            n=int.Parse(rate[0],CultureInfo.InvariantCulture),d=int.Parse(rate[1],CultureInfo.InvariantCulture),
            count=int.Parse(video.GetProperty("nb_frames").GetString()!,CultureInfo.InvariantCulture);
        double seconds=double.Parse(video.GetProperty("duration").GetString()!,CultureInfo.InvariantCulture);
        if(w<=0||h<=0||n<=0||d<=0||count<2||!double.IsFinite(seconds)||Math.Abs(seconds*n/d-count)>.05)
            throw new InvalidDataException("Expected a fixed-rate video with known frame count");
        return (w,h,n,d,count);
    }

    internal static void Extract(string source,string destination,int limit)
    {
        var movie=Path.GetFullPath(source);
        if(Directory.Exists(destination)||File.Exists(destination)||limit<0||limit==1)
            throw new InvalidDataException("Use a fresh track folder and a frame count of 0 (all) or at least 2");
        var (width,height,num,den,count)=Inspect(movie);
        int frames=limit==0?count:Math.Min(count,limit);
        int h=(int)Math.Round((double)height*Width/width);
        if(h<160||h>512)throw new InvalidDataException("Expected a landscape video");
        Cv2.SetNumThreads(1);
        string hash=Program.Hash(movie);
        Directory.CreateDirectory(destination);
        var path=Path.Combine(destination,"tracks.bin");
        using var a=new Mat(h,Width,MatType.CV_8UC1);
        using var b=new Mat(h,Width,MatType.CV_8UC1);
        using var mask=new Mat(h,Width,MatType.CV_8UC1,Scalar.Black);
        using var diff=new Mat();
        Cv2.Rectangle(mask,new Rect(10,h/12,Width-20,h*72/100),Scalar.White,-1);
        Cv2.Circle(mask,new Point(Width/2,h/2),13,Scalar.Black,-1);
        Cv2.Rectangle(mask,new Rect(Width/2,h*63/100,Width/2,h/4),Scalar.Black,-1);
        var bytes=new byte[Width*h];
        const int budget=184;
        var saved=new ushort[budget*4];
        var view=new Size(19,19);
        long pairs=0,total=0;
        var stamp=Stopwatch.StartNew();
        using var pipe=Run("ffmpeg","-nostdin","-v","error","-xerror","-threads","2","-i",movie,
            "-map","0:v:0","-filter_threads","1","-vf",$"scale={Width}:{h}:flags=area,format=gray",
            "-frames:v",frames.ToString(CultureInfo.InvariantCulture),"-an","-sn","-dn",
            "-fps_mode","passthrough","-pix_fmt","gray","-threads","1","-f","rawvideo","pipe:1");
        var errors=pipe.StandardError.ReadToEndAsync();
        try
        {
            using var store=new BinaryWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,1<<20));
            store.Write("VTR1"u8);store.Write(Width);store.Write(h);store.Write(frames);
            store.Write(num);store.Write(den);store.Write(Quant);
            var stream=pipe.StandardOutput.BaseStream;
            for(int i=0;i<frames;i++)
            {
                stream.ReadExactly(bytes);
                var now=i%2==0?a:b;
                var prior=i%2==0?b:a;
                Marshal.Copy(bytes,0,now.Data,bytes.Length);
                int matches=0;
                double difference=0;
                if(i>0)
                {
                    Cv2.Absdiff(prior,now,diff);
                    difference=Cv2.Mean(diff,mask).Val0;
                    if(difference>.008)
                    {
                        var points=Cv2.GoodFeaturesToTrack(prior,budget,.004,8,mask,5,false,.04);
                        if(points.Length>0)
                        {
                            Point2f[] next=[],back=[];
                            Cv2.CalcOpticalFlowPyrLK(prior,now,points,ref next,out var ok,out var err,view,3);
                            Cv2.CalcOpticalFlowPyrLK(now,prior,next,ref back,out var reverse,out var revErr,view,3);
                            for(int k=0;k<points.Length;k++)
                            {
                                var p=points[k];var q=next[k];
                                if(ok[k]==0||reverse[k]==0||!(err[k]<25)||!(revErr[k]<25)||
                                    !(q.X>=0 && q.X<Width && q.Y>=0 && q.Y<h)||
                                    mask.At<byte>((int)q.Y,(int)q.X)==0||!(p.DistanceTo(back[k])<1.15)||
                                    !(p.DistanceTo(q)<92))continue;
                                int at=matches++*4;
                                saved[at]=Encode(p.X);saved[at+1]=Encode(p.Y);
                                saved[at+2]=Encode(q.X);saved[at+3]=Encode(q.Y);
                            }
                        }
                    }
                }
                store.Write((float)difference);store.Write((ushort)matches);
                for(int j=0;j<matches*4;j++)store.Write(saved[j]);
                if(matches>=12)pairs++;
                total+=matches;
                if((i+1)%3000==0)Console.WriteLine(FormattableString.Invariant($"TRACK_PROGRESS {i+1}/{frames} rate={(i+1)/stamp.Elapsed.TotalSeconds:F1} pairs={pairs}"));
            }
            if(stream.ReadByte()!=-1)throw new InvalidDataException("Unexpected trailing video bytes");
            pipe.WaitForExit();
            if(pipe.ExitCode!=0)throw new IOException("Video decoder failed: "+errors.GetAwaiter().GetResult());
        }
        catch
        {
            if(!pipe.HasExited)pipe.Kill();
            pipe.WaitForExit();
            Console.Error.WriteLine(errors.GetAwaiter().GetResult());
            throw;
        }
        var header=new Header(1,hash,width,height,Width,h,frames,num,den,budget,Quant,Program.Hash(path),pairs,total);
        File.WriteAllText(Path.Combine(destination,"header.json"),JsonSerializer.Serialize(header,Program.Json));
        Console.WriteLine($"TRACK_OK frames={frames} pairs={pairs} matches={total} seconds={stamp.Elapsed.TotalSeconds:F1}");
        static ushort Encode(float v)=>checked((ushort)MathF.Round(v*Quant));
    }
}
#endif
