namespace helengine.demake.unreal3.ReferenceWindow;
internal static class FrameAnchorTests {
    internal static async Task<int> RunMedia(string ffmpeg,string ffprobe,string freshFolder) {
        if(Directory.Exists(freshFolder))throw new InvalidDataException("Use a fresh leased fixture directory.");Directory.CreateDirectory(freshFolder);
        string source=Path.Combine(freshFolder,"synthetic.mkv"),shifted=Path.Combine(freshFolder,"shifted.mkv");
        async Task Run(string[] args){var info=new System.Diagnostics.ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};foreach(var a in args)info.ArgumentList.Add(a);using var p=System.Diagnostics.Process.Start(info)!;var error=await p.StandardError.ReadToEndAsync();await p.WaitForExitAsync();if(p.ExitCode!=0)throw new InvalidDataException(error);}
        string raw=Path.Combine(freshFolder,"synthetic-gray.raw");var pixels=new byte[96*54*20];new Random(3417).NextBytes(pixels);File.WriteAllBytes(raw,pixels);
        await Run(["-nostdin","-n","-v","error","-threads","1","-filter_threads","1","-protocol_whitelist","file","-f","rawvideo","-pixel_format","gray","-video_size","96x54","-framerate","4","-i",raw,"-c:v","ffv1","-threads","1",source]);
        await Run(["-nostdin","-n","-v","error","-threads","1","-protocol_whitelist","file","-copyts","-itsoffset","2.5","-i",source,"-c","copy",shifted]);
        var report=await FrameAnchors.Measure(ffmpeg,ffprobe,shifted,[source,Path.Combine(freshFolder,"absent.mkv"),source]);
        int checks=0;void Check(bool ok,string name){checks++;if(!ok)throw new InvalidDataException("Frame media regression: "+name);}
        Check(report.Sources.Length==3,"one row per source");
        Check(report.Sources[0].Status=="Correspondence","decoded positive mathematical correspondence");
        Check(report.Sources[0].StrongestCandidate?.Correlation>.999&&report.Sources[0].StrongestCandidate?.MeanAbsoluteError==0,"decode planes agree exactly");
        Check(Math.Abs((report.WindowFirstDecodedSeconds??-100)-2.5)<.001,"nonzero video timestamp retained");
        Check(report.Sources[0].Starts.Any(x=>Math.Abs(x.SourceZeroInWindowSeconds-2.5)<=.251),"offset includes window origin");
        Check(report.Sources[1].Status=="Error"&&report.Sources[2].Status=="Correspondence","errors preserved and later source survives");
        return checks;
    }
    internal static int Run() {
        int checks=0;void Check(bool value,string name){checks++;if(!value)throw new InvalidDataException("Frame anchor regression: "+name);}
        var o=new FrameAnchorOptions(Width:16,Height:16);var random=new Random(731);
        byte[] Image(){var b=new byte[256];random.NextBytes(b);return b;}
        byte[][] source=Enumerable.Range(0,8).Select(_=>Image()).ToArray();var window=Enumerable.Range(0,32).Select(_=>new byte[256]).ToArray();
        for(int i=0;i<source.Length;i++)window[8+i]=source[i];
        var result=FrameAnchors.Match(window,source,10,2,o);
        Check(result.Status=="Correspondence"&&result.Starts.Length==1,"one dynamic start");
        Check(Math.Abs(result.Starts[0].SourceZeroInWindowSeconds-10)<.001,"nonzero origins preserved");
        Check(result.Intervals[0].FirstMatchedSampleSeconds==12,"matched interval includes window origin");
        for(int i=0;i<source.Length;i++)window[20+i]=source[i];
        Check(FrameAnchors.Match(window,source,0,0,o).Status=="Ambiguous","repetition ambiguous");
        Check(FrameAnchors.Match(window,[new byte[256]],0,0,o).Status=="Insufficient","uniform black not an anchor");
        var still=Image();var stills=Enumerable.Range(0,8).Select(_=>still).ToArray();var stillWindow=Enumerable.Range(0,20).Select(_=>still).ToArray();
        result=FrameAnchors.Match(stillWindow,stills,0,0,o);Check(result.Status=="Ambiguous"&&result.Starts.Length==0,"static logo not a unique start");
        Check(FrameAnchors.Match(window,[Image(),Image()],0,0,o).Status=="NoMatch","unrelated images rejected");
        var score=FrameAnchors.Score(source[0],source[0]);Check(Math.Abs(score.Correlation-1)<1e-10&&score.Error==0,"exact image score");
        return checks;
    }
}
