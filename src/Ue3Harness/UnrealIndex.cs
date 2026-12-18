using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;

namespace helengine.demake.unreal3.Harness;

/// <summary>A deterministic metadata index. Individual package bodies never go into the shards.</summary>
public static class UnrealIndex {
    public sealed record Source(string File, string Sha256, long Bytes);
    public sealed record Symbol(int Id, string Name, string Path, int Offset, int Bytes, string Sha256);
    public sealed record Section(int Package, string Class, Symbol[] Symbols);
    public sealed record Shard(string Key, string Sha256, long Entries);
    public sealed record Index(int Version, string SourceSha256, string ManifestSha256, Source[] Packages,
        Dictionary<string,long> Classes, Shard[] Files);
    static readonly UTF8Encoding Strict = new(false, true);


    static readonly JsonSerializerOptions Json = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    static void Write(string path, byte[] value) {
        using var stream = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        stream.Write(value);
    }

    public static string Fingerprint(IEnumerable<Source> sources) {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var item in sources) hash.AppendData(Strict.GetBytes(item.Sha256 + "  " + item.File + "\n"));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static string Key(string kind) => PackageTable.Hash(Strict.GetBytes(kind.ToUpperInvariant()))[..2];
    static string FileOf(string root, string key) {
        if (key == null || key.Length != 2 || !key.All(char.IsAsciiHexDigit)) throw new InvalidDataException("Partição inválida.");
        return Path.Combine(root, key + ".jsonl");
    }


    /// <summary>Index packages directly in a standalone project using only the managed readers.</summary>
    public static int Direct(Options options) {
        var root = Path.GetFullPath(options.Need("--raiz"));
        var output = Path.GetFullPath(options.Need("--destino"));
        string relative = Path.GetRelativePath(root,output);
        if (!Path.IsPathRooted(relative) && relative.Split(Path.DirectorySeparatorChar)[0] != "..")
            throw new ArgumentException("O índice deve ficar fora da origem.");
        var mask = options.Get("--arquivo");
        var lzma = options.Get("--lzma");
        var lzo = options.Get("--lzo");
        var files = PackageFiles.List(root,mask);
        if (files.Length == 0) throw new InvalidDataException("Nenhum arquivo selecionado.");
        var sources = files.Select(file => {
            string path = Path.Combine(root,file);
            return new Source(file,PackageFiles.Digest(path),new FileInfo(path).Length);
        }).ToArray();
        var fingerprint = Fingerprint(sources);
        var configuration = PackageTable.Hash(lzo==null?
            JsonSerializer.SerializeToUtf8Bytes(new {version=1,mask,lzma,fingerprint},Json):
            JsonSerializer.SerializeToUtf8Bytes(new {version=2,mask,lzma,lzo,fingerprint},Json));
        return Build(output,sources,fingerprint,configuration,i => {
            var item = sources[i];
            var bytes = PackageFiles.Read(Path.Combine(root,item.File));
            var hash = PackageTable.Hash(bytes);
            if (hash != item.Sha256 || bytes.Length != item.Bytes) throw new InvalidDataException("Origem alterada durante a leitura.");
            var inner = Inspect.Package(options,item.File,bytes);
            var reader = PackageLayouts.Default.Require(inner);
            return reader.Read(item.File,hash,reader.Expand(inner));
        },() => {
            if (!files.SequenceEqual(PackageFiles.List(root,mask))) throw new InvalidDataException("Lista de pacotes alterada.");
        });
    }

