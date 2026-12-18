namespace helengine.demake.unreal3.ReferenceWindow;

internal static class AudioAnchorTests {
    internal static async Task<int> RunMedia(string ffmpeg,string ffprobe,string freshFolder) {
        if(Directory.Exists(freshFolder))throw new InvalidDataException("Use fresh leased fixture directory.");Directory.CreateDirectory(freshFolder);
        string wav=Path.Combine(freshFolder,"silent.wav"),invalid=Path.Combine(freshFolder,"invalid.mkv"),noaudio=Path.Combine(freshFolder,"noaudio.mkv");
        using(var writer=new BinaryWriter(File.Create(wav))){int size=2000*2*10;writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+size);writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(2000);writer.Write(4000);writer.Write((short)2);writer.Write((short)16);writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));writer.Write(size);writer.Write(new byte[size]);}
        File.WriteAllText(invalid,"synthetic invalid media");
        var pi=new System.Diagnostics.ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
        foreach(var a in new[]{"-nostdin","-n","-v","error","-threads","1","-filter_threads","1","-protocol_whitelist","file","-f","lavfi","-i","color=black:s=16x16:r=1","-t","1","-c:v","ffv1","-threads","1",noaudio})pi.ArgumentList.Add(a);
        using(var p=System.Diagnostics.Process.Start(pi)!){string error=await p.StandardError.ReadToEndAsync();await p.WaitForExitAsync();if(p.ExitCode!=0)throw new InvalidDataException(error);}
        var paths=new[]{noaudio,wav,invalid,Path.Combine(freshFolder,"absent.mkv"),wav};
        var report=await AudioAnchors.Measure(ffmpeg,ffprobe,wav,paths,new AudioAnchorOptions(MaximumDecodeSeconds:20));
        int checks=0;void Check(bool ok,string name){checks++;if(!ok)throw new InvalidDataException("Audio media regression: "+name);}
        Check(report.Sources.Length==paths.Length,"one record per input including duplicate");
        Check(report.Sources.Select(x=>x.File).SequenceEqual(paths),"input order preserved");
        Check(report.Sources[0].Status==AudioAnchorStatus.NoAudio,"video without audio diagnosed");
        Check(report.Sources[1].Status==AudioAnchorStatus.Insufficient,"silent audio insufficient");
        Check(report.Sources[2].Status==AudioAnchorStatus.Error&&report.Sources[2].Diagnostic!=null,"decode error preserved");
        Check(report.Sources[3].Status==AudioAnchorStatus.Error,"missing path reported per source");
        Check(report.Sources[4].Status==AudioAnchorStatus.Insufficient,"later files survive prior errors");
        Check(report.Sources[1].FirstDecodedSeconds==0,"first audio timestamp retained");
        string shifted=Path.Combine(freshFolder,"shifted.mka");
        pi=new System.Diagnostics.ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
        foreach(var a in new[]{"-nostdin","-n","-v","error","-protocol_whitelist","file","-threads","1","-filter_threads","1","-copyts","-itsoffset","2.5","-i",wav,"-c:a","pcm_s16le","-threads","1",shifted})pi.ArgumentList.Add(a);
        using(var p=System.Diagnostics.Process.Start(pi)!){string error=await p.StandardError.ReadToEndAsync();await p.WaitForExitAsync();if(p.ExitCode!=0)throw new InvalidDataException(error);}
        report=await AudioAnchors.Measure(ffmpeg,ffprobe,shifted,[shifted],new AudioAnchorOptions(MaximumDecodeSeconds:20));
        Check(Math.Abs((report.WindowFirstDecodedSeconds??-100)-2.5)<.001,"nonzero container timestamp retained for reference");
        Check(Math.Abs((report.Sources[0].FirstDecodedSeconds??-100)-2.5)<.001,"nonzero container timestamp retained for source");
        return checks;
    }
    internal static int Run() {
        int checks=0;void Check(bool ok,string name){checks++;if(!ok)throw new InvalidDataException("Audio anchor regression: "+name);}
        var o=new AudioAnchorOptions(MaximumDecodeSeconds:120);int rate=o.SampleRate;var random=new Random(3127);
        var source=new float[30*rate];
        for(int i=0;i<source.Length;i++){double t=i/(double)rate;double envelope=.15+.5*Math.Pow(.5+.5*Math.Sin(t*1.23+Math.Sin(t*.4)*2),2);source[i]=(float)((random.NextDouble()*2-1)*envelope);}
        var track=new float[80*rate];for(int i=0;i<track.Length;i++)track[i]=(float)((random.NextDouble()*2-1)*.002);
        for(int i=0;i<source.Length;i++)track[5*rate+i]+=.8f*source[i];
        var match=AudioAnchors.Match(track,source,10,2.5,o);
        Check(match.Status==AudioAnchorStatus.Correlated,"unique multianchor match");
        Check(match.Hypotheses.Length==1&&match.Hypotheses[0].Points.Length>=3,"multiple separated points");
        Check(Math.Abs(match.Hypotheses[0].SourceZeroInWindowSeconds-12.5)<.003,"stream timestamp origins preserved");
        Check(match.Hypotheses[0].UncertaintySeconds>0&&match.Hypotheses[0].UncertaintySeconds<.01,"quantified precision");
        for(int i=0;i<source.Length;i++)track[45*rate+i]+=.8f*source[i];
        match=AudioAnchors.Match(track,source,0,0,o);
        Check(match.Status==AudioAnchorStatus.Ambiguous&&match.Hypotheses.Length>=2,"repeated content remains ambiguous");
        match=AudioAnchors.Match(new float[80*rate],source,0,0,o);Check(match.Status==AudioAnchorStatus.NoMatch,"silent reference no match");
        match=AudioAnchors.Match(track,new float[30*rate],0,0,o);Check(match.Status==AudioAnchorStatus.Insufficient,"silent source insufficient evidence");
        match=AudioAnchors.Match(track,new float[rate],0,0,o);Check(match.Status==AudioAnchorStatus.Insufficient,"short source insufficient");
        var invalid=(float[])source.Clone();invalid[100]=float.NaN;Check(AudioAnchors.Match(track,invalid,0,0,o).Status==AudioAnchorStatus.Error,"nonfinite samples rejected");
        var unrelated=new float[30*rate];for(int i=0;i<unrelated.Length;i++)unrelated[i]=(float)(random.NextDouble()*2-1);
        Check(AudioAnchors.Match(track,unrelated,0,0,o).Status==AudioAnchorStatus.NoMatch,"unrelated waveform rejected");
        bool budget=false;try{AudioAnchors.Match(track,source,0,0,o with{MaximumDecodeSeconds=3600,SampleRate=12000,MaximumManagedMemoryMiB=32});}catch(ArgumentException){budget=true;}
        Check(budget,"memory budget checked before work");
        return checks;
    }
}
