using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    const string MatchingKitHash = "491174fd98552dfdf22808ff972c06d9b988f81ac33333f7e17edbfcc6175330";

    static JsonObject MatchingTemplate(string path)
    {
        using var file = File.OpenRead(path);
        if (Convert.ToHexStringLower(SHA256.HashData(file)) != MatchingKitHash)
            throw new InvalidDataException("Unexpected matching kit revision. Review CODEX.md and schema before updating.");
        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        const string prefix = "Helengine-X360-Matching-Decomp/";
        ZipArchiveEntry Entry(string name) => zip.Entries.Single(e => e.FullName == prefix + name);
        using var sums = new StreamReader(Entry("SHA256SUMS").Open());
        var seen = new HashSet<string>();
        while (sums.ReadLine() is string line)
        {
            string[] fields = line.Split("  ", StringSplitOptions.None);
            if (fields.Length != 2 || !seen.Add(fields[1])) throw new InvalidDataException("Invalid SHA256SUMS.");
            using var part = Entry(fields[1]).Open();
            if (Convert.ToHexStringLower(SHA256.HashData(part)) != fields[0])
                throw new InvalidDataException("Kit member mismatch: " + fields[1]);
        }
        if (seen.Count != zip.Entries.Count-1 || !seen.Contains("target.template.json"))
            throw new InvalidDataException("Incomplete checksum list.");
        using var template = Entry("target.template.json").Open();
        return JsonNode.Parse(template)!.AsObject();
    }

    static void PopulateRevision(JsonObject document, string game, XenonImage previous, XenonImage current)
    {
        if (string.IsNullOrWhiteSpace(game) || string.IsNullOrEmpty(current.TitleIdHex) ||
            string.IsNullOrEmpty(current.MediaIdHex) || string.IsNullOrEmpty(current.VersionHex))
            throw new InvalidDataException("An identified XEX revision is required.");
        if (previous.Sha256 != current.Sha256 || previous.Size != current.Size ||
            previous.TitleIdHex != current.TitleIdHex || previous.MediaIdHex != current.MediaIdHex ||
            previous.VersionHex != current.VersionHex || previous.Encryption != current.Encryption ||
            previous.Compression != current.Compression)
            throw new InvalidDataException("Revision differs from the original receipt.");
        if (document["schema_version"]?.GetValue<int>() != 1 || document["platform"]?.GetValue<string>() != "xbox360" ||
            document["functions"]?.AsArray().Count != 0 || document["function_template"]?["status"]?.GetValue<string>() != "unverified")
            throw new InvalidDataException("Expected a clean Xbox 360 template.");
        document["game"] = game;
        document["title_id_hex"] = current.TitleIdHex;
        document["media_id_hex"] = current.MediaIdHex;
        document["build_id"] = "xex-version-" + current.VersionHex;
        document["xex_sha256"] = current.Sha256;
    }

    static int XenonMatching(string kit, string receipt, string image, string game, string output)
    {
        var document = MatchingTemplate(kit);
        var previous = Load<XenonImage>(receipt);
        var current = ReadXenon(image,previous.Sha256).Info;
        PopulateRevision(document,game,previous,current);
        NewFolder(output);
        Save(Path.Combine(output,"target.json"),document);
        Save(Path.Combine(output,"evidence.json"),new {
            kitSha256 = MatchingKitHash, template = "target.template.json", reader = "MenuCode x360-matching",
            receiptSha256 = Hash(receipt), current.TitleIdHex, current.MediaIdHex, current.VersionHex,
            current.Sha256, current.Size, current.DiscOffset, current.Encryption, current.Compression,
            executableSections = current.Sections.Length, stage = "P1", status = "unverified",
            independentlyVerifiedXexHash = true, matchedFunctions = 0, functionCount = (int?)null,
            matchedBytes = 0, codeBytes = (int?)null, gameplayEvidence = Array.Empty<string>(),
            next = current.Encryption != 0 || current.Compression != 0
                ? "Metadata only. Require separately supplied readable code from this revision and matching build evidence."
                : "Inspect function boundaries and target object evidence before comparing candidates."
        });
        Console.WriteLine($"{game} {current.TitleIdHex}/{current.MediaIdHex} version={current.VersionHex} verified SHA-256={current.Sha256} unverified functions");
        return 0;
    }

    static string PublishedXexHash(IEnumerable<string> lines, string name)
    {
        if (!name.EndsWith(".xex", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Select a specific XEX record.");
        var records = lines.Where(line => line.Length > 42 && line[40] == ' ' &&
            line[41] is ' ' or '*' && line[42..] == name).ToArray();
        if (records.Length != 1 || !records[0][..40].All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Expected exactly one SHA-1 record for the selected XEX.");
        return records[0][..40].ToLowerInvariant();
    }

    static int XenonRevision(string receipt, string image, string checksums, string name, string output)
    {
        var expected = Load<XenonImage>(receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(expected.Sha256);
        var (actual, bytes) = ReadXenon(image,expected.Sha256);
        if (actual.TitleIdHex != expected.TitleIdHex || actual.MediaIdHex != expected.MediaIdHex ||
            actual.VersionHex != expected.VersionHex || actual.Size != expected.Size)
            throw new InvalidDataException("XEX identification changed.");
        var list = File.ReadAllBytes(checksums);
        var published = PublishedXexHash(System.Text.Encoding.UTF8.GetString(list).TrimStart('\uFEFF')
            .Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries),name);
        // SHA-1 is only the reference project's file identifier. The local receipt is pinned by SHA-256.
        string local = Convert.ToHexStringLower(SHA1.HashData(bytes));
        bool same = local == published;
        Save(output,new { actual.TitleIdHex,actual.MediaIdHex,actual.VersionHex,actual.Sha256,
            checksumsSha256 = Convert.ToHexStringLower(SHA256.HashData(list)),referencePath=name,
            publishedSha1=published,localSha1=local,samePublishedDigest=same,
            status="unverified",symbolsImported=false,offsetsImported=false });
        Console.WriteLine($"published={published} local={local} samePublishedDigest={same}");
        return same ? 0 : 2;
    }

    static void MatchingTests(Action<bool> check)
    {
        string sum = new string('a',40);
        string line = sum+"  orig/a.xex";
        check(PublishedXexHash([line,sum+"  orig/a.pdb"],"orig/a.xex")==sum);
        check(PublishedXexHash([sum+" *orig/a.xex"],"orig/a.xex")==sum);
        foreach(string[] invalid in new[] {new[]{line,line},new[]{line.Replace("a.xex","b.xex")},new[]{"z"+line[1..]}})
        {
            try { PublishedXexHash(invalid,"orig/a.xex"); check(false); }
            catch (InvalidDataException) { check(true); }
        }
        var sample = new XenonImage("file",new string('a',64),0,512,0,0,"00000001","00000002","00000003",1,2,[]);
        var empty = JsonNode.Parse("""{"schema_version":1,"platform":"xbox360","function_template":{"status":"unverified"},"functions":[]}""")!.AsObject();
        var result = empty.DeepClone().AsObject();
        PopulateRevision(result,"sample",sample,sample);
        check(result["xex_sha256"]!.GetValue<string>() == sample.Sha256 && result["functions"]!.AsArray().Count == 0);
        check(result["media_id_hex"]!.GetValue<string>() == "00000002" && result["build_id"]!.GetValue<string>() == "xex-version-00000003");
        foreach (var bad in new[] {sample with {Sha256 = new string('b',64)},sample with {MediaIdHex="00000004"},
            sample with {VersionHex=null},sample with {Encryption=0}})
        {
            try { PopulateRevision(empty,"sample",sample,bad); check(false); }
            catch (InvalidDataException) { check(true); }
        }
        result["functions"]!.AsArray().Add("foreign");
        try { PopulateRevision(result,"sample",sample,sample); check(false); }
        catch (InvalidDataException) { check(true); }
    }
}
