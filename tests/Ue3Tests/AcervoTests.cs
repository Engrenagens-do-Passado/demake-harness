#nullable enable
using System.Buffers.Binary;
using System.Text.Json;
using helengine.demake.unreal3;
using helengine.demake.unreal3.Harness;

internal static class AcervoTests {
    internal static void Run(string root) {
        string project=Path.Combine(root,"acervo-project"),steam=Path.Combine(root,"acervo-steam");
        Directory.CreateDirectory(project);string apps=Path.Combine(steam,"steamapps");Directory.CreateDirectory(apps);
        string local=Path.Combine(project,"references","entrada","CookedPC");Directory.CreateDirectory(local);
        byte[] Prefix(ushort version,ushort licensee){var bytes=new byte[8];BinaryPrimitives.WriteUInt32LittleEndian(bytes,PackageVersion.Tag);BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4),(uint)licensee<<16|version);return bytes;}
        File.WriteAllBytes(Path.Combine(local,"recognized.war"),Prefix(490,9));
        File.WriteAllBytes(Path.Combine(local,"plain.bin"),[1,2,3]);
        string game=Path.Combine(apps,"common","Fixture");Directory.CreateDirectory(game);
        File.WriteAllBytes(Path.Combine(game,"known.xxx"),Prefix(490,9));
        File.WriteAllBytes(Path.Combine(game,"block.xxx"),Prefix(0,2));
        File.WriteAllBytes(Path.Combine(game,"texture.tfc"),Prefix(0,2));
        File.WriteAllBytes(Path.Combine(game,"unknown.xxx"),Prefix(490,555));
        File.WriteAllBytes(Path.Combine(game,"opaque.xxx"),[1,2,3,4,5,6,7,8]);
        File.WriteAllBytes(Path.Combine(game,"ignored.dat"),[0]);
        File.WriteAllText(Path.Combine(apps,"appmanifest_100.acf"),"\"AppState\" { \"appid\" \"100\" \"name\" \"Fixture\" \"installdir\" \"Fixture\" \"StateFlags\" \"4\" \"BytesDownloaded\" \"5\" \"BytesToDownload\" \"20\" \"LastOwner\" \"not-for-output\" }");
        string config=Path.Combine(root,"acervo-targets.json");
        var revision=new Acervo.Revision[]{new(490,9,"LE")};
        var localTarget=new Acervo.Target("local","Local","references/entrada/CookedPC",null,[".war"],revision,[".tfc"]);
        var steamTarget=new Acervo.Target("steam-fixture","Fixture",null,100,[".xxx"],revision,[".tfc"]);
        var absent=new Acervo.Target("absent","Absent",null,200,[".upk"],revision,[".tfc"]);
        void Config(params Acervo.Target[] targets)=>File.WriteAllText(config,JsonSerializer.Serialize(new Acervo.Configuration(1,targets)));
        int Call(string destination)=>Acervo.Run(new Options(["acervo","--raiz",project,"--alvos",config,"--destino",destination,"--steam",steam],"--raiz","--alvos","--destino","--steam"));
        void Need(bool condition,string message){if(!condition)throw new InvalidDataException("Acervo test: "+message);}
        Config(localTarget,steamTarget,absent);string output=Path.Combine(root,"acervo-partial");
        Need(Call(output)==2,"gaps exit2");
        var data=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(output,"acervo.json")));
        var games=data.GetProperty("targets").EnumerateArray().ToArray();var remote=games[1];
        Need(games.Length==3&&games[0].GetProperty("files").GetInt32()==2,"all local files without filters");
        Need(remote.GetProperty("packagePrefixes").GetInt32()==2&&remote.GetProperty("tableReaderAvailable").GetInt32()==1,"recognized is distinct from supported");
        Need(remote.GetProperty("blockPrefixes").GetInt32()==1&&remote.GetProperty("bulkFiles").GetInt32()==1,"block and TFC never version0 packages");
        Need(remote.GetProperty("expectedWithoutSignature").GetInt32()==1,"opaque expected file retained");
        Need(remote.GetProperty("incompleteInstallation").GetBoolean(),"download counters override installed flag");
        Need(games.All(g=>g.GetProperty("tablesRead").GetInt32()==0&&g.GetProperty("convertedObjects").GetInt32()==0),"no object conversion claim");
        Need(games[2].GetProperty("source").ValueKind==JsonValueKind.Null&&games[2].GetProperty("gaps").GetArrayLength()>0,"missing app explicit");
        Need(!File.ReadAllText(Path.Combine(output,"steam.json")).Contains("not-for-output"),"account data omitted by shared Steam reader");
        var detail=File.ReadLines(Path.Combine(output,"steam-fixture.files.jsonl")).Select(line=>JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
        Need(detail.Length==6&&detail.Where(d=>d.GetProperty("category").GetString() is "bulk" or "block-or-envelope-prefix").All(d=>d.GetProperty("version").ValueKind==JsonValueKind.Null),"bulk has no package revision");
        Need(File.Exists(Path.Combine(output,"ACERVO.md"))&&File.ReadAllText(Path.Combine(output,"ACERVO.md")).Contains("objetos convertidos: 0"),"short Markdown");
        Need(File.ReadAllBytes(Path.Combine(output,"configuration.json")).SequenceEqual(File.ReadAllBytes(config)),"configuration snapshot");
        bool overwrite=false;try{Call(output);}catch(IOException){overwrite=true;}Need(overwrite,"previous results preserved");
        Config(localTarget);Need(Call(Path.Combine(root,"acervo-complete"))==0,"complete prefix inventory");
        int Tables(string name)=>helengine.demake.unreal3.Cli.Program.Main(["acervo","--raiz",project,"--alvos",config,"--destino",Path.Combine(root,name),"--modo","tabelas"]);
        JsonElement Read(string name)=>JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(root,name,"acervo.json"))).GetProperty("targets")[0];
        Need(Tables("acervo-short")==2 && Read("acervo-short").GetProperty("tablesRead").GetInt32()==0,"a recognized prefix is insufficient");
        var genuine=Program.ObjectPackage(1);
        File.WriteAllBytes(Path.Combine(local,"recognized.war"),genuine);
        File.WriteAllBytes(Path.Combine(local,"same-bulk.tfc"),genuine);
        File.WriteAllBytes(Path.Combine(local,"unusual.bin"),Program.ObjectPackage(3));
        Need(Tables("acervo-tables")==0,"table verification across non-standard extensions");
        var tableReport=Read("acervo-tables");
        var counts=tableReport.GetProperty("tables");
        Need(counts.GetProperty("examined").GetInt32()==2 && counts.GetProperty("read").GetInt32()==2 &&
            counts.GetProperty("exports").GetInt32()==2 && counts.GetProperty("textures").GetInt32()==2 &&
            counts.GetProperty("failures").GetInt32()==0 && tableReport.GetProperty("convertedObjects").GetInt32()==0,
            "no bulk file counted as a package and no image claimed");
        var proof=File.ReadLines(Path.Combine(root,"acervo-tables","local.files.jsonl")).Select(line=>JsonSerializer.Deserialize<JsonElement>(line))
            .Single(row=>row.GetProperty("file").GetString()=="recognized.war").GetProperty("proof");
        Need(proof.GetProperty("Sha256").GetString()==PackageTable.Hash(genuine) && proof.GetProperty("Exports").GetInt32()==1,"proof is bound to physical package");
        Config(localTarget with{OuterLzo="*.xxx",OuterLzma="*.comp"});
        File.WriteAllBytes(Path.Combine(local,"short.xxx"),Prefix(0,2));
        File.WriteAllBytes(Path.Combine(local,"short.comp"),[0,0,0,0,0,0,0,0]);
        Need(Tables("acervo-codecs")==2 && Read("acervo-codecs").GetProperty("tables").GetProperty("failures").GetInt32()==2,"invalid envelopes are reported individually");
        int Summary(string name,string suffix)=>helengine.demake.unreal3.Cli.Program.Main(["resumo-acervo","--acervo",Path.Combine(root,name),"--destino",Path.Combine(root,"resumo-"+suffix)]);
        Need(Summary("acervo-tables","ok")==0 && Summary("acervo-codecs","partial")==2,"saved coverage matches original status");
        var missing=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(root,"resumo-partial","resumo.json"))).GetProperty("sources")[0];
        Need(missing.GetProperty("problems").GetArrayLength()==2 &&
            File.ReadAllText(Path.Combine(root,"resumo-partial","RESUMO.md")).Contains("short.xxx"),"saved diagnostics identify package");
        Need(missing.GetProperty("failedPrefixes").EnumerateObject().Sum(p=>p.Value.GetInt32())==2 &&
            missing.GetProperty("otherExtensions").GetProperty("read").GetInt32()==1 &&
            missing.GetProperty("otherExtensions").GetProperty("failures").GetInt32()==0,"other extensions and configured envelopes stay distinct");
        var incomplete=Path.Combine(root,"acervo-codecs","acervo.json");
        var unchanged=File.ReadAllText(incomplete);
        File.WriteAllText(incomplete,unchanged.Replace("short.xxx","different.xxx"));
        Need(Summary("acervo-codecs","wrong-source")==1,"stale package diagnosis rejected");
        File.WriteAllText(incomplete,unchanged);
        Need(Summary("acervo-tables","ok")==1 && Summary("acervo-complete","prefix")==1,"require fresh destination and verified tables");
        var all=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(root,"resumo-ok","resumo.json"))).GetProperty("all");
        Need(all.GetProperty("read").GetInt32()==2 && all.GetProperty("textures").GetInt32()==2 && all.GetProperty("failures").GetInt32()==0,"saved total");
        string ledger=Path.Combine(root,"acervo-tables","local.files.jsonl");
        var lines=File.ReadAllLines(ledger);
        File.AppendAllText(ledger,lines[0]+Environment.NewLine);
        Need(Summary("acervo-tables","duplicated")==1,"duplicate file in saved inventory");
        File.WriteAllLines(ledger,lines.Select(line=>line.Replace("\"Textures\":1","\"Textures\":0")));
        Need(Summary("acervo-tables","changed")==1,"changed count per export rejected");
        File.WriteAllLines(ledger,lines.Select(line=>line.Replace(",\"Waves\":0","")));
        Need(Summary("acervo-tables","missing")==1,"missing zero is not a measurement");
        File.WriteAllLines(ledger,lines);
        File.AppendAllText(Path.Combine(root,"acervo-tables","configuration.json")," ");
        Need(Summary("acervo-tables","config")==1,"changed selection detected");
        Config(localTarget);
        File.WriteAllText(config,File.ReadAllText(config).Replace(",\"AppId\":null",""));
        Need(Tables("acervo-omitted-app")==0 && Summary("acervo-omitted-app","omitted-app")==0,
            "a local target without Steam app id is valid for both commands");
        Config(localTarget with{OuterLzo="*.xxx",OuterLzma="*.xxx"});
        Need(Tables("acervo-overlap")==1,"ambiguous envelopes rejected");
        Config(localTarget with{RelativeRoot="../escape"});bool escaped=false;try{Call(Path.Combine(root,"acervo-invalid"));}catch(InvalidDataException){escaped=true;}Need(escaped,"relative source confinement");
        Config(localTarget,localTarget);bool duplicate=false;try{Call(Path.Combine(root,"acervo-duplicate"));}catch(InvalidDataException){duplicate=true;}Need(duplicate,"duplicate target rejected");
        Need(File.ReadAllBytes(Path.Combine(game,"block.xxx")).SequenceEqual(Prefix(0,2)),"sources preserved");
        Console.WriteLine("ACERVO_TESTS PASS");
    }
}
