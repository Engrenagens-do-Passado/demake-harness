#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace helengine.demake.unreal3.Harness;

/// <summary>Optional table pass uses the same source list and UE3 layouts. Neither mode claims decoded objects.</summary>
internal static class Acervo {
    internal sealed record Revision(ushort Version,ushort Licensee,string ByteOrder);
    internal sealed record Target(string Id,string Name,string? RelativeRoot,uint? AppId,string[] ExpectedExtensions,Revision[] ExpectedRevisions,string[] BulkExtensions,string? OuterLzma=null,string? OuterLzo=null);
    internal sealed record Configuration(int Version,Target[] Targets);
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){WriteIndented=true};
    static string Hash(string path){using var stream=File.OpenRead(path);return Convert.ToHexStringLower(SHA256.HashData(stream));}
    static bool Below(string path,string root)=>path.Equals(root,StringComparison.OrdinalIgnoreCase)||path.StartsWith(Path.TrimEndingDirectorySeparator(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    static string RelativeRoot(string root,string relative){
        if(!PackageFiles.IsRelative(relative))throw new InvalidDataException("Raiz relativa de alvo inválida.");
        string path=Path.GetFullPath(Path.Combine(root,relative));
        if(!Below(path,root))throw new InvalidDataException("Raiz de alvo fora do projeto.");
        return path;
    }
    static void Validate(Configuration config) {
        if(config.Version!=1||config.Targets is not {Length:>0 and <=64})throw new InvalidDataException("Configuração de acervo incompatível.");
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var apps=new HashSet<uint>();
        foreach(var target in config.Targets){
            if(string.IsNullOrWhiteSpace(target.Id)||!System.Text.RegularExpressions.Regex.IsMatch(target.Id,"^[a-z0-9][a-z0-9-]{0,63}$")||!ids.Add(target.Id)||string.IsNullOrWhiteSpace(target.Name)||
                (target.RelativeRoot==null)==(target.AppId==null)||target.AppId==0||target.AppId.HasValue&&!apps.Add(target.AppId.Value)||
                target.ExpectedExtensions==null||target.BulkExtensions==null||target.ExpectedRevisions==null||
                target.ExpectedExtensions.Concat(target.BulkExtensions).Any(e=>!System.Text.RegularExpressions.Regex.IsMatch(e,"^\\.[a-z0-9]+$"))||
                target.ExpectedRevisions.Any(v=>v.Version==0||v.ByteOrder is not ("LE" or "BE")))
                throw new InvalidDataException("Alvo inválido ou repetido: "+target.Id);
            if(target.ExpectedRevisions.Length==0 || target.ExpectedExtensions.Intersect(target.BulkExtensions,StringComparer.OrdinalIgnoreCase).Any() ||
                new[]{target.OuterLzo,target.OuterLzma}.Any(s=>s!=null && !System.Text.RegularExpressions.Regex.IsMatch(s,@"^\*\.[a-zA-Z0-9]+$")) ||
                target.OuterLzo!=null && target.OuterLzo.Equals(target.OuterLzma,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Seleção de pacotes, bulk ou codecs inválida.");
            if(target.RelativeRoot!=null&&!PackageFiles.IsRelative(target.RelativeRoot))throw new InvalidDataException("Caminho absoluto/traversal não permitido no JSON.");
        }
    }
    static (JsonElement? Data,int Status) Steam(Configuration config,Options options,string destination) {
        var apps=config.Targets.Where(t=>t.AppId.HasValue).Select(t=>t.AppId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        if(apps.Length==0)return(null,0);
        string file=Path.Combine(destination,"steam.json");
        var args=new List<string>{"steam","--app",string.Join(',',apps),"--saida",file,"--limite","1"};
        if(options.Get("--steam") is string root){args.Add("--raiz");args.Add(root);}
        var stdout=Console.Out;var stderr=Console.Error;using var log=new StringWriter();
        int status;
        try{Console.SetOut(log);Console.SetError(log);status=helengine.demake.unreal3.Cli.Program.Main(args.ToArray());}
        finally{Console.SetOut(stdout);Console.SetError(stderr);}
        File.WriteAllText(Path.Combine(destination,"steam.log"),log.ToString());
        return(File.Exists(file)?JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(file)):null,status);
    }
    static bool Pending(JsonElement row,string have,string wanted)=>row.TryGetProperty(wanted,out var total)&&total.ValueKind==JsonValueKind.Number&&total.GetInt64()>0&&
        (!row.TryGetProperty(have,out var got)||got.ValueKind!=JsonValueKind.Number||got.GetInt64()<total.GetInt64());
    static string Md(string text)=>text.Replace("|","\\|").Replace("\r"," ").Replace("\n"," ");

    internal static Configuration ReadConfiguration(byte[] bytes) {
        using var text=new StreamReader(new MemoryStream(bytes),Encoding.UTF8,detectEncodingFromByteOrderMarks:true);
        var config=JsonSerializer.Deserialize<Configuration>(text.ReadToEnd(),Json)??throw new InvalidDataException("Configuração vazia.");
        Validate(config);
        return config;
    }

    internal static int Run(Options options) {
        string root=Path.GetFullPath(options.Need("--raiz")),configPath=Path.GetFullPath(options.Need("--alvos")),destination=Path.GetFullPath(options.Need("--destino"));
        bool full=options.Get("--modo","prefixos") switch {
            "prefixos"=>false, "tabelas"=>true, _=>throw new ArgumentException("Use --modo prefixos ou --modo tabelas.")
        };
        byte[] configuration=File.ReadAllBytes(configPath);string configurationSha=Convert.ToHexStringLower(SHA256.HashData(configuration));
        var config=ReadConfiguration(configuration);
        if(!Directory.Exists(root))throw new DirectoryNotFoundException(root);
        if(Path.Exists(destination))throw new IOException("Use um destino novo; o acervo anterior será preservado.");
        foreach(var target in config.Targets.Where(t=>t.RelativeRoot!=null))if(Below(destination,RelativeRoot(root,target.RelativeRoot!)))throw new InvalidDataException("Destino dentro da origem.");
        Directory.CreateDirectory(destination);
        File.WriteAllBytes(Path.Combine(destination,"configuration.json"),configuration);
        var steam=Steam(config,options,destination);
        var games=new List<object>();
        var markdown=new StringBuilder("# Acervo UE3 local\n\n");
        if(full)markdown.AppendLine("Tabelas lidas e classes declaradas por exportação. Objetos convertidos nesta consulta: 0. Uma referência repetida conta em cada pacote.\n\n| Alvo | Tabelas lidas | Tentativas | Exportações | Texturas | Malhas estáticas | Malhas com esqueleto | Ondas de áudio | Lacunas |\n|---|---:|---:|---:|---:|---:|---:|---:|---:|");
        else markdown.AppendLine("Inventário de prefixos, tabelas lidas: 0, objetos convertidos: 0.\n\n| Alvo | Arquivos | Pacotes com versão | Leitor disponível | Blocos | Bulk | Sem assinatura | Lacunas |\n|---|---:|---:|---:|---:|---:|---:|---:|");
        bool partial=false;
        foreach(var target in config.Targets) {
            var tables=full?new AcervoTables(target):null;
            var gaps=new List<string>();string? source=null,manifest=null,manifestSha=null;bool incomplete=false;
            if(target.RelativeRoot!=null)source=RelativeRoot(root,target.RelativeRoot);
            else {
                JsonElement[] matches=steam.Data is JsonElement data&&data.TryGetProperty("matches",out var rows)?rows.EnumerateArray().Where(r=>r.GetProperty("appId").GetUInt32()==target.AppId).ToArray():[];
                if(matches.Length!=1)gaps.Add(matches.Length==0?"Instalação Steam não localizada.":"Instalação Steam ambígua entre bibliotecas.");
                else {
                    var entry=matches[0];source=Path.GetFullPath(entry.GetProperty("path").GetString()!);manifest=entry.GetProperty("manifest").GetString();
                    try{manifestSha=Hash(manifest!);}catch(Exception error)when(error is IOException or UnauthorizedAccessException){gaps.Add("Não foi possível conferir o manifesto: "+error.Message);}
                    incomplete=!entry.GetProperty("ready").GetBoolean()||entry.GetProperty("flags").GetUInt32()!=4||Pending(entry,"downloaded","planned")||Pending(entry,"staged","toStage");
                    if(incomplete)gaps.Add("Instalação/download/staging incompleto segundo o manifesto local.");
                }
                if(steam.Status is not (0 or 3))gaps.Add("Consulta Steam parcial ou com erro; consulte steam.json e steam.log.");
            }
            int files=0,packages=0,readers=0,blocks=0,bulk=0,unsigned=0,other=0,readErrors=0;
            var versions=new Dictionary<string,int>(StringComparer.Ordinal);
            string detail=target.Id+".files.jsonl";
            using(var output=new StreamWriter(new FileStream(Path.Combine(destination,detail),FileMode.CreateNew),new UTF8Encoding(false))) {
                if(source==null||!Directory.Exists(source))gaps.Add("Pasta de origem ausente.");
                else if(Below(destination,source))gaps.Add("Destino dentro da origem; leitura recusada.");
                else try {
                    var paths=PackageFiles.List(source);var prefix=new byte[8];
                    foreach(string file in paths) {
                        files++;string extension=Path.GetExtension(file).ToLowerInvariant();bool expected=target.ExpectedExtensions.Contains(extension,StringComparer.OrdinalIgnoreCase);
                        try{
                            using var input=new FileStream(Path.Combine(source,file),FileMode.Open,FileAccess.Read,FileShare.Read,128);
                            int count=(int)Math.Min(input.Length,8);input.ReadExactly(prefix.AsSpan(0,count));
                            PackageVersion? version=null;string category;string? reader=null;bool known=false;
                            // The shared reader identifies signatures/byte order. Version zero is not a package revision.
                            try{if(count==8)version=PackageVersion.Read(prefix);}catch(InvalidDataException){}
                            if(target.BulkExtensions.Contains(extension,StringComparer.OrdinalIgnoreCase)){category="bulk";bulk++;}
                            else if(version is {Version:0}){category="block-or-envelope-prefix";blocks++;if(expected&&!full)gaps.Add("Prefixo de bloco/envelope entre pacotes esperados: "+file);}
                            else if(version is PackageVersion v) {
                                category="package-prefix";packages++;reader=PackageLayouts.Default.Identify(v)?.Name;if(reader!=null)readers++;
                                string key=v.ToString();versions[key]=versions.GetValueOrDefault(key)+1;
                                known=target.ExpectedRevisions.Any(r=>r.Version==v.Version&&r.Licensee==v.Licensee&&r.ByteOrder==v.ByteOrder);
                                if(!known&&!full)gaps.Add("Revisão inesperada/desconhecida: "+file+" "+key);
                                if(reader==null&&!full)gaps.Add("Sem leitor de tabelas registrado: "+file+" "+key);
                            } else {category=expected?"expected-without-signature":"other";if(expected){unsigned++;if(!full)gaps.Add("Arquivo esperado sem assinatura de pacote: "+file);}else other++;}
                            AcervoTables.Proof? proof=null;
                            string? failure=null;
                            if (tables!=null && category!="bulk" && (expected || category=="package-prefix" || tables.Envelope(file))) {
                                try { proof=tables.Verify(source,file,prefix.AsSpan(0,count),input.Length); }
                                catch(OutOfMemoryException) { failure="Memória insuficiente para ler o pacote."; }
                                catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException) {
                                    failure=error.Message;
                                }
                                if(failure!=null)gaps.Add(file+" — "+failure);
                            }
                            output.WriteLine(JsonSerializer.Serialize(new{file,bytes=input.Length,prefixBytes=count,prefixSha256=Convert.ToHexStringLower(SHA256.HashData(prefix.AsSpan(0,count))),category,expected,version=category=="package-prefix"?version:null,reader,expectedRevision=known,tablesRead=proof==null?0:1,proof,failure,convertedObjects=0}));
                        }catch(Exception error)when(error is IOException or UnauthorizedAccessException or InvalidDataException){readErrors++;gaps.Add("Falha de leitura: "+file+" "+error.Message);output.WriteLine(JsonSerializer.Serialize(new{file,error=error.Message}));}
                    }
                    if(files==0)gaps.Add("Origem sem arquivos.");
                    if(full && tables!.Read==0)gaps.Add("Nenhuma tabela validada.");
                    if(!full && packages==0)gaps.Add("Nenhum prefixo de pacote com versão identificado.");
                }catch(Exception error)when(error is IOException or UnauthorizedAccessException or InvalidDataException){gaps.Add("Enumeração incompleta: "+error.Message);}
            }
            partial|=gaps.Count>0;
            games.Add(new{id=target.Id,name=target.Name,target.AppId,source,manifest,manifestSha256=manifestSha,incompleteInstallation=incomplete,
                files,packagePrefixes=packages,tableReaderAvailable=readers,blockPrefixes=blocks,bulkFiles=bulk,expectedWithoutSignature=unsigned,otherFiles=other,readErrors,
                versions,details=detail,gaps,tablesRead=tables?.Read??0,tables,convertedObjects=0,
                coverage=(full?"tables":"prefix-inventory")+(gaps.Count==0?"-complete":"-with-gaps")});
            if(tables!=null)
                markdown.AppendLine($"| {Md(target.Name)} | {tables.Read} | {tables.Examined} | {tables.Exports} | {tables.Textures} | {tables.Meshes} | {tables.SkeletalMeshes} | {tables.Waves} | {gaps.Count} |");
            else markdown.AppendLine($"| {Md(target.Name)} | {files} | {packages} | {readers} | {blocks} | {bulk} | {unsigned} | {gaps.Count} |");
            Console.WriteLine($"ACERVO {target.Id} arquivos={files} pacotes={packages} leitores={readers} blocos={blocks} bulk={bulk} tabelas={tables?.Read??0}/{tables?.Examined??0} lacunas={gaps.Count}");
        }
        File.WriteAllText(Path.Combine(destination,"acervo.json"),JsonSerializer.Serialize(new{version=1,configurationSha256=configurationSha,harnessSha256=Hash(typeof(helengine.demake.unreal3.Cli.Program).Assembly.Location),readerSha256=Hash(typeof(PackageTable).Assembly.Location),scope=full?"Verified package tables. No resource conversion.":"Only up to eight prefix bytes per file. No tables or conversion.",hasGaps=partial,targets=games},Json));
        File.WriteAllText(Path.Combine(destination,"ACERVO.md"),markdown.AppendLine("\nConsulte acervo.json para ver as lacunas e os arquivos *.files.jsonl para conferir cada origem. Os bytes de um bloco ou cache externo não identificam a revisão da Unreal.").ToString());
        Console.WriteLine("ACERVO_RESULT "+Path.Combine(destination,"acervo.json"));return partial?2:0;
    }
}
