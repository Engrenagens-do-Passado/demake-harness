using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    sealed record Game(string Id, uint Steam, string File);
    sealed record App(uint AppId, string Path, bool Ready);
    sealed record Steam(App[] Matches);
    static void Save(string path, object item)
    {
        using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(target, item, Json);
    }
    static T Load<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? throw new InvalidDataException();
    public static int Main(string[] args)
    {
        try
        {
            if (args is ["--help"] or ["-h"]) { Console.WriteLine(Help); return 0; }
            if (args is ["--test"]) { Tests(); return 0; }
            if (args is ["x360-table", var tree, var tsv]) return XenonTable(tree, tsv);
            if (args is ["x360-probe", var media, var filterName, var probe]) return RareInspect(media, filterName, probe);
            if (args is ["x360-rare", var rare, var inventory, .. var packages]) return RareCatalog(rare, inventory, packages);
            if (args is ["x360-pairs", var pairDisc, var pairDir, .. var pkgs]) return RareSamples(pairDisc, pairDir, pkgs);
            if (args is ["x360-rare-export", var rareSource, var rareOutput, .. var rareSelection]) return RareExport(rareSource, rareOutput, rareSelection);
            if (args is ["x360-disc", var disc, var directory, .. var maps]) return XenonDisc(disc, directory, maps);
            if (args is ["x360-target", var binary, var manifest]) return XenonTarget(binary, manifest);
            if (args is ["x360-xenia", var xeniaReceipt, var xeniaModule, var xeniaInput, var xeniaOutput])
                return ImportXenia(xeniaReceipt, xeniaModule, xeniaInput, xeniaOutput);
            if (args is ["x360-matching", var kit, var receipt, var image, var title, var matchingFolder])
                return XenonMatching(kit, receipt, image, title, matchingFolder);
            if (args is ["x360-revision", var revReceipt, var revImage, var sumsPath, var objectPath, var revResult])
                return XenonRevision(revReceipt, revImage, sumsPath, objectPath, revResult);
            if (args is ["x360-images", var imageDisc, var imageOutput]) return XenonImages(imageDisc, imageOutput);
            if (args is ["x360-code", var target, var startVa, var bytes, var codeDir, .. var providers])
                return XenonCode(target, startVa, bytes, codeDir, providers);
            if (args is ["follow", var fk, var fc, var fb, var from, var to, var fo]) return Follow(fk, fc, fb, from, to, fo);
            if (args is ["scene", var sp, var sm, var sq, var so]) return Scene(sp, sm, sq, so);
            if (args is ["dispatch", var dtool, var material, var query, var targetsDir]) return Dispatch(dtool, material, query, targetsDir);
            if (args is ["lift", var provider, var records, var measured, var dest]) return Lift(provider, records, measured, dest);
            if (args is ["measure", var inputCatalog, var raw, var reports]) return MeasureAll(inputCatalog, raw, reports);
            if (args is ["links", var mode, var cli, var scanned, var samples, var recipes, var storage] && mode is "check" or "collect")
                return Links(cli, scanned, samples, recipes, storage, mode == "check");
            if (args is ["independent", var rs, var model, var picks, var answer]) return Independent(rs, model, picks, answer);
            if (args is ["compare", var oldRun, var freshRun, var record]) return RepeatBatch(oldRun, freshRun, record);
            if (args is ["decomp-compare", var leftIndex, var rightIndex, var resultDir, .. var inputs])
                return CompareDecompilers(leftIndex, rightIndex, resultDir, inputs);
            if (args is ["reko", var reko, var dbPath, var proofPath, var slices, .. var addresses]) return SliceCheck(reko, dbPath, proofPath, slices, addresses);
            if (args is ["browse", var analysis, var guide, var page]) return Browse(analysis, guide, page);
            if (args is ["archive", var archivePlan, var receive]) return Archive(archivePlan, receive);
            if (args is ["verify", var rootPath]) { CheckMembers(rootPath, Path.Combine(rootPath, "files.json")); return 0; }
            if (args is ["class", var catalogReport, var cls]) return FindClass(catalogReport, cls);
            if (args is ["refs", var info, .. var targets]) return Refs(info, targets);
            if (args is ["view", var sourceFile, var va, var count]) return View(sourceFile, va, count);
            if (args is ["collect", var kuna, var source, var plan, var folder]) return Collect(kuna, source, plan, folder);
            if (args is ["catalog", var gamesFile, var library, var gears, var output])
            {
                if (Path.Exists(output) || !Path.IsPathFullyQualified(output)) throw new ArgumentException("Use a new absolute report location.");
                var games = Load<Game[]>(gamesFile);
                var steam = Load<Steam>(library);
                Directory.CreateDirectory(output);
                foreach (var game in games)
                {
                    if (!IdOk(game.Id)) throw new InvalidDataException("Invalid catalog id.");
                    string root = game.Steam == 0 ? gears : steam.Matches.Single(m => m.AppId == game.Steam && m.Ready).Path;
                    var file = Path.GetFullPath(game.File, root);
                    if (!file.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                        !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Invalid local game catalog path.");
                    var result = MenuIndex.Read(game.Id, file);
                    Save(Path.Combine(output, game.Id + ".json"), result);
                    Console.WriteLine($"{game.Id} {result.Machine} base=0x{result.ImageBase:x} names={result.Names.Length} pairs={result.Pairs.Length} runs={result.Pairs.Count(x => x.ConsecutivePairs >= 3)}");
                }
                return 0;
            }
            if (args is ["fields", var fieldCatalog, var fieldQuery, var fieldOutput])
                return Fields(fieldCatalog, fieldQuery, fieldOutput);
            if (args is ["controls", var gameIndex, var queryPath, var destination])
                return Controls(gameIndex, queryPath, destination);
            if (args is ["show", var report, var filter])
            {
                var data = Load<Findings>(report);
                var re = new Regex(filter, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
                int hits = 0;
                foreach (var name in data.Names.Where(n => re.IsMatch(n.Name)))
                {
                    var rows = data.Registrations().Where(p => p.NameRva == name.Rva).ToArray();
                    var proof = string.Join(", ", rows.Select(p => $"table=0x{data.ImageBase + p.EntryRva:x} code=0x{data.ImageBase + p.ProcedureRva:x} run={p.ConsecutivePairs}"));
                    Console.WriteLine($"0x{data.ImageBase + name.Rva:x} {name.Name} {proof}");
                    if (++hits >= 75) break;
                }
                return 0;
            }
            throw new ArgumentException(Help);
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    const string Help = """
MenuCode | static menu analysis
  --test
  x360-table <output-root> <new-tsv>
  x360-disc <iso> <new-folder> [map-basename ...]
  x360-target <iso|xex|ppc-pe> <new-json>
  x360-xenia <target-receipt.json> <module> <annotated-hir-directory> <new-folder>
  x360-matching <kit.zip> <target-receipt.json> <iso|xex> <title> <fresh-revision-folder>
  x360-revision <target-receipt.json> <iso|xex> <build.sha1> <reference-xex-path> <new-report.json>
  x360-images <iso> <new-folder>
  x360-probe <iso> <path-substring> <new-json>
  x360-rare <iso> <new-json> [package-basename ...]
  x360-pairs <iso> <new-folder> <package-basename> ...
  x360-rare-export <iso> <new-folder> [package-basename ...]
  x360-code <target-json> <hex-va> <byte-count> <new-folder> [powerpc-eabi-objdump]
  catalog <game-list> <installation-list> <classic-root> <new-catalog>
  fields <catalog> <query-json> <new-folder>
  controls <game-index> <query-json> <new-catalog>
  show <game-index> <menu-name-regex>
  class <game-index> <class-from-registration>
  refs <game-index> <hex-target> ...
  view <game-index> <hex-data-address> <pointer-count>
  collect <kuna> <catalog> <plan> <new-listings>
  measure <catalog> <listings> <new-wrappers>
  lift <kuna> <catalog> <wrappers-or-targets> <new-results>
  links check|collect <kuna> <catalog> <wrappers> <recipes> <new-targets>
  follow <kuna> <catalog> <bodies-json> <from-va> <to-va> <new-folder>
  scene <kuna> <analysis> <query> <new-targets>
  dispatch <kuna> <analysis> <query> <new-targets>
  compare <earlier-analysis> <latest-analysis> <new-report>
  decomp-compare <left-index.json> <right-index.json> <new-folder> <elf32> [additional-elf32 ...]
  independent <rsleigh> <analysis> <selection> <new-results>
  reko <reko> <catalog> <verified-bodies> <new-scratch> <hex-entry> ...
  browse <analysis> <guide> <new-html>
  archive <report-selection> <new-local-folder>
  verify <archived-folder>
Supply absolute paths in local private storage. No game process is started.
""";

    static void Tests()
    {
        int n = 0;
        void Check(bool ok) { if (!ok) throw new Exception("Synthetic check failed at " + n); n++; }
        foreach (int width in new[] { 4, 8 })
        {
            var buffer = new byte[1024];
            Segment[] sections = [new("func", 0x1000, 0, 128, true, false), new("names", 0x2000, 128, 896, false, true)];
            ulong start = width == 4 ? 0x400000UL : 0x140000000UL;
            void Write(int at, uint rva)
            {
                if (width == 4) BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(at), checked((uint)(start + rva)));
                else BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(at), start + rva);
            }
            Encoding.Unicode.GetBytes("intScreenexecPressStart").CopyTo(buffer, 128);
            Encoding.ASCII.GetBytes("OtherName").CopyTo(buffer, 228);
            Encoding.ASCII.GetBytes("ButtonPressed").CopyTo(buffer, 328);
            for (int i = 0; i < 3; i++)
            {
                Write(512 + i * width * 2, (uint)(0x2000 + 100 * i));
                Write(512 + i * width * 2 + width, (uint)(0x1000 + 10 * i));
            }
            var (names, rows) = MenuIndex.Analyze(buffer, start, width, sections);
            Check(names.Length == 2); Check(rows.Length == 2);
            Check(rows[0].ConsecutivePairs == 3 && rows[1].ConsecutivePairs == 3);
            Check(rows[0].ProcedureRva == 0x1000 && rows[1].ProcedureRva == 0x1014);
            Check(rows[0].NameRva == 0x2000 && rows[1].NameRva == 0x20c8);
            Write(0, 0x2000); Write(width, 0x1000);
            Check(MenuIndex.Analyze(buffer, start, width, [sections[0] with { Data = true }, sections[1]]).Item2.Length == 2);
            Write(512 + width, 0x2300);
            Check(MenuIndex.Analyze(buffer, start, width, sections).Item2.Length == 1);
            try { MenuIndex.Analyze(buffer, start, width, [new("bad", 0xff, 999, 33, false, true)]); Check(false); }
            catch (InvalidDataException) { Check(true); }
        }
        ControlTests(Check);
        FieldTests(Check);
        InitializerTests(Check);
        FlowTests(Check);
        LiftTests(Check);
        PaddingTests(Check);
        LinkTests(Check);
        SwitchTests(Check);
        ProofTests(Check);
        IndependentTests(Check);
        BrowseTests(Check);
        SceneTests(Check);
        DispatchTests(Check);
        BodyIntegrityTests(Check);
        XenonLiftTests(Check);
        XeniaTests(Check);
        XenonTests(Check);
        MatchingTests(Check);
        DecompComparisonTests(Check);
        XenonCatalogTests(Check);
        RareTextureTests(Check);
        RareModelTests(Check);
        RareAnimationTests(Check);
        RareSkinTests(Check);
        RarePackageTests(Check);
        Console.WriteLine($"MENU_CODE_TESTS PASS checks={n}");
    }
}
