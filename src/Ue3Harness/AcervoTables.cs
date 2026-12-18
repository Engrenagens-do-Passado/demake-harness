#nullable enable

namespace helengine.demake.unreal3.Harness;

/// <summary>Per-target table counters. Retains only the summary of each verified physical source.</summary>
internal sealed class AcervoTables {
    internal sealed record Proof(string Sha256,string Version,string Reader,int ExpandedBytes,
        string ExpandedSha256,int Imports,int Exports,int Textures,int Meshes,int SkeletalMeshes,int Waves);
    readonly Options filters;
    readonly Acervo.Target target;
    public int Examined { get; private set; }
    public int Read { get; private set; }
    public long Exports { get; private set; }
    public long Textures { get; private set; }
    public long Meshes { get; private set; }
    public long SkeletalMeshes { get; private set; }
    public long Waves { get; private set; }
    public int Failures => Examined-Read;
    public Dictionary<string,int> Versions { get; } = new(StringComparer.Ordinal);

    public AcervoTables(Acervo.Target config) {
        target=config;
        var args=new List<string>{"acervo"};
        if(config.OuterLzma is string lzma)args.AddRange(["--lzma",lzma]);
        if(config.OuterLzo is string lzo)args.AddRange(["--lzo",lzo]);
        filters=new Options(args.ToArray(),"--lzma","--lzo");
    }

    public bool Envelope(string file) =>
        target.OuterLzma is string a && Options.Matches(a,file) ||
        target.OuterLzo is string b && Options.Matches(b,file);

    public Proof Verify(string source,string file,ReadOnlySpan<byte> prefix,long length) {
        Examined++;
        var bytes=PackageFiles.Read(Path.Combine(source,file));
        if(bytes.LongLength!=length || !bytes.AsSpan().StartsWith(prefix))
            throw new InvalidDataException("Arquivo alterado após a leitura do prefixo.");
        var raw=Inspect.Package(filters,file,bytes);
        var version=PackageVersion.Read(raw);
        if(!target.ExpectedRevisions.Any(r=>r.Version==version.Version && r.Licensee==version.Licensee && r.ByteOrder==version.ByteOrder))
            throw new InvalidDataException("Revisão fora das declaradas no alvo "+version);
        var reader=PackageLayouts.Default.Require(raw);
        var table=reader.Read(file,PackageTable.Hash(bytes),reader.Expand(raw));
        int Count(string kind)=>table.Exports.Count(r=>r.Kind==kind);
        var proof=new Proof(table.Sha256,version.ToString(),reader.Name,table.ExpandedBytes,table.ExpandedSha256,
            table.Imports.Length,table.Exports.Length,Count("Texture2D"),Count("StaticMesh"),Count("SkeletalMesh"),Count("SoundNodeWave"));
        Read++;Exports+=proof.Exports;Textures+=proof.Textures;Meshes+=proof.Meshes;SkeletalMeshes+=proof.SkeletalMeshes;Waves+=proof.Waves;
        Versions[proof.Version]=Versions.GetValueOrDefault(proof.Version)+1;
        return proof;
    }
}
