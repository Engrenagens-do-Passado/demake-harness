using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using helengine.demake.unreal3;
using helengine.demake.unreal3.Harness;
using Search = helengine.demake.unreal3.Cli.Program;

internal static partial class Program {
    static int Count;

    static void Require(bool condition, string title) {
        if (!condition) throw new InvalidDataException(title);
        Count++;
    }

    static string Check(int expected, params string[] args) {
        var stdout = Console.Out;
        var stderr = Console.Error;
        using var log = new StringWriter();
        try {
            Console.SetOut(log);
            Console.SetError(log);
            int status = Search.Main(args);
            Require(status == expected, $"Expected {expected} got {status} for {string.Join(' ',args)}: {log}");
            return log.ToString();
        } finally {
            Console.SetOut(stdout);
            Console.SetError(stderr);
        }
    }

    // Small UE3 metadata fixture prepared with a different package name and no game installation.
    internal static byte[] ObjectPackage(int generations, int licensee = 9, string folder = "None", bool wide = false,
        int version = 490, bool packages = false) {
        var name = (wide ? Encoding.Unicode : Encoding.Latin1).GetBytes(folder + "\0");
        int header = (version==490?88:92) + name.Length + 12 * generations + (packages?16:0);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(new byte[header]);
        foreach (var n in new[] {"Core","Class","Texture2D","PaintedGlass"}) {
            writer.Write(n.Length+1);
            writer.Write(Encoding.Latin1.GetBytes(n + "\0"));
            writer.Write(0L);
        }
        int imports = (int)stream.Position;
        foreach (var word in new[] {0,0,1,0,0,2,0}) writer.Write(word);
        int export = (int)stream.Position;
        int tail=version==576?68:72;
        foreach (var word in new[] {-1,0,0,3,0,0,0,0,4,export+tail}) writer.Write(word);
        if (version!=576) writer.Write(0);
        foreach (var word in new[] {version==490?0:1,0,0,0,0,0,0}) writer.Write(word);
        writer.Write(2468);
        stream.Position = 0;
        writer.Write(0x9e2a83c1u);
        writer.Write((licensee << 16) | version);
        writer.Write(export+tail);
        writer.Write(wide ? -name.Length / 2 : name.Length);
        writer.Write(name);
        writer.Write(0);
        foreach (int word in new[] {4,header,1,export,1,imports,export+tail}) writer.Write(word);
        stream.Position = 64 + name.Length;
        writer.Write(generations);
        if (packages) {
            stream.Position=header-20;
            writer.Write(2);
            writer.Write(4);
            writer.Write("ABC\0"u8);
            writer.Write(-2);
            writer.Write(Encoding.Unicode.GetBytes("D\0"));
        }
        return stream.ToArray();
    }


    static void Reject(Action action, string reason) {
        try { action(); }
        catch (InvalidDataException) { Count++; return; }
        throw new InvalidOperationException("Expected explicit rejection: " + reason);
    }

