#if HELENUI
using System.Text.Json;
namespace helengine.demake.unreal3.ReferenceWindow;
internal static class VisionTests {
    internal static async Task<int> Run(string scratch,string ffmpegFolder) {
        int count=0;
        void Check(bool valid){if(!valid)throw new InvalidDataException("Vision check "+count);count++;}
        void Reject(Action test){try {test();}catch(InvalidDataException){count++;return;}throw new InvalidDataException("Expected rejection "+count);}
        Program.Require(!Path.Exists(scratch),"Use a fresh test directory");Directory.CreateDirectory(scratch);
        var valid=new WindowVision.Finding("loading","progress","Barra de progresso");
        Check(WindowVision.Verify(valid)==valid);
        Check(WindowVision.Interpret(JsonSerializer.SerializeToElement(valid,Program.Json)).IsMatch);
        Reject(()=>WindowVision.Verify(valid with {View="other"}));
        Reject(()=>WindowVision.Verify(valid with {Overlay="input_log"}));
        Reject(()=>WindowVision.Verify(valid with {Cue=" "}));
        Reject(()=>WindowVision.Verify(valid with {Cue="x\ny"}));
        Reject(()=>WindowVision.Verify(valid with {Cue=new string('a',181)}));
        Reject(()=>WindowVision.Interpret(JsonSerializer.SerializeToElement(new{view="unknown",overlay="none",cue="abc",action="invalid"})));
        Reject(()=>WindowVision.CheckSeconds([0,2,2],3));
        Reject(()=>WindowVision.CheckSeconds([0,3],3));
        Reject(()=>WindowVision.CheckSeconds([-1],2));
        Reject(()=>WindowVision.CheckSeconds([],2));
        Reject(()=>WindowVision.CheckSeconds([2,1],3));
        Reject(()=>WindowVision.ReadPts("pts_time:1",1));
        Reject(()=>WindowVision.ReadPts("[Parsed_showinfo_0 @ n] n: 0 pts: 3 pts_time:2.2",3));
        Check(WindowVision.Key("a","1")!=WindowVision.Key("b","1"));
        Check(WindowVision.Key("a","1")!=WindowVision.Key("a","2"));
        var file=Path.Combine(scratch,"initial-window.mkv");
        var exe=Path.Combine(ffmpegFolder,"ffmpeg.exe");
        Program.Successful(await Program.Run(exe,["-nostdin","-v","error","-threads","1","-filter_threads","1","-f","lavfi","-i","testsrc2=size=320x180:rate=30","-t","2","-c:v","ffv1","-threads","1",file],30));
        var receipt=new {status=2,metadataOnly=false,decodePassed=true,requestedWindowSeconds=2,window=Program.Identity(file)};
        var item=JsonSerializer.SerializeToElement(receipt,Program.Json);
        Check(WindowVision.ReadReceipt(item,scratch,[0,1])==file);
        Reject(()=>WindowVision.ReadReceipt(item,scratch,[2]));
        Reject(()=>WindowVision.ReadReceipt(JsonSerializer.SerializeToElement(receipt with {decodePassed=false},Program.Json),scratch,[0]));
        var start=await WindowVision.Extract(exe,file,Path.Combine(scratch,"start.jpg"),0);
        var mid=await WindowVision.Extract(exe,file,Path.Combine(scratch,"mid.jpg"),1.01m);
        Check(start.PtsSeconds==0 && mid.PtsSeconds==1.033m);
        Check(mid.Sha256.Length==64 && mid.Sha256!=start.Sha256);
        var mid2=await WindowVision.Extract(exe,file,Path.Combine(scratch,"mid2.jpg"),1.01m);
        Check(mid.Sha256==mid2.Sha256);
        using(var output=File.OpenWrite(file))output.WriteByte(255);
        Reject(()=>WindowVision.ReadReceipt(item,scratch,[0]));
        Console.WriteLine($"WINDOW_VISION_TESTS PASS checks={count}");return 0;
    }
}
#endif
