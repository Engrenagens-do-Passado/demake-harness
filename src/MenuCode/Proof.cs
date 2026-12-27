using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record Part(string Source, string Prefix, string[] Paths, string? Receipt = null);
    sealed record Member(string Relative, string Sha256, long Bytes);
    sealed record MemberData(string? Relative, string? Path, string Sha256, long? Bytes, long? Length, string? File = null);
    sealed record MemberList(MemberData[] Files);
    sealed record Bundle(Member[] Files);
    static Member ReadItem(MemberData item)
    {
        var names = new[] { item.Relative, item.Path, item.File }.OfType<string>().Distinct().ToArray();
        if (names.Length != 1 || string.IsNullOrWhiteSpace(names[0]) ||
           item.Bytes.HasValue && item.Length.HasValue && item.Bytes != item.Length)
            throw new InvalidDataException("Ambiguous or missing report fields.");
        var length = item.Bytes ?? item.Length ?? throw new InvalidDataException("Missing byte count.");
        if (length < 0 || !Regex.IsMatch(item.Sha256, @"\A[0-9a-fA-F]{64}\z"))
            throw new InvalidDataException("Malformed report entry.");
        return new(names[0], item.Sha256, length);
    }
    static bool ReportType(string name) => ArchiveFormats.Contains(Path.GetExtension(name)) ||
        name.EndsWith(".cs.source", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".csproj.source", StringComparison.OrdinalIgnoreCase);
    static Bundle ReadManifest(string path)
    {
        var raw = Load<MemberList>(path);
        return new Bundle(raw.Files.Select(ReadItem).ToArray());
    }
    static readonly HashSet<string> ArchiveFormats = new(StringComparer.OrdinalIgnoreCase) {
        ".json",".csx",".c",".h",".cs",".csproj",".txt",".log",".stderr",".md",".asm",".csv",".tsv",".html",".ndjson",".jsonl",".slnx",".disasm",".dis",".uc",".as"
    };
    static string Under(string root, string relative)
    {
        if (!Path.IsPathFullyQualified(root) || string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)
            || relative.Split('/', '\\').Any(p => p is "" or "." or ".." || p.Contains(':')))
            throw new InvalidDataException("Expected a relative report member.");
        string name = Path.GetFullPath(relative, root);
        if (!name.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Path escapes report.");
        return name;
    }
    static string SanitizeRelative(string root, string file)
    {
        var rel = Path.GetRelativePath(root, file);
        var mapped = Under(root, rel);
        if (!ReportType(rel)) throw new InvalidDataException($"Non-report member: {rel}");
        string? cursor = mapped;
        while (cursor != null && !cursor.Equals(Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
        {
            if ((File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Reparse point in report.");
            cursor = Path.GetDirectoryName(cursor);
        }
        return rel;
    }
    static void CheckMembers(string root, string file)
    {
        var bundle = ReadManifest(file);
        if (bundle.Files.Length == 0 || bundle.Files.DistinctBy(x => x.Relative, StringComparer.OrdinalIgnoreCase).Count() != bundle.Files.Length)
            throw new InvalidDataException("Empty or duplicate manifest.");
        long size = 0;
        foreach (var member in bundle.Files)
        {
            var p = Under(root, member.Relative);
            SanitizeRelative(root, p);
            if (new FileInfo(p).Length != member.Bytes || !Hash(p).Equals(member.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 or length mismatch: " + p);
            size += member.Bytes;
        }
        Console.WriteLine($"CHECKED {bundle.Files.Length} files {size} bytes {file}");
    }
    static int Archive(string plan, string output)
    {
        var selected = new SortedDictionary<string, (string File, Member Info)>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in Load<Part[]>(plan))
        {
            if (!Path.IsPathFullyQualified(part.Source) || !Directory.Exists(part.Source) || !IdOk(part.Prefix))
                throw new InvalidDataException("Invalid source or output group.");
            IEnumerable<string> chosen = part.Paths;
            if (part.Receipt != null)
            {
                var proof = Under(part.Source, part.Receipt);
                CheckMembers(part.Source, proof);
                chosen = chosen.Concat(ReadManifest(proof).Files.Select(f => f.Relative)).Append(part.Receipt).Distinct(StringComparer.OrdinalIgnoreCase);
            }
            foreach (var relative in chosen)
            {
                var item = Under(part.Source, relative);
                IEnumerable<string> files = Directory.Exists(item)
                    ? Directory.EnumerateFiles(item, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint })
                    : [item];
                foreach (var source in files)
                {
                    var name = Path.Combine(part.Prefix, SanitizeRelative(part.Source, source));
                    selected.Add(name, (source, new Member(name, Hash(source), new FileInfo(source).Length)));
                }
            }
        }
        if (selected.Count == 0) throw new InvalidDataException("No files.");
        NewFolder(output);
        foreach (var row in selected.Values)
        {
            var target = Under(output, row.Info.Relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(row.File, target, false);
        }
        var manifest = Path.Combine(output, "files.json");
        Save(manifest, new Bundle(selected.Values.Select(r => r.Info).ToArray()));
        CheckMembers(output, manifest);
        return 0;
    }
    static void ProofTests(Action<bool> check)
    {
        var path = Path.GetFullPath(Environment.CurrentDirectory);
        var row = new MemberData(null, null, new string('0', 64), 14, null, "m.cs");
        check(ReadItem(row).Relative == "m.cs");
        check(ReadItem(row with { File = null, Path = "n.log" }).Relative == "n.log");
        foreach (var bad in new[] { row with { Relative = "n.txt" }, row with { Length = 9 }, row with { Bytes = -1 }, row with { Sha256 = "abc" }, row with { File = null } })
        { try { ReadItem(bad); check(false); } catch (InvalidDataException) { check(true); } }
        check(ReportType("a.cs.source") && ReportType("a.csproj.source"));
        check(!ReportType("a.bin.source") && !ReportType("b.dll") && !ReportType("game.exe"));
        check(Under(path, "alpha/index.json") == Path.Combine(path, "alpha", "index.json"));
        foreach (string invalid in new[] { "../a", "./a", "data/../file.json", "/absolute", "file:alt", "a//b", "" })
        {
            try { Under(path, invalid); check(false); } catch (InvalidDataException) { check(true); }
        }
    }
}
