using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record DecompTool(string Tool, string Version, string IndexSha256);
    sealed record DecompSite(string Address, string Reason, DecompInstruction? Left, DecompInstruction? Right);
    sealed record DecompPair(string Name, string Address, string Architecture, string State,
        DecompListing? Left, DecompListing? Right, int SameEncoding, int SameEncodingBytes,
        int LoadedDifferences, int MnemonicChanges, int CommonTargets, int LoadedTargetChanges,
        int Conflicts, bool? SamePseudocodeFile, DecompSite[] Review);

    static (DecompTool Tool, Dictionary<DecompKey, DecompListing> Data) DecompLoad(
        string path, IReadOnlyDictionary<string, DecompElf> images)
    {
        string dir = Path.GetDirectoryName(path)!;
        byte[] raw = File.ReadAllBytes(path);
        using var stream = new MemoryStream(raw, false);
        var index = JsonSerializer.Deserialize<DecompIndex>(stream, Json) ?? throw new InvalidDataException("Missing tool index.");
        if (string.IsNullOrWhiteSpace(index.Tool) || string.IsNullOrWhiteSpace(index.Version) || index.Functions == null)
            throw new InvalidDataException("Expected a versioned tool index.");
        var rows = new Dictionary<DecompKey, DecompListing>();
        foreach (var r in index.Functions)
        {
            if (!images.TryGetValue(r.BinarySha256, out var elf))
                throw new InvalidDataException($"No supplied ELF matches the index for {r.Name}.");
            var listing = DecompRead(r, elf, DecompText(dir, r.AssemblyFile, r.AssemblySha256),
                DecompText(dir, r.PseudocodeFile, r.PseudocodeSha256));
            if (!rows.TryAdd(new(elf.Sha256, ParseDecompVa(r.Address)), listing))
                throw new InvalidDataException($"Duplicate function VA on {r.Name}.");
        }
        return (new(index.Tool, index.Version, Convert.ToHexStringLower(SHA256.HashData(raw))), rows);
    }

    static DecompPair DecompJoin(DecompListing? left, DecompListing? right)
    {
        var symbol = (left ?? right ?? throw new ArgumentException("At least one listing is required.")).Source;
        int exact = 0, bytes = 0, loaded = 0, mnemonics = 0, targets = 0, loadedTargets = 0, conflicts = 0;
        var review = new List<DecompSite>();
        bool? sameText = null;
        string state;
        if (left == null || right == null) state = left == null ? "left-missing" : "right-missing";
        else if (left.Source.Size != right.Source.Size) state = "different-span";
        else if (left.Instructions.Count == 0 || right.Instructions.Count == 0) state = "assembly-missing";
        else
        {
            foreach (uint va in left.Instructions.Keys.Union(right.Instructions.Keys).Order())
            {
                var a = left.Instructions.GetValueOrDefault(va);
                var b = right.Instructions.GetValueOrDefault(va);
                string? reason = null;
                if (a == null || b == null) { conflicts++; reason = "one-listing-only"; }
                else if (a.Invalid || b.Invalid) { conflicts++; reason = "outside-file-and-relocations"; }
                else if (a.Bytes.Length != b.Bytes.Length) { conflicts++; reason = "instruction-boundary"; }
                else if (a.Slot != null && b.Slot != null && a.Bytes != b.Bytes)
                {
                    conflicts++;
                    reason = "different-loaded-values";
                }
                else
                {
                    bool operand = a.Bytes != b.Bytes;
                    if (operand) { loaded++; reason = "elf-relocation"; }
                    else { exact++; bytes += a.Bytes.Length / 2; }
                    if (a.Mnemonic != b.Mnemonic)
                    {
                        mnemonics++;
                        reason ??= "mnemonic";
                    }
                    if (a.Target != null || b.Target != null)
                    {
                        if (a.Target == b.Target) targets++;
                        else if (operand && a.Target != null && b.Target != null) loadedTargets++;
                        else { conflicts++; reason = "different-direct-target"; }
                    }
                }
                if (reason != null) review.Add(new(DecompVa(va), reason, a, b));
            }
            if (left.PseudocodeLines != 0 && right.PseudocodeLines != 0)
                sameText = string.Equals(left.Source.PseudocodeSha256, right.Source.PseudocodeSha256,
                    StringComparison.OrdinalIgnoreCase);
            state = conflicts != 0 ? "listing-conflict" : sameText == null ? "pseudocode-missing" : "compared";
        }
        return new(symbol.Name, DecompVa(ParseDecompVa(symbol.Address)), symbol.Architecture, state, left, right,
            exact, bytes, loaded, mnemonics, targets, loadedTargets, conflicts, sameText, review.ToArray());
    }

    static object DecompTotals(IGrouping<string, DecompPair> group)
    {
        var rows = group.Where(p => p.State == "compared").ToArray();
        static int? Unmodeled(IEnumerable<int?> values) => values.Any() && values.All(n => n != null) ? values.Sum() : null;
        return new
        {
            architecture = group.Key, compared = rows.Length, incomplete = group.Count() - rows.Length,
            selectedBytes = rows.Sum(p => p.Left!.Source.Size),
            listedBytes = rows.Sum(p => p.Left!.ListedBytes),
            instructions = rows.Sum(p => p.Left!.Instructions.Count),
            sameEncoding = rows.Sum(p => p.SameEncoding), loadedDifferences = rows.Sum(p => p.LoadedDifferences),
            leftUnmodeled = Unmodeled(rows.Select(p => p.Left!.Source.UnmodeledInstructions)),
            rightUnmodeled = Unmodeled(rows.Select(p => p.Right!.Source.UnmodeledInstructions))
        };
    }

    static int CompareDecompilers(string left, string right, string folder, string[] inputs)
    {
        if (inputs.Length == 0 || !inputs.Append(left).Append(right).All(Path.IsPathFullyQualified))
            throw new ArgumentException("Supply both indexes and their ELF32 files by absolute path.");
        var images = inputs.Select(p => new DecompElf(File.ReadAllBytes(p))).ToDictionary(x => x.Sha256, StringComparer.OrdinalIgnoreCase);
        var (a, first) = DecompLoad(left, images);
        var (b, second) = DecompLoad(right, images);
        if (a.IndexSha256 == b.IndexSha256) throw new InvalidDataException("Select two independent indexes.");
        var pairs = first.Keys.Union(second.Keys).Select(key =>
            DecompJoin(first.GetValueOrDefault(key), second.GetValueOrDefault(key))).ToArray();
        if (pairs.Length == 0) throw new InvalidDataException("No function evidence in either index.");
        int compared = pairs.Count(p => p.State == "compared");
        int exact = pairs.Sum(p => p.SameEncoding);
        int loaded = pairs.Sum(p => p.LoadedDifferences);
        int conflicts = pairs.Sum(p => p.Conflicts);
        var report = new
        {
            left = a, right = b,
            scope = "Static ELF32 evidence at identical file hash and VA. No behavioural or source equivalence established.",
            totalsByArchitecture = pairs.GroupBy(p => p.Architecture.ToLowerInvariant()).Select(DecompTotals),
            compared, incomplete = pairs.Length - compared, sameEncoding = exact,
            sameEncodingBytes = pairs.Sum(p => p.SameEncodingBytes),
            loadedDifferences = loaded, conflicts,
            mnemonicChanges = pairs.Sum(p => p.MnemonicChanges), commonTargets = pairs.Sum(p => p.CommonTargets),
            loadedTargetChanges = pairs.Sum(p => p.LoadedTargetChanges),
            functions = pairs
        };
        NewFolder(folder);
        Save(Path.Combine(folder, "comparison.json"), report);
        using (var output = File.Open(Path.Combine(folder, "review.html"), FileMode.CreateNew, FileAccess.Write))
        using (var writer = new StreamWriter(output, new UTF8Encoding(false))) DecompReview(writer, a, b, pairs);
        Console.WriteLine($"{a.Tool}/{b.Tool} compared={compared}/{pairs.Length} same_encoding={exact} " +
            $"relocated={loaded} conflicts={conflicts} targets={report.commonTargets} relocated_targets={report.loadedTargetChanges}");
        return compared == pairs.Length ? 0 : 2;
    }
}
