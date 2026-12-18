#nullable enable
using System.Text;
using System.Text.Json;

namespace helengine.demake.unreal3.Harness;

/// <summary>Reconcile a saved table inventory without reopening the games or requiring Steam.</summary>
internal static class AcervoSummary {
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){WriteIndented=true,RespectRequiredConstructorParameters=true};
    internal sealed record Totals(long Read,long Failures,long Exports,long Textures,long Meshes,long SkeletalMeshes,long Waves) {
        public long Examined=>Read+Failures;
        public static readonly Totals Zero=new(0,0,0,0,0,0,0);
        public static Totals operator +(Totals a,Totals b)=>new(a.Read+b.Read,a.Failures+b.Failures,a.Exports+b.Exports,
            a.Textures+b.Textures,a.Meshes+b.Meshes,a.SkeletalMeshes+b.SkeletalMeshes,a.Waves+b.Waves);
    }
    static void Need(bool value,string message) { if(!value)throw new InvalidDataException(message); }
    static bool Digest(string? s)=>s?.Length==64 && s.All(char.IsAsciiHexDigit);
    static string FileAt(string root,string name) {
        Need(PackageFiles.IsRelative(name) && !name.Contains('/'),"Nome de arquivo relativo inválido.");
        var path=Path.Combine(root,name);
        Need((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"Relatório redirecionado.");
        return path;
    }
    static string Safe(string value)=>value.Replace("|","\\|").Replace("\r"," ").Replace("\n"," ");
    static string Row(string name,Totals t)=>$"| {Safe(name)} | {t.Read} | {t.Examined} | {t.Failures} | {t.Exports} | {t.Textures} | {t.Meshes} | {t.SkeletalMeshes} | {t.Waves} |";
    static void Save(string file,byte[] content) {using var stream=new FileStream(file,FileMode.CreateNew);stream.Write(content);}
    internal static int Run(Options options) {
        string dir=Path.GetFullPath(options.Need("--acervo")),output=Path.GetFullPath(options.Need("--destino"));
        if(Path.Exists(output))throw new IOException("Use um destino novo para o resumo.");
        var path=FileAt(dir,"acervo.json");
        var bytes=File.ReadAllBytes(path);
        using var doc=JsonDocument.Parse(bytes);
        var report=doc.RootElement;
        string configPath=FileAt(dir,"configuration.json");
        var configBytes=File.ReadAllBytes(configPath);
        Need(report.GetProperty("version").GetInt32()==1 && PackageTable.Hash(configBytes)==report.GetProperty("configurationSha256").GetString(),
            "Versão ou configuração divergente.");
        var config=Acervo.ReadConfiguration(configBytes);
        var games=report.GetProperty("targets").EnumerateArray().ToArray();
        Need(games.Length>0 && games.Length==config.Targets.Length && games.Select(g=>g.GetProperty("id").GetString())
            .SequenceEqual(config.Targets.Select(t=>t.Id)) && config.Targets.Select(t=>t.Id).Distinct().Count()==games.Length,"Alvos divergentes.");
        var all=Totals.Zero;
        bool partial=false;
        var sources=new List<object>();
        var first=new StringBuilder("# Tabelas Unreal por jogo\n\n| Jogo | Lidas | Tentativas | Falhas | Outras extensões¹ |\n|---|---:|---:|---:|---:|\n");
        var md=new StringBuilder("\n## Referências nas tabelas\n\n| Jogo | Lidas | Tentativas | Falhas | Exportações | Texturas | Malhas estáticas | Com esqueleto | Ondas |\n|---|---:|---:|---:|---:|---:|---:|---:|---:|\n");
        var outside=Totals.Zero;
        var diagnostics=new StringBuilder();
        var detail=new StringBuilder();
        for(int i=0;i<games.Length;i++) {
            var game=games[i];var target=config.Targets[i];
            Need(game.GetProperty("tables").ValueKind==JsonValueKind.Object,"Gere o acervo com --modo tabelas.");
            var table=game.GetProperty("tables");
            var declared=table.Deserialize<Totals>(Json)!;
            string filename=target.Id+".files.jsonl";
            Need(game.GetProperty("details").GetString()==filename && game.GetProperty("name").GetString()==target.Name,"Identidade do acervo divergente.");
            string ledger=FileAt(dir,filename);
            string ledgerHash=PackageFiles.Digest(ledger);
            var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var byExtension=new SortedDictionary<string,Totals>(StringComparer.OrdinalIgnoreCase);
            var versions=new SortedDictionary<string,int>(StringComparer.Ordinal);
            var problems=game.GetProperty("gaps").EnumerateArray().Select(g=>g.GetString()).ToArray();
            Need(problems.All(p=>!string.IsNullOrWhiteSpace(p)),"Diagnóstico vazio.");
            var documented=problems.ToHashSet(StringComparer.Ordinal);
            int readErrors=0;
            var total=Totals.Zero;
            var otherExtensions=Totals.Zero;
            var failedPrefixes=new SortedDictionary<string,int>(StringComparer.Ordinal);
            var policy=new AcervoTables(target);
            foreach(string line in File.ReadLines(ledger)) {
                using var record=JsonDocument.Parse(line);var row=record.RootElement;
                string file=row.GetProperty("file").GetString()!;
                Need(PackageFiles.IsRelative(file) && files.Add(file),"Arquivo duplicado ou fora da origem.");
                if(row.TryGetProperty("error",out var error)){
                    Need(!string.IsNullOrWhiteSpace(error.GetString()) && documented.Contains("Falha de leitura: "+file+" "+error.GetString()),
                        "Falha de leitura sem registro em "+file);
                    readErrors++;continue;
                }
                string ext=Path.GetExtension(file).ToLowerInvariant();
                string kind=row.GetProperty("category").GetString()!;
                bool expected=target.ExpectedExtensions.Contains(ext,StringComparer.OrdinalIgnoreCase);
                bool bulk=target.BulkExtensions.Contains(ext,StringComparer.OrdinalIgnoreCase);
                bool configured=expected || policy.Envelope(file);
                bool wanted=!bulk && (configured || kind=="package-prefix");
                var proofKind=row.GetProperty("proof").ValueKind;
                var failureKind=row.GetProperty("failure").ValueKind;
                Need(proofKind is JsonValueKind.Object or JsonValueKind.Null && failureKind is JsonValueKind.String or JsonValueKind.Null,
                    "Formato de prova ou falha inválido em "+file);
                bool read=proofKind==JsonValueKind.Object;
                bool failed=failureKind==JsonValueKind.String;
                Need(bulk==(kind=="bulk") && expected==row.GetProperty("expected").GetBoolean() &&
                    row.GetProperty("tablesRead").GetInt32()==(read?1:0) && row.GetProperty("convertedObjects").GetInt32()==0 &&
                    wanted==(read || failed) && !(read && failed) && Digest(row.GetProperty("prefixSha256").GetString()),
                    "Estado de leitura inconsistente em "+file);
                if(!wanted)continue;
                Totals delta;
                if(read) {
                    var proof=row.GetProperty("proof").Deserialize<AcervoTables.Proof>(Json)!;
                    Need(Digest(proof.Sha256) && Digest(proof.ExpandedSha256) && proof.ExpandedBytes>=8 &&
                        proof.Imports>=0 && proof.Exports>=0 && proof.Textures>=0 && proof.Meshes>=0 && proof.SkeletalMeshes>=0 &&
                        proof.Waves>=0 && (long)proof.Textures+proof.Meshes+proof.SkeletalMeshes+proof.Waves<=proof.Exports &&
                        target.ExpectedRevisions.Any(v=>new PackageVersion(v.Version,v.Licensee,v.ByteOrder=="BE").ToString()==proof.Version),
                        "Contagem ou revisão inválida em "+file);
                    versions[proof.Version]=versions.GetValueOrDefault(proof.Version)+1;
                    delta=new(1,0,proof.Exports,proof.Textures,proof.Meshes,proof.SkeletalMeshes,proof.Waves);
                } else {
                    var reason=row.GetProperty("failure").GetString();
                    Need(!string.IsNullOrWhiteSpace(reason) && documented.Contains(file+" — "+reason),"Falha sem diagnóstico em "+file);
                    string prefix=row.GetProperty("prefixSha256").GetString()!.ToLowerInvariant();
                    failedPrefixes[prefix]=failedPrefixes.GetValueOrDefault(prefix)+1;
                    delta=new(0,1,0,0,0,0,0);
                }
                if(!configured)otherExtensions+=delta;
                byExtension[ext]=byExtension.GetValueOrDefault(ext,Totals.Zero)+delta;
                total+=delta;
            }
            Need(total==declared && total.Examined==table.GetProperty("examined").GetInt64() &&
                total.Read==game.GetProperty("tablesRead").GetInt64() && game.GetProperty("convertedObjects").GetInt32()==0 &&
                versions.SequenceEqual(table.GetProperty("versions").Deserialize<Dictionary<string,int>>()!.OrderBy(r=>r.Key,StringComparer.Ordinal)) &&
                files.Count==game.GetProperty("files").GetInt32() && readErrors==game.GetProperty("readErrors").GetInt32() &&
                PackageFiles.Digest(ledger)==ledgerHash,"Inventário ou totais divergentes para "+target.Id);
            int gaps=problems.Length;
            Need(gaps>=readErrors+total.Failures && (gaps>0 || total.Read>0) &&
                game.GetProperty("coverage").GetString()==(gaps>0?"tables-with-gaps":"tables-complete"),"Diagnósticos insuficientes.");
            partial|=gaps>0;
            outside+=otherExtensions;
            first.AppendLine($"| {Safe(target.Name)} | {total.Read} | {total.Examined} | {total.Failures} | {otherExtensions.Examined} |");
            md.AppendLine(Row(target.Name,total));
            if(gaps>0){
                diagnostics.AppendLine("\n### "+Safe(target.Name)+" · "+gaps+"\n");
                if(failedPrefixes.Count>0)diagnostics.AppendLine("Falhas agrupadas pelo hash dos primeiros bytes de cada arquivo — "+
                    string.Join(", ",failedPrefixes.Values.OrderDescending())+".\n");
                diagnostics.AppendLine("<details><summary>Ver arquivos e mensagens</summary>\n");
                foreach(var message in problems)diagnostics.AppendLine("- "+Safe(message!));
                diagnostics.AppendLine("\n</details>");
            }
            detail.AppendLine("\n## "+Safe(target.Name)+"\n");
            if(otherExtensions.Examined>0)
                detail.AppendLine($"Outras extensões somam {otherExtensions.Read} tabelas lidas, {otherExtensions.Failures} falhas e {otherExtensions.Textures} referências Texture2D.\n");
            detail.AppendLine("<details><summary>Ver extensões</summary>\n");
            foreach(var part in byExtension)detail.AppendLine($"- {Safe(part.Key)} · {part.Value.Read}/{part.Value.Examined} tabelas · {part.Value.Textures} referências Texture2D");
            detail.AppendLine("\n</details>");
            sources.Add(new {target.Id,target.Name,ledgerHash,gaps,problems,total,otherExtensions,failedPrefixes,byExtension,versions});
            all+=total;
        }
        Need(report.GetProperty("hasGaps").GetBoolean()==partial && PackageFiles.Digest(path)==PackageTable.Hash(bytes) &&
            PackageFiles.Digest(configPath)==PackageTable.Hash(configBytes),
            "Cobertura global ou origem divergente.");
        first.AppendLine($"| Total | {all.Read} | {all.Examined} | {all.Failures} | {outside.Examined} |")
            .AppendLine("\n¹ Já incluídas nas tentativas. São arquivos com assinatura de pacote fora das extensões configuradas. Podem incluir cópias de segurança.");
        md.AppendLine(Row("Total",all)).AppendLine("\nAs contagens são referências de classe. Um mesmo recurso pode aparecer em vários pacotes. O resumo confere os recibos locais sem reabrir as instalações.");
        if(partial)md.AppendLine("\n## Pendências por jogo").Append(diagnostics);
        md.Append(detail);
        Directory.CreateDirectory(output);
        Save(Path.Combine(output,"resumo.json"),JsonSerializer.SerializeToUtf8Bytes(new{version=1,inventorySha256=PackageTable.Hash(bytes),all,partial,sources},Json));
        Save(Path.Combine(output,"RESUMO.md"),Encoding.UTF8.GetBytes(first.Append(md).ToString()));
        Console.WriteLine($"ACERVO_RESUMO alvos={games.Length} tabelas={all.Read}/{all.Examined} falhas={all.Failures} exports={all.Exports} texturas={all.Textures} saída={output}");
        return partial?2:0;
    }
}
