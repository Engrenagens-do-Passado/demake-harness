#if HELEN_PROFILES && HELENUI && LONGPLAY
using System.Text.Json;
using OpenCvSharp;
using PcProfiles;
using Files = PcProfiles.Files;
using Profile = PcProfiles.Profile;
using Reader = PcProfiles.Reader;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static partial class HelenHour
{
    sealed record Part(int Start,int End,string[] Signals);
    sealed record Report(Source Source,string ProfileSha256,string ArchiveSha256,int First,int End,int Stride,
                         int Samples,int Visible,int Ambiguous,Part[] Runs);
    static string Review(string dest,string slug)=>Path.Combine(dest,slug,"helenui.json");

    static (Source source, Recipe plan) Validated(string root,string slug)
    {
        Slugs("",[slug]);
        string Evidence(string name)=>Details(root,slug,name);
        var src=Files.Read<Source>(Evidence("source.json"));
        if(slug!=src.Slug)throw new InvalidDataException("Source mismatch");
        var model=src.Model();
        var plan=Files.Read<Recipe>(Evidence("recipe.json")).Validate(model);
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Evidence("validation.json")));
        var result=doc.RootElement;
        if(result.GetProperty("sha256").GetString()!=src.Sha256 ||
            result.GetProperty("profileSha256").GetString()!=Catalog.Hash(Project(root,src)) ||
            result.GetProperty("zipSha256").GetString()!=Catalog.Hash(Archive(root,src)) ||
            result.GetProperty("otherHits").GetInt32()!=0 ||
            result.GetProperty("signals").EnumerateArray().Any(x=>x.GetProperty("self").GetInt32()!=1 || x.GetProperty("near").GetInt32()<1) ||
            plan.Anchors.Any(a=>a.PatchSha256!=Catalog.Hash(Profile.Asset(root,model,a))))
            throw new InvalidDataException("Profile validation failed for "+slug);
        return(src,plan);
    }

    static void Scan(string root,string hours,string dest,string slug,int first,int end,int stride)
    {
        var (src,plan)=Validated(root,slug);
        if(src!=Inspect(hours,slug))throw new InvalidDataException("Wrong reference movie");
        if(end==0)end=src.Frames;
        if(stride<1 || stride>60 || first<0 || first>=end || end>src.Frames)
            throw new ArgumentException("Invalid scan extent");
        var frames=Enumerable.Range(0,(end-first+stride-1)/stride).Select(i=>first+i*stride).ToArray();
        using var refs=new PcProfiles.References();
        var reader=new Reader(root,src.Model(),Reader.Evaluator(),refs);
        var runs=new List<Part>();
        int seen=0,visible=0,ambiguous=0;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        PcProfiles.Media.Decode(Video(hours,slug),frames,(i,image)=>{
            var detection=reader.Read(image,CancellationToken.None);
            var ids=detection.Candidates.Concat(detection.Visible).Order(StringComparer.Ordinal).ToArray();
            if(detection.Any) visible++;
            if(detection.Candidates.Length>1) ambiguous++;
            if(runs.Count>0 && runs[^1].Signals.SequenceEqual(ids))
                runs[^1]=runs[^1] with { End=Math.Min(i+stride,end) };
            else runs.Add(new Part(i,Math.Min(i+stride,end),ids));
            if(++seen%9000==0)
                Console.WriteLine($"HELEN_PROGRESS {slug} {seen}/{frames.Length} elapsed={timer.Elapsed.TotalSeconds:F2}s runs={runs.Count} visible={visible}");
        },CancellationToken.None);
        var report=new Report(src,Catalog.Hash(Project(root,src)),Catalog.Hash(Archive(root,src)),
            first,end,stride,seen,visible,ambiguous,runs.ToArray());
        if(seen!=frames.Length || runs[0].Start!=first || runs[^1].End!=end)
            throw new InvalidDataException("Incomplete video read for "+slug);
        foreach(var a in plan.Anchors.Where(a=>a.Frame>=first && a.Frame<end && (a.Frame-first)%stride==0))
            if(!runs.Any(r=>a.Frame>=r.Start && a.Frame<r.End && r.Signals.Contains(a.Id)))
                throw new InvalidDataException("Lost anchor "+a.Id);
        Files.Save(Review(dest,slug),report);
        Console.WriteLine($"HELEN_SCAN {slug} samples={seen} visible={visible} ambiguous={ambiguous} runs={runs.Count} elapsed={timer.Elapsed.TotalSeconds:F2}s");
    }

    static void Mask(string root,string scans,string slug,int first,int end,int width,string dest)
    {
        var (src,plan)=Validated(root,slug);
        var scan=Files.Read<Report>(Review(scans,slug));
        if(scan.Source!=src || scan.ProfileSha256!=Catalog.Hash(Project(root,src)) ||
           scan.Stride!=1 || first<scan.First || first>=end || end>scan.End)
            throw new InvalidDataException("Mask requires matching full-rate evidence for the whole shot");
        var seen=new HashSet<string>();
        int cursor=scan.First;
        foreach(var run in scan.Runs)
        {
            if(run.Start!=cursor || run.End<=run.Start)throw new InvalidDataException("Broken timeline");
            if(run.Start<end && run.End>first)seen.UnionWith(run.Signals);
            cursor=run.End;
        }
        if(cursor!=scan.End || seen.Except(plan.Anchors.Select(a=>a.Id)).Any())
            throw new InvalidDataException("Inconsistent cue set");
        using var image=MaskImage(slug,plan,seen,width);
        int usable=Cv2.CountNonZero(image);
        if(usable<image.Total()/5)throw new InvalidDataException("Insufficient unobstructed pixels");
        Files.SaveBytes(dest,image.ImEncode(".png"));
        Console.WriteLine($"HELEN_MASK {slug} [{first},{end}) usable={usable}/{image.Total()} cues={string.Join(',',seen.Order())}");
    }

    static Mat MaskImage(string slug,Recipe plan,HashSet<string> seen,int width)
    {
        // Use PcProfiles' standard HUD, prompt and subtitle exclusions.
        // Only in first-person views also exclude detected handheld objects.
        bool held=slug is "meia-vida" or "doom3" or "portao" or "cod2" or "cod4" or "halo-pc" or "halo3"
            or "halo-reach" or "halo3-odst" or "desonrado" or "chuvadebala";
        var exclude=plan.Anchors.Where(a=>seen.Contains(a.Id))
            .Select(a=>held && a.Kind=="pose"?a with {Kind="hud"}:a).ToArray();
        var image=CameraMask.Render(exclude,width);
        if(held)
        {
            int r=(int)Math.Ceiling(width*0.01875);
            Cv2.Rectangle(image,new Rect(width/2-r,image.Height/2-r,2*r,2*r),Scalar.Black,-1);
        }
        return image;
    }

    static int RunScan(string[] args)
    {
        switch(args)
        {
#if HELEN_CAMERA
            case ["guide",var profiles,var folder,var matches,var nominal,var destination]:
                Guide(profiles,folder,matches,double.Parse(nominal,System.Globalization.CultureInfo.InvariantCulture),destination);
                return 0;
            case ["align",var model,var depth,var anchors,var origin,var focal,var output]:
                HourCamera.Align(model,depth,anchors,int.Parse(origin),double.Parse(focal,System.Globalization.CultureInfo.InvariantCulture),output);
                return 0;
            case ["check-geometry"]:
                HourCamera.Test();
                return 0;
            case ["relative",var bundle,var range,var hour,var offset,var lens,var relative]:
                HourCamera.Relative(bundle,range,hour,int.Parse(offset),double.Parse(lens,System.Globalization.CultureInfo.InvariantCulture),relative);
                return 0;
            case ["relative",var trackFile,var depthFile,var gameHour,var firstFrame,var pixels,var audit,"--guide",var guide]:
                HourCamera.Relative(trackFile,depthFile,gameHour,int.Parse(firstFrame),double.Parse(pixels,System.Globalization.CultureInfo.InvariantCulture),audit,guide);
                return 0;
#endif
            case ["scan",var root,var hours,var dest,var slug,var first,var end,var step]:
                Scan(root,hours,dest,slug,int.Parse(first),int.Parse(end),int.Parse(step));
                return 0;
            case ["mask",var compiled,var scans,var game,var from,var to,var width,var file]:
                Mask(compiled,scans,game,int.Parse(from),int.Parse(to),int.Parse(width),file);
                return 0;
            default:throw new ArgumentException("Expected --helen-hour samples, build, scan, mask, guide, align, relative or check-geometry");
        }
    }
}
#endif
