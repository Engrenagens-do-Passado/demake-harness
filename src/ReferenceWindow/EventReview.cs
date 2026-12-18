#if HELENUI
using System.Text.Json;
using System.Text.RegularExpressions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace helengine.demake.unreal3.ReferenceWindow;

// A review interval spans two wall-clock estimates. It is not an observed latency or a causal claim.
internal static class EventReview {
    internal sealed record Film(string Title,int From,int Length,string Filename,MenuStudy.Hit[] Hits,double Spread);
    internal sealed record Proof(string Project,string VideoSha256,string AlignmentSha256,bool Decoded);
    internal sealed record Catalog(bool PrivateReference,Film[] Films,Proof[] Checks);
    internal sealed record Interval(int First,int Last,double Start,double End);
    internal sealed record Sample(string File,string Sha256,decimal Pts,decimal Requested);
    internal sealed record Change(int Width,int Height,int Threshold,int ChangedPixels,double Percent,double MeanAbsoluteDifference);
    internal sealed record Pair(Interval Range,Sample? Before,Sample? After,Change? Luma,double PlayFrom,double StopAt);
    internal sealed record Review(string Project,string Title,int From,int Length,string File,string Sha256,
        string AlignmentSha256,double Spread,int Events,Pair[] Pairs);
    internal static Interval[] Groups(Film film) {
        Program.Require(film.From>=0 && film.Length is >=1 and <=600 && film.From<=600-film.Length &&
            film.Hits.Length is >0 and <=1000 && double.IsFinite(film.Spread) && film.Spread>=0,"Invalid review window");
        var groups=new List<Interval>();
        double previousFile=-1,previousName=-1;
        var delta=film.Hits[0].FromFile-film.Hits[0].FromName;
        for(int i=0;i<film.Hits.Length;i++) {
            var hit=film.Hits[i];
            double file=hit.FromFile-film.From,name=hit.FromName-film.From;
            Program.Require(hit.Number==i+1 && file>=0 && name>=0 && file<film.Length && name<film.Length &&
                file>=previousFile && name>=previousName && Math.Abs(file-hit.At)<.00001 &&
                Math.Abs(Math.Abs(delta)-film.Spread)<.00001 && Math.Abs(file-name-delta)<.00001,"Invalid event time or order");
            previousFile=file;previousName=name;
            double start=Math.Min(file,name),end=Math.Max(file,name);
            if(groups.Count>0 && groups[^1].End>=start)
                groups[^1]=groups[^1] with {Last=i+1,End=end};
            else groups.Add(new(i+1,i+1,start,end));
        }
        return groups.ToArray();
    }
    internal static Change Compare(Image<L8> before,Image<L8> after) {
        Program.Require(before.Width==after.Width && before.Height==after.Height,"Image dimensions changed");
        const int threshold=24;
        long sum=0;int changed=0;
        before.ProcessPixelRows(after,(a,b)=>{
            for(int y=0;y<a.Height;y++){
                var x=a.GetRowSpan(y);var z=b.GetRowSpan(y);
                for(int i=0;i<x.Length;i++) {
                    int value=Math.Abs(x[i].PackedValue-z[i].PackedValue);
                    sum+=value;if(value>=threshold)changed++;
                }
            }
        });
        double total=before.Width*(double)before.Height;
        return new(before.Width,before.Height,threshold,changed,100*changed/total,sum/total);
    }
    internal static bool Within(decimal pts,double lower,double upper)=>pts>(decimal)lower && pts<(decimal)upper;
    static async Task<decimal[]> Timeline(string fp,string clip,int length) {
        var list=new List<decimal>();
        var cmd=await Program.Run(fp,["-v","error","-protocol_whitelist","file","-threads","1","-select_streams","v:0",
            "-show_entries","frame=best_effort_timestamp_time","-of","default=nk=1:nw=1",clip],240,line=>{
            if(string.IsNullOrWhiteSpace(line))return;
            var pts=Program.Number(line);
            Program.Require(pts is >=0 && pts<length+.08m && (list.Count==0 || pts>list[^1]) && list.Count<145000,
                "Missing or out-of-order presentation timestamp");
            list.Add(pts!.Value);
        });
        Program.Successful(cmd);
        Program.Require(list.Count>0 && string.IsNullOrWhiteSpace(cmd.StandardError),"Could not verify frame times");
        return list.ToArray();
    }
    internal static decimal? Choose(decimal[] timeline,double lower,double upper,bool before) {
        // Prefer the requested lead or tail, then the closest decoded sample in the same open interval.
        if(lower>=upper)return null;
        double offset=Math.Min(before ? .25 : .40,(upper-lower)/2);
        decimal goal=(decimal)(before?upper-offset:lower+offset);
        decimal? best=null;
        foreach(var pts in timeline){
            if(pts>=(decimal)upper)break;
            if(Within(pts,lower,upper) && (best==null || Math.Abs(pts-goal)<Math.Abs(best.Value-goal)))best=pts;
        }
        return best;
    }
    static async Task<Sample?> Still(string ff,string path,string output,string file,double lower,double upper,bool before,decimal[] timeline) {
        var target=Choose(timeline,lower,upper,before);
        if(!target.HasValue)return null;
        decimal requested=Math.Max(0m,target.Value-.0001m);
        var jpeg=await WindowVision.Extract(ff,path,Path.Join(output,file),requested,1280);
        Program.Require(Math.Abs(jpeg.PtsSeconds-target.Value)<=.0006m && Within(jpeg.PtsSeconds,lower,upper),
            "The extracted frame does not match the verified timestamp");
        return new(file,jpeg.Sha256,target.Value,requested);
    }
    static string ValidatePath(string source,Film film,Proof proof) {
        Program.Require(Regex.IsMatch(film.Filename,@"\Amenu-[0-9]{2,4}\.mp4\z") &&
            Regex.IsMatch(proof.AlignmentSha256,@"\A[0-9a-f]{64}\z") && proof.Decoded &&
            !string.IsNullOrWhiteSpace(film.Title) && film.Title.Length<=100,"Invalid private clip");
        History.Leaf(proof.Project);
        string path=Path.Join(source,film.Filename);
        Program.Require(Program.Hash(path)==proof.VideoSha256,"Clip does not match its review receipt");
        return path;
    }
    internal static async Task<int> Run(string source,string tools,string output) {
        Program.Require(Path.IsPathFullyQualified(source) && Path.IsPathFullyQualified(output) &&
            !Path.Exists(output),"Use a new private review directory");
        string receipt=Path.Join(source,"provenance.json");
        string receiptDigest=Program.Hash(receipt);
        var input=JsonSerializer.Deserialize<Catalog>(File.ReadAllBytes(receipt),Program.Json)!;
        Program.Require(input.PrivateReference && input.Films.Length is >0 and <=16 &&
            input.Films.Length==input.Checks.Length &&
            input.Checks.Select(x=>x.Project).Distinct(StringComparer.OrdinalIgnoreCase).Count()==input.Checks.Length &&
            input.Films.Select(x=>x.Filename).Distinct(StringComparer.OrdinalIgnoreCase).Count()==input.Films.Length,
            "Expected a private study with one proof per clip");
        string ff=Path.Join(tools,"ffmpeg.exe"),fp=Path.Join(tools,"ffprobe.exe");
        var prepared=input.Films.Select((f,i)=>(Path:ValidatePath(source,f,input.Checks[i]),Intervals:Groups(f))).ToArray();
        Directory.CreateDirectory(output);
        var reviews=new List<Review>();
        int missing=0;
        for(int i=0;i<input.Films.Length;i++){
            var film=input.Films[i];var proof=input.Checks[i];var groups=prepared[i].Intervals;
            var copy=History.Preserve(prepared[i].Path,Path.Join(output,film.Filename),proof.VideoSha256,"private-pc-review");
            var timeline=await Timeline(fp,copy.File,film.Length);
            var pairs=new List<Pair>();
            for(int j=0;j<groups.Length;j++){
                var group=groups[j];string name=FormattableString.Invariant($"event-{i+1:00}-{j+1:000}");
                double left=j==0?0:groups[j-1].End,right=j+1==groups.Length?film.Length:groups[j+1].Start;
                var before=await Still(ff,copy.File,output,name+"-before.jpg",left,group.Start,true,timeline);
                var after=await Still(ff,copy.File,output,name+"-after.jpg",group.End,right,false,timeline);
                Change? change=null;
                if(before!=null && after!=null){
                    using var a=Image.Load<L8>(Path.Join(output,before.File));
                    using var b=Image.Load<L8>(Path.Join(output,after.File));
                    change=Compare(a,b);
                }else missing++;
                pairs.Add(new(group,before,after,change,Math.Max(0,group.Start-1.25),Math.Min(film.Length,group.End+1.25)));
            }
            Program.Require(Program.Hash(copy.File)==proof.VideoSha256,"Media changed during review");
            reviews.Add(new(proof.Project,film.Title,film.From,film.Length,film.Filename,copy.Sha256,
                proof.AlignmentSha256,film.Spread,film.Hits.Length,pairs.ToArray()));
            Console.WriteLine($"EVENT_REVIEW {proof.Project} events={film.Hits.Length} groups={groups.Length} completePairs={pairs.Count(p=>p.Luma!=null)}");
        }
        Program.Require(Program.Hash(receipt)==receiptDigest && EventPage.Html.Split("__REVIEW_DATA__").Length==2,"Receipt or template changed");
        var html=EventPage.Html.Replace("__REVIEW_DATA__",JsonSerializer.Serialize(reviews,Program.Json));
        string page=Path.Join(output,"index.html");
        File.WriteAllText(page,html);
        Program.WriteNew(Path.Join(output,"review.json"),new{privateReference=true,receiptSha256=receiptDigest,ffmpegSha256=Program.Hash(ff),ffprobeSha256=Program.Hash(fp),
            pageSha256=Program.Hash(page),method="Two estimated timestamps per event, overlapping intervals merged. Samples strictly outside adjacent groups. Absolute grayscale difference in decoded JPEG previews. No semantic or latency claim.",missing,reviews});
        return missing==0?0:2;
    }
}
#endif
