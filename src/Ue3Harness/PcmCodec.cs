using System.Diagnostics;
namespace helengine.demake.unreal3.Harness;

/// <summary>Explicit host adapter to an already installed decoder. The package library never starts a process.</summary>
internal static class PcmCodec {
    internal static string Resolve(string executable) {
        if(Path.IsPathFullyQualified(executable))return File.Exists(executable)?executable:throw new FileNotFoundException("Decoder missing.",executable);
        if(executable is not ("ffmpeg" or "ffmpeg.exe"))throw new ArgumentException("Specify ffmpeg or its full path.");
        foreach(string directory in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator))
            if(Path.IsPathFullyQualified(directory))
            foreach(string suffix in OperatingSystem.IsWindows()?new[]{"",".exe"}:new[]{""}){
                string path=Path.Combine(directory,executable+suffix);if(File.Exists(path))return Path.GetFullPath(path);
            }
        throw new FileNotFoundException("Installed decoder not found: "+executable);
    }
    internal static byte[] Decode(string executable,ReadOnlyMemory<byte> ogg,int rate,int channels) {
        if(rate is <8000 or >384000||channels is <1 or >8)throw new InvalidDataException("Invalid PCM output shape.");
        var start=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in new[]{"-nostdin","-v","error","-threads","1","-filter_threads","1","-protocol_whitelist","pipe","-f","ogg","-i","pipe:0","-vn","-af","anull","-ac",channels.ToString(System.Globalization.CultureInfo.InvariantCulture),"-ar",rate.ToString(System.Globalization.CultureInfo.InvariantCulture),"-f","s16le","pipe:1"})start.ArgumentList.Add(arg);
        using var child=Process.Start(start)??throw new InvalidOperationException("Cannot start decoder.");
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var write=Task.Run(async()=>{try{await child.StandardInput.BaseStream.WriteAsync(ogg,deadline.Token);}finally{child.StandardInput.Close();}});
        var errors=child.StandardError.ReadToEndAsync();
        try {
            using var memory=new MemoryStream();var buffer=new byte[8192];
            while(true){int n=child.StandardOutput.BaseStream.ReadAsync(buffer,deadline.Token).AsTask().GetAwaiter().GetResult();if(n==0)break;if(memory.Length+n>128<<20)throw new InvalidDataException("Decoded PCM exceeds 128 MiB.");memory.Write(buffer,0,n);}
            write.GetAwaiter().GetResult();child.WaitForExitAsync(deadline.Token).GetAwaiter().GetResult();
            string error=errors.GetAwaiter().GetResult();
            if(child.ExitCode!=0||!string.IsNullOrWhiteSpace(error)||memory.Length==0||memory.Length%(2*channels)!=0)throw new InvalidDataException("PCM decoder failed: "+error);
            return memory.ToArray();
        }catch{if(!child.HasExited)child.Kill(true);child.WaitForExit();try{write.GetAwaiter().GetResult();}catch{}throw;}
    }
}
