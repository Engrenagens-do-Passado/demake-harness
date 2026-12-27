using System.Text.Json;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record RsFile(string Sha256);
    sealed record RsOp(string Address, string Bytes, string Disassembly);
    sealed record RsIdentity(string Address, int Size);
    sealed record RsText(string? Text, bool Truncated, string? Confidence);
    sealed record RsCard(string Schema, string Status, RsFile File, RsIdentity Function, RsOp[] Instructions, RsText? Pseudocode, string[] Warnings);
    sealed record Review(string Game, string Name, ulong Entry, int OriginalBytes, int DetectedBytes, int VerifiedInstructions,
        int ExpectedInstructions, bool PseudocodeTruncated, string? Confidence, string[] Warnings, string Sha256);
    static int Agree(Body b, RsOp[] ops)
    {
        var actual = ops.ToDictionary(x => Va(x.Address));
        int verified = 0;
        foreach (var i in b.Instructions)
        {
            if (!actual.TryGetValue(i.Address, out var row)) continue;
            if (!row.Bytes.Equals(i.Bytes, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Disassembly disagreement: " + i.Address);
            verified++;
        }
        return verified;
    }
    static int Independent(string provider, string models, string selection, string output)
    {
        if (!Path.IsPathFullyQualified(provider) || Path.GetFileName(provider) is not ("rsleigh.exe" or "rsleigh"))
            throw new InvalidDataException("Expected a local rsleigh CLI.");
        var plan = Load<Dictionary<string, string[]>>(selection);
        NewFolder(output);
        var report = new List<Review>();
        var missing = new Dictionary<string, string>();
        var providerHash = Hash(provider);
        foreach (var (id, addresses) in plan)
        {
            var game = Verified(Under(models, "catalog"), id);
            var proofs = Load<FlowBatch>(Under(models, $"targets/{id}/bodies.json"));
            if (proofs.Sha256 != game.Sha256) throw new InvalidDataException("Wrong comparison build.");
            byte[] bytes = File.ReadAllBytes(game.Path);
            var loc = Under(output, id);
            NewFolder(loc);
            foreach (ulong a in addresses.Select(Va).Distinct())
            {
                var b = proofs.Bodies.Single(x => x.Start == a);
                VerifyBody(b, game, bytes);
                var file = Under(loc, a.ToString("x") + ".json");
                string[] args = [game.Path,H(a),"--card","--json","--decompile","--pcode","--analysis-cache",Under(output,"cache"),
                    "--max-decode-instructions",Math.Max(40,b.Instructions.Length+6).ToString(),"--max-ssa-work","5000000"];
                Save(file + ".args.json", args);
                try { Tool(provider, args, file, 80); }
                catch (IOException ex) when (File.Exists(file) && new FileInfo(file).Length != 0)
                {
                    using var detail = JsonDocument.Parse(File.ReadAllText(file));
                    if (!detail.RootElement.TryGetProperty("diagnostics", out var diagnostics) || diagnostics.GetArrayLength() == 0) throw;
                    var reason = diagnostics[0].GetProperty("code").GetString() ?? "unknown";
                    Console.Error.WriteLine($"{b.Name} {reason}: {ex.Message}");
                    missing.Add(b.Name, reason);
                    continue;
                }
                var result = Load<RsCard>(file);
                if (result.Schema != "rsleigh.card/v2" || result.Status != "ok" || result.File.Sha256 != game.Sha256 || Va(result.Function.Address) != b.Start)
                    throw new InvalidDataException("Unexpected rsleigh function or schema.");
                var n = Agree(b, result.Instructions);
                report.Add(new Review(game.Id, b.Name, b.Start, b.Size, result.Function.Size, n, b.Instructions.Length,
                    result.Pseudocode?.Truncated ?? true, result.Pseudocode?.Confidence, result.Warnings, Hash(file)));
                Console.WriteLine($"{b.Name} verified={n}/{b.Instructions.Length} known={b.Size} detected={result.Function.Size}");
            }
        }
        Save(Under(output, "summary.json"), new { providerHash, report, missing });
        return missing.Count == 0 && report.Count > 0 && report.All(x => x.ExpectedInstructions == x.VerifiedInstructions && !x.PseudocodeTruncated) ? 0 : 2;
    }
    static int RepeatBatch(string earlier, string latest, string file)
    {
        var rows = new List<Reproduction>();
        var plans = Load<Dictionary<string, string[]>>(Under(earlier, "plan.json"));
        foreach (var (id, names) in plans)
        {
            if (!IdOk(id)) throw new InvalidDataException(id);
            foreach (var kind in new[] { "entry-code", "impl-code" })
            {
                var a = Under(earlier, kind + "/" + id); var b = Under(latest, kind + "/" + id);
                var left = Load<Status>(Under(a, "index.json")); var right = Load<Status>(Under(b, "index.json"));
                if (left.Game != id || right.Game != id || left.ImageSha256 != right.ImageSha256 || left.KunaSha256 != right.KunaSha256 ||
                    left.LogSha256 != Hash(Under(a, "kuna.json")) || right.LogSha256 != Hash(Under(b, "kuna.json"))) throw new InvalidDataException("Comparison inputs changed.");
                if (kind == "entry-code" && !left.Routines.Select(x => x.Label).Order().SequenceEqual(names.Order())) throw new InvalidDataException("Incomplete batch.");
                foreach (var l in left.Routines)
                {
                    var r = right.Routines.Single(x => x.Entry == l.Entry);
                    var pathA = Under(a, l.File!); var pathB = Under(b, r.File!);
                    if (Hash(pathA) != l.Sha256 || Hash(pathB) != r.Sha256) throw new InvalidDataException("File hash mismatch.");
                    bool sameInput = l.Bytes == r.Bytes;
                    string sa = File.ReadAllText(pathA); string sb = File.ReadAllText(pathB);
                    // A shared one-byte return is labeled with the first route in each batch.
                    bool sameCode = sa == sb || (l.Bytes == 1 && l.Label != r.Label && sa.Replace(l.Label, r.Label, StringComparison.Ordinal) == sb);
                    rows.Add(new(id, kind, l.Label, l.Entry, sameInput, sameCode));
                }
            }
        }
        Save(file, rows);
        int diffs = rows.Count(x => !x.SameCode || !x.SameInput);
        Console.WriteLine($"REPRODUCED entriesAndBodies={rows.Count} differences={diffs}");
        return rows.Count != 0 && diffs == 0 ? 0 : 2;
    }
    static void IndependentTests(Action<bool> ok)
    {
        var b = new Body("test", 2, 3, 1, "", [], [], [new(2, 1, "c3", "RET", "", "RET")]);
        ok(Agree(b, [new("0x2", "C3", "RET"), new("0x3", "cc", "INT3")]) == 1);
        ok(Agree(b, [new("0x1", "c3", "RET")]) == 0);
        try { Agree(b, [new("0x2", "cc", "INT3")]); ok(false); } catch (InvalidDataException) { ok(true); }
    }
}