    static byte[] Change(byte[] bytes,int at,int value) {
        var result = bytes.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(at),value);
        return result;
    }

    static void Variants() {
        var original = ObjectPackage(1);
        var version = PackageVersion.Read(original);
        var generations=Change(Change(original,73,1),77,4);
        var layout=LayoutProbe.Read(generations);
        Require(layout.Fields is { FolderOffset:12, RemainingBytes:4, AdditionalCount:null },"Probe detects folder and fixed trailer");
        Require(layout.Layout is { Summary:25, HeaderBytes:105, GenerationOffset:44, GenerationCount:1,
            TrailerBytes:20, ImportStride:28, State:"candidate" },"Candidate offsets require matching generation counts");
        Require(LayoutProbe.Read(original).Layout.State=="unconfirmed-generation","Unknown generation is not assumed");
        Require(LayoutProbe.Read(Change(generations,12,int.MaxValue)).Layout is
            { State:"alternate-preamble",Summary:25,GenerationCount:1 },"A structurally consistent preamble is only a probe");
        Require(LayoutProbe.Read(Change(generations[..64],12,int.MinValue)).Layout.State=="unknown-preamble","Short alternate preamble");
        Require(LayoutProbe.Read(Change(original,4,0x20000)).Layout.State=="prefix-only","Chunk prefix is not a UE3 summary");
        Require(version is { Version:490, Licensee:9, BigEndian:false } && version.Stamp == 0x901ea,"Version pair");
        foreach (var pair in new[]{ (Version:536,Licensee:43), (Version:576,Licensee:21) }) {
            foreach (bool wide in new[]{false,true}) {
                var file=ObjectPackage(1,pair.Licensee,"Folder",wide,pair.Version);
                var opened=PackageTable.Open("Sample.upk",file);
                Require(opened.Exports is [{ Name:"PaintedGlass",Kind:"Texture2D",Bytes:4 }] &&
                    opened.Exports[0].Sha256==PackageTable.Hash(BitConverter.GetBytes(2468)), "Exact versioned table");
                Reject(()=>PackageTable.Open("wrong",Change(file,4,(pair.Licensee+1)<<16|pair.Version)),"No nearby licensee");
                Reject(()=>PackageTable.Open("wrong",Change(file,4,9<<16|490)),"Wrong header trailer");
                Reject(()=>PackageTable.Open("wrong",file[..^1]),"Incomplete newer package");
                var withList=ObjectPackage(1,pair.Licensee,"Folder",wide,pair.Version,true);
                int start=PackageLayouts.Default.Require(withList).ReadHeader(withList).TableStart;
                Require(PackageTable.Open("Names.upk",withList).Exports.Single().Name=="PaintedGlass","Counted folder references");
                Reject(()=>PackageTable.Open("wrong",Change(withList,start-20,1)),"Trailing reference bytes");
                Reject(()=>PackageTable.Open("wrong",Change(withList,start-8,int.MinValue)),"Too long UTF-16 reference");
                Reject(()=>PackageTable.Open("wrong",Change(withList,start-4,int.MaxValue)),"Missing UTF-16 terminator");
            }
        }
        var unknown = Change(original,4,0x123401eb);
        Require(PackageLayouts.Default.Identify(PackageVersion.Read(unknown)) == null,"Probe unsupported version");
        Reject(()=>PackageTable.Open("other",unknown),"No nearest-version fallback");
        var big = new byte[] {0x9e,0x2a,0x83,0xc1,0x00,0x09,0x01,0xea};
        Require(PackageVersion.Read(big) == version with { BigEndian=true },"Big endian stamp");
        Reject(()=>PackageLayouts.Default.Require(big),"Never parse BE as LE");
        Reject(()=>new PackageLayouts(new Tables490(),new Tables490()).Require(original),"Ambiguous registration");
        Reject(()=>PackageVersion.Read(new byte[7]),"Short package");
        Reject(()=>PackageVersion.Read(new byte[8]),"Unknown signature");
        for (int gens = 1;gens <= 5;gens++) {
            foreach (var revision in new[] { 9,10 }) {
                var data = ObjectPackage(gens,revision,"Contents",gens%2==0);
                var table = PackageTable.Open("Content/Paint.upk",data);
                Require(table is { Imports.Length:1, Exports.Length:1 } && table.Imports[0].Id == -1 &&
                    table.Exports[0] is { Kind:"Texture2D", Name:"PaintedGlass", Class:-1, Bytes:4 } &&
                    table.ObjectPath(1) == "Paint.PaintedGlass" && table.ObjectPath(-1) == "Texture2D","Alternate header sizes");
                Require(table.Exports[0].Sha256==PackageTable.Hash(data.AsSpan(data.Length-4)),"Payload hash");
            }
        }
        foreach (int at in new[]{12,25,29,33,37,41,45,49,69,97,105,original.Length-76,original.Length-44,original.Length-36,original.Length-28})
            Reject(()=>PackageTable.Open("bad",Change(original,at,int.MaxValue)),"Bad field " + at);
        var cycle = PackageTable.Open("bad",Change(original,original.Length-68,1));
        Reject(()=>cycle.ObjectPath(1),"Circular outer references");
        Reject(()=>cycle.ObjectPath(-2),"Bad import");
        Reject(()=>cycle.ObjectPath(2),"Bad export");
        for (int i=0;i<original.Length;i++) Reject(()=>PackageTable.Open("cut",original[..i]),"Truncated package " + i);
    }

    static void Cli(string root) {
        string source = Path.Combine(root,"source"),index=Path.Combine(root,"index"), second=Path.Combine(root,"repeat");
        Directory.CreateDirectory(source);
        string one = Path.Combine(source,"Museum.upk");
        File.WriteAllBytes(one,ObjectPackage(1));
        File.WriteAllBytes(Path.Combine(source,"Second.u"),ObjectPackage(3,10));
        File.WriteAllBytes(Path.Combine(source,"Voices.pack"),Wrapped());
        Check(0,"--help");
        Require(Check(0,"descobrir","--raiz",source).Contains("reconhecidas=2 leitorDisponivel=2 tabelasLidas=0"),"Discover raw signatures in mixed source");
        string versions = Check(0,"versoes","--raiz",source,"--lzma","*.pack");
        Require(versions.Contains("000901ea pacotes=2") && versions.Contains("000a01ea pacotes=1"),"Multiple independent stamps");
        Check(0,"cabecalhos","--raiz",source,"--lzma","*.pack");
        Check(0,"sondar","--raiz",source,"--arquivo","*.upk");
        string output = Path.Combine(root,"partial.json");
        Check(2,"conferir","--raiz",source,"--saida",output);
        using var partial = JsonDocument.Parse(File.ReadAllBytes(output));
        Require(!partial.RootElement.GetProperty("complete").GetBoolean() &&
            partial.RootElement.GetProperty("diagnostics")[0].GetString().Contains("Voices.pack"),"Explicit missing codec");
        var brief=Check(2,"resumo","--relatorio",output);
        Require(brief.Contains("\"errors\":1") && brief.Contains("\"exports\":2"),"Reusable partial report summary");
        var invalidReceipt=Path.Combine(root,"invalid-report.json");
        foreach (var pair in new[]{ ("\"errors\":1","\"errors\":0"),("\"complete\":false","\"complete\":true"),
            ("\"examined\":3","\"examined\":2"), ("\"count\":2","\"count\":3"), ("Second.u","Museum.upk"),
            ("\"query\":\"conferir\"","\"query\":\"versoes\""), ("\"exports\":1","\"exports\":-1") }) {
            File.WriteAllText(invalidReceipt,File.ReadAllText(output).Replace(pair.Item1,pair.Item2));
            Check(1,"resumo","--relatorio",invalidReceipt);
        }
        var complete=Path.Combine(root,"complete.json");
        Check(0,"conferir","--raiz",source,"--lzma","*.pack","--saida",complete);
        Require(Check(0,"resumo","--relatorio",complete).Contains("\"exports\":3"),"Summary of full receipt");
        var empty=Path.Combine(root,"empty.json");
        Check(3,"conferir","--raiz",source,"--arquivo","*.absent","--saida",empty);
        Check(3,"resumo","--relatorio",empty);
        Check(2,"conferir","--raiz",source,"--lzma","*.pack","--lzo","*.pack");
        Check(0,"palavras","--raiz",source,"--arquivo","Museum.upk","--expandir","auto","--bytes","4");
        Check(0,"palavras","--raiz",source,"--arquivo","Voices.pack","--expandir","auto","--lzma","*.pack");
        Check(1,"palavras","--raiz",source,"--arquivo","Voices.pack","--lzma","*.pack");
        Check(1,"palavras","--raiz",source,"--arquivo","Museum.upk","--inicio","1000000");
        Check(1,"palavras","--raiz",source,"--arquivo","Museum.upk","--bytes","4097");
        Check(1,"palavras","--raiz",source,"--arquivo","*");
        Check(1,"conferir","--raiz",source,"--saida",output);
        Check(0,"conferir","--raiz",source,"--lzma","*.pack");
        Check(3,"versoes","--raiz",source,"--arquivo","*.absent");
        Check(1,"indice","--raiz",source,"--destino",Path.Combine(source,"avoid"),"--lzma","*.pack");
        Check(0,"indice","--raiz",source,"--destino",index,"--lzma","*.pack");
        Require(Check(0,"indice","--raiz",source,"--destino",index,"--lzma","*.pack").Contains("reutilizado=sim"),"Cache hit");
        Check(0,"indice","--raiz",source,"--destino",second,"--lzma","*.pack");
        Check(0,"comparar","--indice",index,"--outro",second);
        Require(Check(0,"classes","--indice",index,"--classe","texture*").Contains("Texture2D 3"),"Class totals");
        Check(3,"classes","--indice",index,"--classe","Audio*");
        string matches = Path.Combine(root,"matches.json");
        string report = Check(0,"unreal","--indice",index,"--raiz",source,"--classe","texture2d","--nome","Paint*","--limite","1","--saida",matches);
        Require(report.Contains("encontrados=3 exibidos=1") && !report.Contains("Voices.pack"),"Bounded output");
        using var hits = JsonDocument.Parse(File.ReadAllBytes(matches));
        var all = hits.RootElement.GetProperty("matches");
        Require(all.GetArrayLength()==3 && all[0].GetProperty("path").GetString()=="Museum.PaintedGlass" &&
            all[0].GetProperty("packageSha256").GetString()==PackageFiles.Digest(one),"Provenance");
        Check(0,"unreal","--indice",index,"--pacote","Museum.*","--id","1","--caminho","*.PaintedGlass");
        Check(0,"unreal","--indice",index,"--sha256",all[0].GetProperty("sha256").GetString()[..12]);
        Check(3,"unreal","--indice",index,"--id","4");
        Check(3,"unreal","--indice",index,"--nome","*Museum*");
        Check(1,"unreal","--indice",index,"--classe","*","--limite","0");
        Check(1,"unreal","--indice",index,"--id","0");
        Check(1,"unreal","--indice",index,"--sha256","bad");
        Check(1,"unreal","--indice",index,"--classe","*","--classe","Other");
        File.WriteAllBytes(one,ObjectPackage(1,11));
        Require(Check(0,"descobrir","--raiz",source).Contains("reconhecidas=2 leitorDisponivel=1"),"Recognized does not mean supported");
        Require(Check(0,"versoes","--raiz",source,"--arquivo","*.upk").Contains("indisponível"),"Identify unsupported variant");
        Check(2,"conferir","--raiz",source,"--arquivo","*.upk");
        Check(1,"indice","--raiz",source,"--destino",index,"--lzma","*.pack");
        string incomplete = Path.Combine(root,"incomplete");
        Check(1,"indice","--raiz",source,"--destino",incomplete,"--lzma","*.pack");
        Require(!File.Exists(Path.Combine(incomplete,"index.sha256")),"No complete index on unsupported variants");
        Check(1,"unreal","--indice",index,"--classe","Texture2D","--raiz",source);
        File.AppendAllText(Path.Combine(index,UnrealIndex.Key("Texture2D")+".jsonl"),"corrupt");
        Check(1,"unreal","--indice",index,"--classe","Texture2D");
        Check(1,"comparar","--indice",index,"--outro",second);
        File.AppendAllText(Path.Combine(second,"index.json")," ");
        Check(1,"classes","--indice",second);
    }

    public static int Main(string[] args) {
        try { return Run(args); }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static int Run(string[] args) {
        if (args.Length != 1 || !Path.IsPathFullyQualified(args[0]) || Path.Exists(args[0]))
            throw new ArgumentException("Provide a new absolute scratch directory.");
        Directory.CreateDirectory(args[0]);
        ArrayFindTests536();
        ResetOperands536();
        DelegateComparisonTests536();
        DelegateCallTests536();
        DefaultParameterTests536();
        OperatorAliasTests536();
        if (ReflectionBoundaryTests() != 0) return 1;
        Variants();
        Variant727();
        var s727=new byte[160];
        foreach(var pair in new[]{(0,unchecked((int)0x9e2a83c1)),(4,75<<16|727),(8,160),(16,1),(25,1),(29,160),(33,1),(41,1),(73,1),(77,1),(81,1)})
            BinaryPrimitives.WriteInt32LittleEndian(s727.AsSpan(pair.Item1),pair.Item2);
        Require(new Tables727().ReadHeader(s727) is { SummaryOffset:25,Generations:1,TableStart:160},"Exact 727 summary offsets");
        Reject(()=>new Tables727().ReadHeader(Change(s727,4,74<<16|727)),"727 neighboring licensee");
        Reject(()=>new Tables727().ReadHeader(Change(s727,73,int.MaxValue)),"727 generation bounds");
        Require(HeaderWords.Rows(new byte[]{1,0,0,0,255,255,255,255},0,8).Length==2,"Bounded diagnostic word rows");
        Reject(()=>HeaderWords.Rows(new byte[8],4,8),"Diagnostic range");
        Reject(()=>HeaderWords.Rows(new byte[8],0,4097),"Diagnostic maximum");
        Codec();
        Pixels();
        Texture536();
        Texture576(args[0]);
        Textures727();
        TextureIndex(args[0]);
        OuterPackage(args[0]);
        Steam(args[0]);
        Cli(args[0]);
        Properties(args[0]);
        SequenceConnectionTests();
        ObjectReferenceArrayTests();
        SequenceCliTests(args[0]);
        AcervoTests.Run(Directory.CreateDirectory(Path.Combine(args[0],"inventory-tests")).FullName);
        TextQueryTests(Directory.CreateDirectory(Path.Combine(args[0],"text-tests")).FullName);
        MovieSubtitleTests(args[0]);
        WaveSubtitleTests(args[0]);
        Sounds(args[0]);
        SoundGraphs(args[0]);
        StaticMeshes490();
        ExtendedMeshVariants();
        Count+=Mesh727Tests.Run();
        Count+=Mesh740Tests.Run();
        MeshQueries(args[0]);
        Extended();
        TextureThree(args[0]);
        Skin490(args[0]);
        Skin536();
        StaticMeshActor536();
        Skin576();
        ModelGeometry();
        BodyShapes();
        Skin740();
        Skin727();
        Iterator576();
        Skin887();
        AnimationKeys();
        Console.WriteLine($"UE3_TESTS PASS checks={Count}");
        return 0;
    }
}
