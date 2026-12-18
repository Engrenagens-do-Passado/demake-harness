using System.Globalization;
using helengine.demake.unreal3;
namespace helengine.demake.unreal3.Harness;

internal static class SoundQuery {
    internal static int Run(Options options) {
        string root=Path.GetFullPath(options.Need("--raiz"));var files=PackageFiles.List(root,options.Need("--arquivo"));
        int? id=options.Get("--id") is string n&&int.TryParse(n,NumberStyles.None,CultureInfo.InvariantCulture,out int value)&&value>0?value:null;
        if(options.Get("--id")!=null&&id==null||id!=null&&files.Length!=1)throw new ArgumentException("Select one existing package and positive export ID.");
        string decoder=options.Get("--decoder") is string tool?PcmCodec.Resolve(tool):null;
        string decoderSha=decoder==null?null:PackageFiles.Digest(decoder);
        int? outputRate=options.Get("--rate") is string rate?int.Parse(rate,CultureInfo.InvariantCulture):null;
        int? outputChannels=options.Get("--channels") is string channels?int.Parse(channels,CultureInfo.InvariantCulture):null;
        if(decoder==null&&(outputRate!=null||outputChannels!=null))throw new ArgumentException("PCM output settings require explicit --decoder.");
        using var hits=new Results(options,"som");int examined=0;
        foreach(string file in files)try {
            var source=PackageFiles.Read(Path.Combine(root,file));var inner=Inspect.Package(options,file,source);
            var package=new SoundPackage(file,inner);
            string digest=ReferenceEquals(source,inner)?package.Package.Table.Sha256:PackageTable.Hash(source);
            foreach(var item in package.Package.Table.Exports.Where(e=>e.Kind=="SoundNodeWave"&&(!id.HasValue||e.Id==id)&&Options.Matches(options.Get("--nome"),e.Name))){
                examined++;
                try {
                    var wave=package.Read(item.Id);
                    byte[] pcm=decoder==null?[]:PcmCodec.Decode(decoder,wave.Ogg,outputRate??wave.SampleRate,outputChannels??wave.Channels);
                    int actualRate=outputRate??wave.SampleRate,actualChannels=outputChannels??wave.Channels;
                    hits.Hit(new{package=file,packageSha256=digest,version=package.Package.Version.ToString(),item.Id,item.Name,wave.Path,exportSha256=item.Sha256,
                        wave.Channels,wave.SampleRate,wave.SampleDataSize,wave.DeclaredDuration,wave.RawFlags,wave.RawOffset,wave.PcFlags,wave.DeclaredOffset,wave.InlineOffset,wave.TrailingBytes,
                        oggBytes=wave.Ogg.Length,oggSha256=PackageTable.Hash(wave.Ogg.Span),wave.Stream,
                        pcm=decoder==null?null:new{encoding="s16le",rate=actualRate,channels=actualChannels,bytes=pcm.Length,samples=pcm.Length/(2*actualChannels),seconds=pcm.Length/(2d*actualChannels*actualRate),sha256=PackageTable.Hash(pcm),decoder,decoderSha256=decoderSha}},
                        $"{file} #{item.Id} {wave.Path} vorbis {wave.Channels}ch {wave.SampleRate}Hz samples={wave.Stream.Samples} ogg={PackageTable.Hash(wave.Ogg.Span)}"+(decoder==null?"":$" pcm={PackageTable.Hash(pcm)}"));
                }catch(Exception error)when(error is IOException or InvalidDataException or UnauthorizedAccessException){hits.Failed($"{file} #{item.Id}: {error.Message}");}
            }
        }catch(Exception error)when(error is IOException or InvalidDataException or UnauthorizedAccessException){hits.Failed($"{file}: {error.Message}");}
        if(decoder!=null && PackageFiles.Digest(decoder)!=decoderSha)hits.Failed("Decoder changed during sound query.");
        return hits.Complete(examined,root);
    }
}
