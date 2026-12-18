using System.Globalization;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

// Private review only. Do not put original inputs, application paths or desktop frames into the viewer.
internal static class MenuStudy {
    internal sealed record Request(string Project,string Title,string Receipt,string Report,int From,int Length,int Poster);
    internal sealed record Hit(int Number,double FromFile,double FromName,double At,double Seek,string Label);
    static string Value(JsonElement element,string key)=>element.GetProperty(key).GetString()!;
    internal static Hit[] Hits(CapturePairs.Moment[] values,int start,int count) {
        var result=new List<Hit>();
        foreach(var v in values){
            if(v.FromFile==null || v.FromName==null) continue;
            double position=v.FromFile.Value-start,other=v.FromName.Value-start;
            if(Math.Min(position,other)<0 || Math.Max(position,other)>=count)continue;
            string title=v.Action switch {"pointer button"=>"Clique","accept candidate"=>"Possível confirmação","back candidate"=>"Possível retorno","navigation candidate"=>"Possível navegação","start button"=>"Start",_=>throw new InvalidDataException("Unknown action")};
            result.Add(new(result.Count+1,v.FromFile.Value,v.FromName.Value,position,Math.Max(0,Math.Min(position,other)-1.25),title));
        }
        return result.ToArray();
    }
    internal static bool InFocus(int start,int length,double offset,ClockSpan[] active)=>
        length>0 && start>=0 && start+length<=600 && active.Any(i=>i.ClosedByBoundary && offset+i.StartMs/1000d<=start && offset+i.EndMs/1000d>=start+length);
    internal static void Test() {
        var m=Hits([new(10,"pointer button",4,4.4),new(2000,"pointer button",5.4,5),new(3000,"pointer button",5.7,5.3),
            new(4000,"pointer button",7,7.3)],5,2);
        Program.Require(m.Length==2 && m[0].Seek==0 && m[0].Number==1 && m[1].Number==2,"Moment half-open limits");
        Program.Require(!InFocus(5,20,5.4,[new(0,25000,true)]) && InFocus(6,18,5.4,[new(0,25000,true)]) &&
            !InFocus(6,18,5.4,[new(0,25000,false)]) && !InFocus(6,18,5.4,[new(0,9000,true),new(9200,25000,true)]),"Active interval regression");
        Console.WriteLine("MENU_STUDY_TESTS PASS");
    }
    internal static async Task<int> Run(string config,string template,string kit,string output) {
        Test();
        var reqs=JsonSerializer.Deserialize<Request[]>(File.ReadAllBytes(config),Program.Json)!;
        Program.Require(reqs.Length>0 && !Path.Exists(output) && Path.IsPathFullyQualified(output),"Fresh private review directory required");
        Directory.CreateDirectory(output);
        var films=new List<object>();var checks=new List<object>();
        var ff=Path.Join(kit,"ffmpeg.exe");var fp=Path.Join(kit,"ffprobe.exe");
        foreach(var item in reqs){
            var receipt=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(item.Receipt));
            var result=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(item.Report));
            Program.Require(Program.Hash(item.Receipt)==Value(result,"receiptSha256") && receipt.GetProperty("decodePassed").GetBoolean()&&
                Value(receipt.GetProperty("config"),"sourceKind")=="user-recording" && Value(result,"game")==item.Project,"Unverified reference");
            var source=Path.Join(Path.GetDirectoryName(item.Receipt)!,"initial-window.mkv");
            string digest=Program.Hash(source);
            Program.Require(digest==Value(receipt.GetProperty("window"),"sha256") && digest==Value(result.GetProperty("pics"),"windowSha256"),"Window mismatch");
            var clocks=new[]{"nameClock","fileClock"}.Select(key=>result.GetProperty(key).Deserialize<InputClockResult>(Program.Json)!).ToArray();
            foreach(var clock in clocks)Program.Require(clock.StructurallyValid && clock.GameId==item.Project && clock.Sha256==clocks[0].Sha256 &&
                clock.InputStartOffsetVideoSeconds.HasValue && InFocus(item.From,item.Length,clock.InputStartOffsetVideoSeconds.Value,clock.ActiveIntervals),"Selection outside an active interval");
            var hits=Hits(result.GetProperty("moments").Deserialize<CapturePairs.Moment[]>(Program.Json)!,item.From,item.Length);
            string filename=$"menu-{films.Count+1:00}.mp4",image=$"quadro-{films.Count+1:00}.jpg";
            string target=Path.Join(output,filename);
            var clip=await Program.Run(ff,["-nostdin","-n","-v","error","-xerror","-threads","1","-filter_threads","1","-protocol_whitelist","file","-ss",item.From.ToString(CultureInfo.InvariantCulture),
                "-i",source,"-t",item.Length.ToString(CultureInfo.InvariantCulture),"-map","0:v:0","-map","0:a:0","-map_metadata","-1","-map_chapters","-1",
                "-vf","scale=1280:720:flags=area,format=yuv420p","-c:v","libx264","-threads","1","-preset","veryfast","-crf","17","-fps_mode","passthrough",
                "-c:a","aac","-b:a","160k","-movflags","+faststart",target],600);
            Program.Successful(clip);
            var probe=await Program.Run(fp,["-v","error","-protocol_whitelist","file","-show_streams","-show_format","-of","json",target],45);
            Program.Successful(probe);var media=Program.Parse(probe.StandardOutput);
            Program.Require(media.Tracks.Length==2 && media.Tracks.All(t=>t.DurationSeconds!=null && Math.Abs(t.DurationSeconds.Value-item.Length)<.08m),"Review interval failed");
            var still=await Program.Run(ff,["-nostdin","-n","-v","error","-xerror","-threads","1","-filter_threads","1","-ss",item.Poster.ToString(CultureInfo.InvariantCulture),"-i",target,"-frames:v","1","-q:v","2","-threads","1",Path.Join(output,image)],60);
            Program.Successful(still);
            var verify=await Program.Run(ff,["-nostdin","-v","error","-xerror","-threads","1","-i",target,"-map","0:v:0","-map","0:a:0","-threads","1","-f","null","NUL"],300);
            Program.Successful(verify);
            Program.Require(Program.Hash(source)==digest && File.Exists(Path.Join(output,image)),"Evidence changed");
            films.Add(new{item.Title,item.From,item.Length,filename,image,hits,spread=Math.Abs(clocks[0].InputStartOffsetVideoSeconds!.Value-clocks[1].InputStartOffsetVideoSeconds!.Value)});
            checks.Add(new{item.Project,videoSha256=Program.Hash(target),sourceWindowSha256=digest,alignmentSha256=Program.Hash(item.Report),
                media.Tracks,ffmpegSha256=Program.Hash(ff),ffprobeSha256=Program.Hash(fp),decoded=true});
            Console.WriteLine($"MENU_STUDY {item.Project} from={item.From} length={item.Length} events={hits.Length}");
        }
        var html=template=="default"?ReviewPages.Menus:File.ReadAllText(template);
        Program.Require(html.Split("__PRIVATE__").Length==2 && !html.Contains("https:") && !html.Contains("http:"),"Expected offline template");
        File.WriteAllText(Path.Join(output,"index.html"),html.Replace("__PRIVATE__",JsonSerializer.Serialize(films,Program.Json)));
        Program.WriteNew(Path.Join(output,"provenance.json"),new{privateReference=true,films,checks});
        return 0;
    }
}
