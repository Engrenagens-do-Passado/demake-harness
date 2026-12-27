#if HELEN_PROFILES && HELENUI && LONGPLAY
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCvSharp;
using PcProfiles;
using Anchor = PcProfiles.Anchor;
using Files = PcProfiles.Files;
using Profile = PcProfiles.Profile;
using Reader = PcProfiles.Reader;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static partial class HelenHour
{
    // The maximum match of a constant frame occurs at the median grey value.
    // This catches accidental "detections" during black fades and white flashes.
    sealed class Cue(Source source,Anchor anchor,Mat image) : IDisposable
    {
        public readonly Source Source=source;
        public readonly Anchor Original=anchor;
        public readonly Mat Image=image;
        public int Count,Near,Self,Cross;
        public double Contrast,Flat,Other,Best;
        public double Floor=>Math.Max(Original.Threshold,Math.Ceiling((Math.Max(Flat,Other)+.002)*10000)/10000);
        public Anchor Tuned=>Original with {Threshold=Floor};
        public void Calibrate()
        {
            Cv2.MeanStdDev(Image,out _,out Scalar spread);
            Contrast=spread.Val0;
            if(!Image.GetArray<byte>(out var pixels))throw new InvalidDataException("Missing patch pixels");
            Array.Sort(pixels);
            byte median=pixels[pixels.Length/2];
            Flat=1-pixels.Average(x=>(double)Math.Abs(x-median))/255;
        }
        public void Measure(Mat frame,Source src,int index)
        {
            using var slice=new Mat(frame,Original.Bounds);
            double score=1-Cv2.Norm(Image,slice,NormTypes.L1)/(255*Image.Total());
            if(src.Slug!=Source.Slug || Original.Kind=="screen" && Math.Abs(Original.Frame-index)>4 && src.Slug==Source.Slug)
                Other=Math.Max(score,Other);
            else if(Math.Abs(Original.Frame-index)==1)
                Best=Math.Max(score,Best);
        }
        public void Dispose()=>Image.Dispose();
    }
    static string Details(string root,string slug,string name)=>Path.Combine(root,"evidence",slug,name);
    static string Archive(string root,Source src)=>Details(root,src.Slug,src.Model().Id+".helenui.zip");
    static string Project(string root,Source src)=>Profile.PathFor(root,src.Model());

    static void Export(string root,Source src,Cue[] cues)
    {
        var game=src.Model();
        foreach(var c in cues)
            Files.SaveBytes(Profile.Asset(root,game,c.Tuned),c.Image.ImEncode(".png"));
        var plan=new Recipe(src.Slug,cues.Select(c=>c.Tuned with
            { PatchSha256=Catalog.Hash(Profile.Asset(root,game,c.Tuned)) }).ToArray()).Validate(game);
        var profile=JsonSerializer.SerializeToNode(Profile.Document(game,plan),Files.Json)!;
        profile["project"]!["name"]=src.Title+" · Locadora";
        profile["project"]!["description"]="Sinais da primeira hora em 16:9, 1280×720. Somente leitura. A imagem isolada não confirma uma ação.";
        Files.Save(Project(root,src),profile);
        Files.Save(Details(root,src.Slug,"source.json"),src);
        Files.Save(Details(root,src.Slug,"recipe.json"),plan);
        // Same on-disk format as the HelenUI Designer. Only include the images
        // named by this validated recipe. Do not bundle clips, logs or absolute paths.
        using var bytes=new MemoryStream();
        using(var zip=new ZipArchive(bytes,ZipArchiveMode.Create,leaveOpen:true))
        {
            void Add(string name,string file)
            {
                var entry=zip.CreateEntry(name,CompressionLevel.Fastest);
                entry.LastWriteTime=new DateTimeOffset(2000,1,1,0,0,0,TimeSpan.Zero);
                using var to=entry.Open();
                using var from=File.OpenRead(file);
                from.CopyTo(to);
            }
            Add("project.json",Project(root,src));
            foreach(var a in plan.Anchors)Add($"assets/{game.Id}/{a.File}",Profile.Asset(root,game,a));
        }
        Files.SaveBytes(Archive(root,src),bytes.ToArray());
    }

    static int Build(string recipes,string cache,string root,string[] slugs)
    {
        var sources=slugs.Select(s=>Known(cache,s)).ToArray();
        var cues=new List<Cue>();
        try
        {
            foreach(var src in sources)
                foreach(var a in Get(recipes,src).Anchors)
                {
                    using var frame=Gray(Still(cache,src,a.Frame));
                    using var patch=new Mat(frame,a.Bounds);
                    var cue=new Cue(src,a,patch.Clone());
                    cues.Add(cue);
                    cue.Calibrate();
                }
            var byGame=cues.GroupBy(c=>c.Source).ToDictionary(g=>g.Key,g=>g.ToArray());
            foreach(var src in sources)
            {
                var centers=byGame[src].Select(c=>c.Original.Frame).ToHashSet();
                foreach(int i in centers.SelectMany(i=>Neighbours(i,src.Frames)).Distinct().Order())
                {
                    using var frame=Gray(Still(cache,src,i));
                    // Use foreign centers for calibration. Hold back their neighbours for testing.
                    foreach(var cue in centers.Contains(i)?cues.AsEnumerable():byGame[src])
                    {
                        if(src==cue.Source && Math.Abs(i-cue.Original.Frame)>1 &&
                            !(centers.Contains(i) && cue.Original.Kind=="screen" &&
                              byGame[src].Any(c=>c.Original.Kind=="screen" && c.Original.Frame==i)))continue;
                        cue.Measure(frame,src,i);
                    }
                }
            }
            var excluded=cues.Where(c=>c.Contrast<4 || c.Floor>1 || c.Floor>c.Best+1e-10).ToArray();
            foreach(var c in excluded)
                Console.Error.WriteLine($"WEAK {c.Source.Slug}/{c.Original.Id} frame={c.Original.Frame} std={c.Contrast:F2} flat={c.Flat:F4} foreign={c.Other:F4} threshold={c.Floor:F4} best={c.Best:F4}");
            if(excluded.Length>0)throw new InvalidDataException($"{excluded.Length} unreliable references");
            foreach(var src in sources)Export(root,src,byGame[src]);
            using var refs=new PcProfiles.References();
            var evaluator=Reader.Evaluator();
            var readers=sources.ToDictionary(src=>src,src=>new Reader(root,src.Model(),evaluator,refs));
            int checks=0;
            foreach(var src in sources)
            {
                var centers=byGame[src].Select(c=>c.Original.Frame).ToHashSet();
                foreach(int i in centers.SelectMany(i=>Neighbours(i,src.Frames)).Distinct().Order())
                {
                    using var frame=Gray(Still(cache,src,i));
                    Reader.WithFrame(frame,key=>
                    {
                        var hits=readers[src].Read(key,CancellationToken.None);
                        foreach(var c in byGame[src])
                        {
                            int dist=Math.Abs(c.Original.Frame-i);
                            if(dist>2)continue;
                            c.Count++;
                            if(!hits.Has(c.Tuned.Id))continue;
                            if(dist==0)c.Self++;
                            if(dist==1)c.Near++;
                        }
                        // Two frames not used to set thresholds per distinct foreign scene.
                        if(!centers.Contains(i) && (centers.Contains(i-1)||centers.Contains(i+1)))
                            foreach(var other in sources.Where(s=>s!=src))
                            {
                                checks++;
                                var found=readers[other].Read(key,CancellationToken.None);
                                if(found.Any)
                                    foreach(var c in byGame[other].Where(c=>found.Has(c.Tuned.Id)))c.Cross++;
                            }
                        return 0;
                    });
                }
            }
            // Validate constants with the actual HelenUI evaluator, including end values.
            for(int v=0;v<=255;v++)
            {
                using var frame=new Mat(720,1280,MatType.CV_8UC1,Scalar.All(v));
                Reader.WithFrame(frame,key=>{
                    foreach(var src in sources)
                        if(readers[src].Read(key,CancellationToken.None).Any)
                            throw new InvalidDataException($"Unexpected match on uniform {v} for {src.Slug}");
                    return 0;
                });
            }
            foreach(var src in sources)
            {
                var signals=byGame[src];
                Files.Save(Details(root,src.Slug,"validation.json"),new {
                    src.Slug,src.Sha256,profileSha256=Catalog.Hash(Project(root,src)),zipSha256=Catalog.Hash(Archive(root,src)),
                    cohort=slugs,uniform=256,foreignChecks=checks,otherHits=signals.Sum(c=>c.Cross),
                    signals=signals.Select(c=>new {c.Original.Id,c.Original.Frame,c.Original.Kind,c.Original.Rect,c.Contrast,
                        initial=c.Original.Threshold,c.Flat,c.Other,c.Best,c.Tuned.Threshold,c.Count,c.Self,c.Near,c.Cross})
                });
                Console.WriteLine($"HELEN_CHECK {src.Slug} cues={signals.Length} found={signals.Sum(c=>c.Self)} neighbours={signals.Count(c=>c.Near>0)} foreignHits={signals.Sum(c=>c.Cross)}");
            }
            foreach(var c in cues.Where(c=>c.Self!=1 || c.Near==0 || c.Cross>0))
                Console.Error.WriteLine($"CHECK {c.Source.Slug}/{c.Original.Id} self={c.Self} near={c.Near} cross={c.Cross}");
            if(cues.Any(c=>c.Self!=1 || c.Near==0 || c.Cross>0))
                throw new InvalidDataException("Recognition checks failed");
            Console.WriteLine($"HELEN_OK profiles={sources.Length} anchors={cues.Count} unseenForeignFrames={checks}");
            return 0;
        }
        finally{foreach(var c in cues)c.Dispose();}
    }
}
#endif
