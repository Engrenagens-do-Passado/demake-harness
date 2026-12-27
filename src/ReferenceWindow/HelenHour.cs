#if HELEN_PROFILES && HELENUI && LONGPLAY
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenCvSharp;
using PcProfiles;
using Game = PcProfiles.Game;
using Files = PcProfiles.Files;
using Reader = PcProfiles.Reader;

namespace helengine.demake.unreal3.ReferenceWindow;

// Only the reviewed, silent first-hour files are inputs. No process capture,
// game automation, model provider or access to unrelated windows is involved.
internal static partial class HelenHour
{
    internal sealed record Source(string Slug, string Title, string Sha256, int Frames, int Numerator, int Denominator)
    {
        public double Rate => Numerator/(double)Denominator;
        public double At(int frame) => (double)frame*Denominator/Numerator;
        // PcProfiles.Game.Fps is an integer hint in the original 30 s tool.
        // Timings here always use the rational rate from the video receipt.
        public Game Model() => new(Slug, "locadora-"+Slug, Title, (int)Math.Round(Rate), Sha256);
    }

    static string Video(string directory,string slug)=>Path.Combine(directory,slug,"referencia.mp4");
    internal static Source Inspect(string directory,string slug)
    {
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory,slug,"referencia.json")));
        var info=doc.RootElement;
        using var title=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory,slug,"ficha.json")));
        var rate=info.GetProperty("rate").ToString();
        var (num,den)=rate switch
        {
            "30" or "30/1"=>(30,1), "60" or "60/1"=>(60,1), "2997/100"=>(2997,100),
            "30000/1001"=>(30000,1001), _=>throw new InvalidDataException("Unhandled rate "+rate)
        };
        var count=info.GetProperty("frames").GetInt32();
        var hash=info.GetProperty("sha256").GetString()!;
        var file=Video(directory,slug);
        if(info.GetProperty("game").GetString()!=slug || title.RootElement.GetProperty("game").GetString()!=slug ||
           info.GetProperty("audioStreams").GetInt32()!=0 || info.GetProperty("seconds").GetInt32()!=3600 ||
           Math.Abs(count*den-3600L*num)>den || info.GetProperty("width").GetInt32()*9!=info.GetProperty("height").GetInt32()*16 ||
           !File.Exists(file) || new FileInfo(file).Length!=info.GetProperty("size").GetInt64() || Catalog.Hash(file)!=hash)
            throw new InvalidDataException("Unverified reference for "+slug);
        using var probe=PcProfiles.Media.Start("ffprobe","-v","error","-show_entries",
            "stream=codec_type,width,height,nb_frames,avg_frame_rate,r_frame_rate","-of","json",file);
        using var streams=JsonDocument.Parse(probe.StandardOutput.ReadToEnd());
        probe.WaitForExit();
        var tracks=streams.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        if(tracks.Any(t=>t.GetProperty("codec_type").GetString() is not ("video" or "data")))
            throw new InvalidDataException("Expected a silent video with optional chapter metadata for "+slug);
        var track=tracks.Single(t=>t.GetProperty("codec_type").GetString()=="video");
        bool SameRate(string name)
        {
            var parts=track.GetProperty(name).GetString()!.Split('/');
            return parts.Length==2 && long.Parse(parts[0])*den==long.Parse(parts[1])*num;
        }
        if(probe.ExitCode!=0 || track.GetProperty("codec_type").GetString()!="video" || !SameRate("avg_frame_rate") ||
           !SameRate("r_frame_rate") || int.Parse(track.GetProperty("nb_frames").GetString()!)!=count ||
           track.GetProperty("width").GetInt32()!=info.GetProperty("width").GetInt32() ||
           track.GetProperty("height").GetInt32()!=info.GetProperty("height").GetInt32())
            throw new InvalidDataException("Unexpected video clock for "+slug);
        var name=CultureInfo.GetCultureInfo("pt-BR").TextInfo.ToTitleCase(slug.Replace('-',' '));
        return new Source(slug,name,hash,count,num,den);
    }

    static string[] Slugs(string recipes,string[] filter)
    {
        var items=filter.Length==0?Directory.GetFiles(recipes,"*.json").Select(p=>Path.GetFileNameWithoutExtension(p)).Order().ToArray():filter;
        if(items.Length<1 || items.Any(s=>!Regex.IsMatch(s,@"\A[a-z][a-z0-9-]{0,55}\z")) ||
            items.Distinct().Count()!=items.Length)throw new ArgumentException("Invalid recipe list");
        return items;
    }

    static int[] Neighbours(int at,int count) =>
        Enumerable.Range(Math.Max(0,at-2),Math.Min(at+3,count)-Math.Max(0,at-2)).ToArray();
    static string Still(string cache,Source source,int frame) =>
        Path.Combine(cache,source.Slug,source.Sha256,frame.ToString("D6",CultureInfo.InvariantCulture)+".pgm");
    static Mat Gray(string file)
    {
        var frame=Cv2.ImDecode(File.ReadAllBytes(file),ImreadModes.Grayscale);
        if(frame.Empty()) { frame.Dispose();throw new InvalidDataException("Cannot decode "+file); }
        return frame;
    }
    static Recipe Get(string recipes,Source src)
    {
        var plan=Recipe.Load(recipes,src.Model());
        if(plan.Anchors.Any(a=>a.Source!="pc"||a.Frame>=src.Frames))
            throw new InvalidDataException("Anchor outside local source "+src.Slug);
        return plan;
    }

    static void Samples(string recipes,string hours,string cache,string slug)
    {
        var src=Inspect(hours,slug);
        var plan=Get(recipes,src);
        var frames=plan.Anchors.SelectMany(a=>Neighbours(a.Frame,src.Frames)).Distinct().Order()
            .Where(i=>!File.Exists(Still(cache,src,i))).ToArray();
        if(frames.Length>0)
            PcProfiles.Media.Decode(Video(hours,slug),frames,(i,gray)=>Files.SaveBytes(Still(cache,src,i),gray.ImEncode(".pgm")),CancellationToken.None);
        Files.Save(Path.Combine(cache,slug,"source.json"),src);
        Console.WriteLine($"HELEN_FRAMES {slug} rate={src.Numerator}/{src.Denominator} cues={plan.Anchors.Length} extracted={frames.Length}");
    }

    static Source Known(string cache,string slug)
    {
        var source=Files.Read<Source>(Path.Combine(cache,slug,"source.json"));
        if(source.Slug!=slug||!Regex.IsMatch(source.Sha256,@"\A[0-9a-f]{64}\z"))throw new InvalidDataException(slug);
        return source;
    }

    public static int Run(string[] args)
    {
        Cv2.SetNumThreads(1);
        switch(args)
        {
            case ["samples",var recipes,var hours,var cache,..var subset]:
                foreach(string slug in Slugs(recipes,subset))Samples(recipes,hours,cache,slug);
                return 0;
            case ["build",var recipesDir,var stills,var dest,..var names]:
                return Build(recipesDir,stills,dest,Slugs(recipesDir,names));
            default:return RunScan(args);
        }
    }

}
#endif