    static void ValidateSources(Source[] sources, string fingerprint) {
        if (sources == null || sources.Length == 0 ||
            sources.Any(s=>s == null || !PackageFiles.IsRelative(s.File) || s.Bytes < 0 ||
                s.Sha256?.Length != 64 || !s.Sha256.All(char.IsAsciiHexDigit)) ||
            !sources.Select(s=>s.File).SequenceEqual(sources.Select(s=>s.File).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)) ||
            Fingerprint(sources) != fingerprint)
            throw new InvalidDataException("Lista de pacotes inválida ou alterada.");
    }

    /// <summary>Accept prevalidated tables from a host application's catalog, using exactly the same query surface.</summary>
    public static int Build(string output, Source[] sources, string fingerprint, string digest,
        Func<int, PackageTable> read, Action validate, long? expectedExports = null) {
        ValidateSources(sources,fingerprint);
        if (Path.Exists(output)) {
            var current = Load(output);
            if (current.ManifestSha256 != digest || current.SourceSha256 != fingerprint)
                throw new InvalidDataException("A origem mudou. Use outro diretório de índice.");
            if (!current.Packages.SequenceEqual(sources) || expectedExports.HasValue && current.Files.Sum(f=>f.Entries)!=expectedExports.Value)
                throw new InvalidDataException("Índice divergente do catálogo.");
            foreach (var shard in current.Files) Verify(output, shard);
            validate();
            Console.WriteLine($"BUSCA_INDICE reutilizado=sim pacotes={current.Packages.Length} objetos={current.Files.Sum(f=>f.Entries)} sha256={current.SourceSha256}");
            return 0;
        }
        var totals = new SortedDictionary<string,long>(StringComparer.Ordinal);
        var classes = new Dictionary<string,long>(StringComparer.Ordinal);
        var streams = new Dictionary<string,FileStream>(StringComparer.Ordinal);
        Directory.CreateDirectory(output);
        try {
            for (int i = 0; i < sources.Length; i++) {
                PackageTable table;
                try { table = read(i); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or DecoderFallbackException) {
                    throw new InvalidDataException(sources[i].File + " " + ex.Message,ex);
                }
                if (table.File != sources[i].File || table.Sha256 != sources[i].Sha256)
                    throw new InvalidDataException("Tabela trocada " + sources[i].File);
                foreach (var group in table.Exports.GroupBy(e => e.Kind, StringComparer.Ordinal)) {
                    if (string.IsNullOrWhiteSpace(group.Key)) throw new InvalidDataException("Classe ausente em " + table.File);
                    string key = Key(group.Key);
                    if (!streams.TryGetValue(key, out var stream)) {
                        stream = new FileStream(FileOf(output,key), FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536);
                        streams.Add(key,stream);
                    }
                    var symbols = group.Select(e => new Symbol(e.Id,e.Name,table.ObjectPath(e.Id),e.Offset,e.Bytes,e.Sha256)).ToArray();
                    var section = new Section(i,group.Key,symbols);
                    stream.Write(JsonSerializer.SerializeToUtf8Bytes(section,Json));
                    stream.WriteByte(10);
                    totals[key] = totals.GetValueOrDefault(key) + symbols.Length;
                    classes[group.Key] = classes.GetValueOrDefault(group.Key) + symbols.Length;
                }
            }
        } finally {
            foreach (var stream in streams.Values) stream.Dispose();
        }
        var files = totals.Select(p => new Shard(p.Key,PackageFiles.Digest(FileOf(output,p.Key)),p.Value)).ToArray();
        var result = new Index(1,fingerprint,digest,sources,classes,files);
        if (expectedExports.HasValue && files.Sum(f => f.Entries) != expectedExports.Value)
            throw new InvalidDataException("Índice incompleto.");
        validate();
        var json = JsonSerializer.SerializeToUtf8Bytes(result,Json);
        Write(Path.Combine(output,"index.json"),json);
        Write(Path.Combine(output,"index.sha256"),Strict.GetBytes(PackageTable.Hash(json)));
        Console.WriteLine($"BUSCA_INDICE reutilizado=não pacotes={sources.Length} objetos={files.Sum(f => f.Entries)} classes={classes.Count} sha256={result.SourceSha256}");
        return 0;
    }

    static void Verify(string folder, Shard shard) {
        if (PackageFiles.Digest(FileOf(folder,shard.Key)) != shard.Sha256)
            throw new InvalidDataException("Índice alterado ou incompleto na partição " + shard.Key);
    }

    static Index Load(string folder) {
        byte[] bytes = File.ReadAllBytes(Path.Combine(folder,"index.json"));
        if (PackageTable.Hash(bytes) != File.ReadAllText(Path.Combine(folder,"index.sha256"),Strict))
            throw new InvalidDataException("Manifesto do índice foi alterado.");
        var index = JsonSerializer.Deserialize<Index>(bytes,Json);
        if (index?.Version != 1 || index.Packages.Length == 0 || index.Files.Sum(s => s.Entries) != index.Classes.Values.Sum() ||
            index.Files.Select(f => f.Key).Distinct(StringComparer.Ordinal).Count() != index.Files.Length ||
            index.Packages.Any(p => p.File.Contains('\\') || Path.IsPathRooted(p.File) || p.File.Split('/').Any(s=>s is "" or "." or ".." || s.Contains(':'))))
            throw new InvalidDataException("Formato de índice incompatível ou incompleto.");
        ValidateSources(index.Packages,index.SourceSha256);
        return index;
    }

    /// <summary>Compare two independently produced inventories down to each verified metadata shard.</summary>
    public static int Compare(Options options) {
        string left = Path.GetFullPath(options.Need("--indice"));
        string right = Path.GetFullPath(options.Need("--outro"));
        var a = Load(left);
        var b = Load(right);
        foreach (var shard in a.Files) Verify(left,shard);
        foreach (var shard in b.Files) Verify(right,shard);
        using var hits = new Results(options,"comparar");
        if (a.SourceSha256 != b.SourceSha256 || !a.Packages.SequenceEqual(b.Packages))
            hits.Failed("As fontes são diferentes.");
        if (!a.Classes.OrderBy(p=>p.Key,StringComparer.Ordinal).SequenceEqual(b.Classes.OrderBy(p=>p.Key,StringComparer.Ordinal)))
            hits.Failed("Totais por classe diferentes.");
        var byKey = b.Files.ToDictionary(f=>f.Key,StringComparer.Ordinal);
        foreach (var item in a.Files) {
            if (byKey.Remove(item.Key,out var other) && other == item)
                hits.Hit(item,$"partição={item.Key} registros={item.Entries} sha256={item.Sha256}");
            else hits.Failed("Partição ausente ou diferente " + item.Key);
        }
        foreach (string key in byKey.Keys) hits.Failed("Partição adicional " + key);
        Console.WriteLine($"UE3_COMPARACAO pacotes={a.Packages.Length} classes={a.Classes.Count} registros={a.Files.Sum(f=>f.Entries)}");
        return hits.Complete(a.Files.Length + byKey.Count,a.SourceSha256 + "/" + b.SourceSha256);
    }

    /// <summary>List counts without opening every object body or printing thousands of rows by default.</summary>
    public static int Classes(Options options) {
        var index = Load(Path.GetFullPath(options.Need("--indice")));
        using var hits = new Results(options,"classes");
        foreach (var entry in index.Classes.OrderByDescending(c=>c.Value).ThenBy(c=>c.Key,StringComparer.Ordinal)) {
            if (Options.Matches(options.Get("--classe"),entry.Key))
                hits.Hit(new { @class=entry.Key, exports=entry.Value },$"{entry.Key} {entry.Value}");
        }
        return hits.Complete(index.Classes.Count,"manifesto/" + index.SourceSha256);
    }

    public static int Query(Options options) {
        string folder = Path.GetFullPath(options.Need("--indice"));
        var index = Load(folder);
        string type = options.Get("--classe"), name = options.Get("--nome"), package = options.Get("--pacote"), hash = options.Get("--sha256");
        string idText = options.Get("--id"), sourceRoot = options.Get("--raiz"), pathPattern = options.Get("--caminho");
        int id = 0;
        if (type == null && name == null && package == null && hash == null && idText == null && pathPattern == null)
            throw new ArgumentException("Escolha classe, nome, pacote, id ou hash da exportação.");
        if (idText != null && (!int.TryParse(idText,NumberStyles.None,CultureInfo.InvariantCulture,out id) || id < 1))
            throw new ArgumentException("O id de exportação precisa ser inteiro positivo.");
        if (hash != null && (hash.Length is < 8 or > 64 || !hash.All(char.IsAsciiHexDigit)))
            throw new ArgumentException("Informe pelo menos 8 dígitos hexadecimais do SHA-256.");
        var sources = new HashSet<int>();
        for (int i = 0; i < index.Packages.Length; i++) {
            var item = index.Packages[i];
            if (!Options.Matches(package,item.File)) continue;
            if (sourceRoot != null) {
                var path = Path.Combine(sourceRoot,item.File);
                if (new FileInfo(path).Length != item.Bytes || PackageFiles.Digest(path) != item.Sha256)
                    throw new InvalidDataException("Pacote original alterado: " + item.File);
            }
            sources.Add(i);
        }
        using var hits = new Results(options,"unreal");
        foreach (var (item,kind,row) in Select(folder,index,sources,type,name,pathPattern,id,hash)) {
            hits.Hit(new { package=item.File, packageSha256=item.Sha256, @class=kind, row.Id, row.Name,
                row.Path, expandedOffset=row.Offset, row.Bytes, row.Sha256 },
                $"{item.File}#{row.Id} {kind} {row.Path} bytes={row.Bytes} sha256={row.Sha256}");
        }
        string proof = sourceRoot == null ? "índice-validado" : "índice-e-pacotes-validados";
        return hits.Complete(sources.Count, proof + "/" + index.SourceSha256);
    }

    internal static Dictionary<Source,Symbol[]> Textures(string folder,string mask,string name,int id) {
        var index=Load(folder);
        var sources=Enumerable.Range(0,index.Packages.Length).Where(i=>Options.Matches(mask,index.Packages[i].File)).ToHashSet();
        if (id>0 && sources.Count!=1) throw new ArgumentException("Select one indexed package when filtering by export ID.");
        return Select(folder,index,sources,"Texture2D",name,null,id,null).GroupBy(m=>m.Package)
            .ToDictionary(g=>g.Key,g=>g.Select(m=>m.Row).ToArray());
    }

    static IEnumerable<(Source Package,string Kind,Symbol Row)> Select(string folder,Index index,HashSet<int> sources,
        string type,string name,string pathPattern,int id,string hash) {
        var keys=index.Classes.Keys.Where(c=>Options.Matches(type,c)).Select(Key).ToHashSet(StringComparer.Ordinal);
        var parts=index.Files.Where(f=>keys.Contains(f.Key)).ToArray();
        if (parts.Length!=keys.Count) throw new InvalidDataException("Partições ausentes.");
        foreach (var part in parts) Verify(folder,part);
        foreach (var part in parts) {
            long count = 0;
            foreach (string line in File.ReadLines(FileOf(folder,part.Key),Strict)) {
                var section = JsonSerializer.Deserialize<Section>(line,Json);
                if (section == null || Key(section.Class) != part.Key || (uint)section.Package >= index.Packages.Length)
                    throw new InvalidDataException("Entrada de índice inválida.");
                count += section.Symbols.Length;
                if (!Options.Matches(type,section.Class) || !sources.Contains(section.Package)) continue;
                var item = index.Packages[section.Package];
                foreach (var row in section.Symbols) {
                    if (id > 0 && row.Id != id || hash != null && !row.Sha256.StartsWith(hash,StringComparison.OrdinalIgnoreCase) ||
                        !Options.Matches(name,row.Name) || !Options.Matches(pathPattern,row.Path)) continue;
                    yield return (item,section.Class,row);
                }
            }
            if (count != part.Entries) throw new InvalidDataException("Partição truncada " + part.Key);
        }
    }
}
