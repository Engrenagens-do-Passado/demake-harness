#if HELEN_PROFILES && HELENUI && LONGPLAY && HELEN_CAMERA
using System.Text.Json;
using CameraTrack;
using PcProfiles;
using Files = PcProfiles.Files;
using V = System.Numerics.Vector3;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static partial class HourCamera
{
    // The HelenUI Depth Anything renderer normalises near/far percentiles in
    // each frame. Compare ordering only, never derive metric distance from grey.
    sealed record Sample(int X,int Y,double Near);
    sealed record Depth(int Count,double? Rank);
    static double[] Ranks(double[] values)
    {
        var indices=Enumerable.Range(0,values.Length).OrderBy(i=>values[i]).ToArray();
        var result=new double[indices.Length];
        int start=0;
        while(start<indices.Length)
        {
            int end=start+1;
            while(end<indices.Length && values[indices[end]]==values[indices[start]])end++;
            for(int i=start;i<end;i++)result[indices[i]]=.5*(start+end-1);
            start=end;
        }
        return result;
    }
    static double? Spearman(double[] x,double[] y)
    {
        if(x.Length!=y.Length || x.Length<12)return null;
        var u=Ranks(x);
        var v=Ranks(y);
        double aa=0,ab=0,bb=0,mid=.5*(u.Length-1);
        for(int i=0;i<u.Length;i++)
        {
            double a=u[i]-mid,b=v[i]-mid;
            aa+=a*a;ab+=a*b;bb+=b*b;
        }
        return aa*bb>0?ab/Math.Sqrt(aa*bb):null;
    }

    static void Clock(string path,DocumentJson data)=>Clock(path,data.Frames,data.Fps);

    internal static void Clock(string path,int frames,double fps)
    {
        using var probe=PcProfiles.Media.Start("ffprobe","-v","error","-show_entries",
            "stream=codec_type,nb_frames,avg_frame_rate,r_frame_rate,width,height,start_time,duration","-of","json",path);
        using var info=JsonDocument.Parse(probe.StandardOutput.ReadToEnd());
        probe.WaitForExit();
        var stream=info.RootElement.GetProperty("streams").EnumerateArray().Single();
        double Rate(string key)
        {
            var r=stream.GetProperty(key).GetString()!.Split('/');
            return double.Parse(r[0],Inv)/double.Parse(r[1],Inv);
        }
        if(probe.ExitCode!=0 || stream.GetProperty("codec_type").GetString()!="video" ||
            int.Parse(stream.GetProperty("nb_frames").GetString()!,Inv)!=frames ||
            stream.GetProperty("width").GetInt32()*9!=stream.GetProperty("height").GetInt32()*16 ||
            Math.Abs(Rate("avg_frame_rate")-fps)>1e-5 || Math.Abs(Rate("r_frame_rate")-fps)>1e-5 ||
            Math.Abs(Number(stream.GetProperty("start_time").GetString()!))>1e-4 ||
            Math.Abs(Number(stream.GetProperty("duration").GetString()!)*fps-frames)>.05)
            throw new InvalidDataException("Reference and depth clocks must match");
    }

    static Dictionary<int,List<Sample>> Points(string folder,DocumentJson data,TrackJson track)
    {
        // The plugin sorts components by size, whereas the text export keeps
        // COLMAP's original indices. Verify membership, intrinsics and centres.
        foreach(var dir in Directory.EnumerateDirectories(folder))
        {
            using var cameras=File.OpenText(Path.Combine(dir,"cameras.txt"));
            var camera=ColmapText.ReadCameras(cameras).Single();
            if(camera.Model!=track.Camera.Model || camera.Width!=data.Width || camera.Height!=data.Height ||
               Math.Abs(camera.Parameters[0]-track.Camera.Focal)>.00051)continue;
            string images=Path.Combine(dir,"images.txt");
            using var views=File.OpenText(images);
            var items=ColmapText.ReadImages(views).ToDictionary(i=>Geometry.FrameFromFileName(i.Name,data.Step));
            if(items.Count!=track.Registered || track.Poses.Any(p=>!items.TryGetValue(p.Frame,out var im) ||
                    V.Distance(Vec(Geometry.CameraCentre(im.Q,im.T)),Vec(p.C))>.001))continue;
            // The compact JSON cloud is for display. Join the full, observed
            // image points to the bundle via COLMAP's POINT3D_ID instead.
            var xyz=new Dictionary<long,V>();
            foreach(string line in File.ReadLines(Path.Combine(dir,"points3D.txt")))
            {
                if(line.StartsWith('#') || string.IsNullOrWhiteSpace(line))continue;
                var fields=line.Split(' ',9,StringSplitOptions.RemoveEmptyEntries);
                if(Number(fields[7])<=2)
                    xyz.Add(long.Parse(fields[0],Inv),new V(Number(fields[1]),Number(fields[2]),Number(fields[3])));
            }
            var frames=new Dictionary<int,List<Sample>>();
            using var raw=File.OpenText(images);
            while(raw.ReadLine() is { } header)
            {
                if(header.StartsWith('#') || string.IsNullOrWhiteSpace(header))continue;
                int frame=Geometry.FrameFromFileName(header.Split(' ',StringSplitOptions.RemoveEmptyEntries)[^1],data.Step);
                var item=items[frame];
                var q=Quaternion(item.Q);
                var center=Vec(Geometry.CameraCentre(item.Q,item.T));
                var triples=(raw.ReadLine()??throw new EndOfStreamException()).Split(' ',StringSplitOptions.RemoveEmptyEntries);
                var samples=new List<Sample>();
                for(int j=0;j<triples.Length;j+=3)
                {
                    if(!xyz.TryGetValue(long.Parse(triples[j+2],Inv),out var p))continue;
                    var v=V.Transform(p-center,q);
                    if(v.Z<=0)continue;
                    double x=Number(triples[j]),y=Number(triples[j+1]);
                    var k=camera.Parameters;
                    double a=v.X/v.Z,b=v.Y/v.Z,f=k[0]*(1+k[3]*(a*a+b*b));
                    if(Math.Pow(x-k[1]-a*f,2)+Math.Pow(y-k[2]-b*f,2)>9)continue;
                    int px=(int)(1280*x/data.Width),py=(int)(720*y/data.Height);
                    if(px is >=0 and <1280 && py is >=0 and <720)samples.Add(new Sample(px,py,-v.Z));
                }
                frames.Add(frame,samples);
            }
            return frames;
        }
        throw new InvalidDataException($"Missing text export for component {track.Id}");
    }

    static Dictionary<int,Depth> Measure(string folder,DocumentJson data,TrackJson track,string video)
    {
        var points=Points(folder,data,track);
        var depth=new Dictionary<int,Depth>();
        PcProfiles.Media.Decode(video,points.Keys.Order().ToArray(),(n,gray)=>{
            var samples=points[n];
            var near=samples.Select(s=>s.Near).ToArray();
            var pixels=samples.Select(s=>(double)gray.At<byte>(s.Y,s.X)).ToArray();
            depth[n]=new Depth(samples.Count,Spearman(near,pixels));
        },CancellationToken.None);
        return depth;
    }
}
#endif
