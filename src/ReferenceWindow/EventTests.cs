#if HELENUI
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

internal static class EventTests {
    internal static async Task<int> Run(string work,string tools) {
        int n=0;
        void Ok(bool value){ Program.Require(value,"Review check "+n);n++; }
        void Reject(Action f){try{f();}catch(InvalidDataException){n++;return;}throw new InvalidDataException("Expected review rejection "+n);}
        Program.Require(Path.IsPathFullyQualified(work)&&!Path.Exists(work),"Use an unused test directory");
        Directory.CreateDirectory(work);
        MenuStudy.Hit Hit(int index,double value,double shift=.5)=>new(index,5+value,5+value+shift,value,0,"Clique");
        var film=new EventReview.Film("Synthetic",5,8,"menu-01.mp4",[Hit(1,1),Hit(2,1.5),Hit(3,1.8),Hit(4,3)],.5);
        var first=EventReview.Groups(film);
        Ok(first.Length==2 && first[0].First==1 && first[0].Last==3 && first[1].First==4);
        Ok(Math.Abs(first[0].End-2.3)<.000001);
        Ok(EventReview.Groups(film with{Hits=[Hit(1,1,-.5)]})[0].Start==.5);
        Ok(EventReview.Groups(film with{Spread=0,Hits=[Hit(1,0,0)]})[0].End==0);
        Reject(()=>EventReview.Groups(film with{Hits=[]}));
        Reject(()=>EventReview.Groups(film with{Hits=[Hit(1,2),Hit(2,1.5)]}));
        Reject(()=>EventReview.Groups(film with{Hits=[Hit(1,1),Hit(2,1.1,-.5)]}));
        Reject(()=>EventReview.Groups(film with{Hits=[Hit(1,1),Hit(3,1.3)]}));
        Reject(()=>EventReview.Groups(film with{Hits=[Hit(1,7.5)]}));
        Reject(()=>EventReview.Groups(film with{Hits=[Hit(1,double.NaN)]}));
        Reject(()=>EventReview.Groups(film with{Hits=[Hit(1,1) with{At=1.2}]}));
        Reject(()=>EventReview.Groups(film with{Spread=.4}));
        Reject(()=>EventReview.Groups(film with{Length=601}));
        Ok(!EventReview.Within(1m,1,2) && !EventReview.Within(2m,1,2) && EventReview.Within(1.5m,1,2));
        Ok(EventReview.Choose([0,.2m,.3m],0,.2,true)==null);
        Ok(EventReview.Choose([0,.2m,.3m],0,.3,true)==.2m);
        Ok(EventReview.Choose([0,.2m,.3m],.3,1,false)==null);
        Ok(EventReview.Choose([0,.2m,.3m,.9m],.1,1,false)==.3m);
        using var a=new Image<L8>(2,1);using var b=new Image<L8>(2,1);
        Ok(EventReview.Compare(a,b).ChangedPixels==0);
        b[0,0]=new L8(23);b[1,0]=new L8(24);
        var diff=EventReview.Compare(a,b);
        Ok(diff.ChangedPixels==1 && diff.Threshold==24 && diff.Percent==50 && diff.MeanAbsoluteDifference==23.5);
        using var other=new Image<L8>(1,1);
        Reject(()=>EventReview.Compare(a,other));
        var path=Path.Join(work,film.Filename);var ff=Path.Join(tools,"ffmpeg.exe");
        Program.Successful(await Program.Run(ff,["-nostdin","-n","-v","error","-f","lavfi","-i","testsrc2=size=256x144:rate=25:duration=4",
            "-f","lavfi","-i","sine=frequency=440:duration=4","-c:v","libx264","-threads","1","-pix_fmt","yuv420p","-c:a","aac",path],45));
        var proof=new EventReview.Proof("test",Program.Hash(path),new string('a',64),true);
        var sample=new EventReview.Catalog(true,[film with{Length=4}],[proof]);
        void Save(EventReview.Catalog c)=>File.WriteAllText(Path.Join(work,"provenance.json"),JsonSerializer.Serialize(c,Program.Json));
        void Deny(EventReview.Catalog c){Save(c);Reject(()=>EventReview.Run(work,tools,Path.Join(work,"invalid")).GetAwaiter().GetResult());}
        Deny(sample with{PrivateReference=false});
        Deny(sample with{Checks=[proof with{Decoded=false}]});
        Deny(sample with{Checks=[proof with{VideoSha256=new string('0',64)}]});
        Deny(sample with{Films=[film with{Filename="../menu-01.mp4"}]});
        Deny(sample with{Checks=[]});
        Ok(!Path.Exists(Path.Join(work,"invalid")));
        Save(sample);
        var output=Path.Join(work,"review");
        Ok(await EventReview.Run(work,tools,output)==0);
        var doc=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Join(output,"review.json")));
        Ok(doc.GetProperty("missing").GetInt32()==0 && doc.GetProperty("pageSha256").GetString()==Program.Hash(Path.Join(output,"index.html")));
        var data=doc.GetProperty("reviews")[0].Deserialize<EventReview.Review>(Program.Json)!;
        Ok(data.Pairs.Length==2 && data.Events==4);
        Ok(data.Pairs.All(p=>p.Before!.Pts<(decimal)p.Range.Start && p.After!.Pts>(decimal)p.Range.End && p.Luma!.ChangedPixels>0));
        Ok(data.Pairs[0].After!.Pts<(decimal)data.Pairs[1].Range.Start && data.Pairs[1].Before!.Pts>(decimal)data.Pairs[0].Range.End);
        Ok(data.Pairs.All(p=>Program.Hash(Path.Join(output,p.Before!.File))==p.Before.Sha256 &&
            Program.Hash(Path.Join(output,p.After!.File))==p.After.Sha256));
        Reject(()=>EventReview.Run(work,tools,output).GetAwaiter().GetResult());
        Save(sample with{Films=[film with{Length=4,Hits=[Hit(1,0)]}]});
        Ok(await EventReview.Run(work,tools,Path.Join(work,"partial"))==2);
        var partial=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Join(work,"partial","review.json")));
        Ok(partial.GetProperty("missing").GetInt32()==1 && partial.GetProperty("reviews")[0].GetProperty("pairs")[0].GetProperty("luma").ValueKind==JsonValueKind.Null);
        Save(sample with{Films=[film with{Length=4,Hits=[Hit(1,3.499)]}]});
        Ok(await EventReview.Run(work,tools,Path.Join(work,"last"))==2);
        var end=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Join(work,"last","review.json")));
        Ok(end.GetProperty("reviews")[0].GetProperty("pairs")[0].GetProperty("after").ValueKind==JsonValueKind.Null);
        Console.WriteLine("EVENT_TESTS PASS checks="+n);
        return 0;
    }
}
#endif
