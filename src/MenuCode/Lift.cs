using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record Extent(ulong Start, ulong End);
    sealed record Lifted(string Name, ulong Address, int Size, string? Code, string? Error, JsonElement[] Warnings, Extent[] Ranges);
    sealed record Scope(bool Strict, int Ranges, int Unlisted);
    sealed record Decompilation(string Binary, int Count, string? Error, Scope Boundaries, string[] Warnings, Lifted[] Functions);
    sealed record CodeStatus(string Label, ulong Entry, int Bytes, string Analysis, string? File, string? Sha256, JsonElement[] Warnings);
    sealed record Status(string Game, string ImageSha256, string KunaSha256, string LogSha256, int ExcludedEntries, string[] Diagnostics, CodeStatus[] Routines);

    static string? Problem(Body proof, Lifted func, ReadOnlySpan<byte> original = default, bool x86 = false)
    {
        if (func.Error is not null) return func.Error;
        if (string.IsNullOrWhiteSpace(func.Code)) return "Empty result";
        if (proof.Start != func.Address || proof.Size != func.Size || !RangesMatch(proof, func.Ranges, original, x86)) return $"Boundary mismatch, provider returned {func.Size} bytes";
        return null;
    }
    static void VerifyBody(Body b, Findings f, byte[] bytes)
    {
        if (!Regex.IsMatch(b.Name, @"\A[A-Za-z_][a-zA-Z0-9_]{1,200}\z")) throw new InvalidDataException("Invalid label.");
        int offset = Offset(f, b.Start, b.Size, true);
        int window = b.Size;
        foreach (var table in b.Switches ?? [])
        {
            window = Math.Max(window, checked((int)(table.Table - b.Start) + 4 * table.Cases.Length));
            if (window > 3072) throw new InvalidDataException("Table outside validated listing.");
        }
        Offset(f, b.Start, window, true);
        var current = Walk(b.Name, b.Start, b.Instructions, bytes, offset, window, f.PointerSize == 4);
        if (JsonSerializer.Serialize(current.Switches ?? []) != JsonSerializer.Serialize(b.Switches ?? []))
            throw new InvalidDataException("Jump table changed.");
        if (current.End != b.End || current.Size != b.Size || current.ByteHash != b.ByteHash ||
            !current.Instructions.SequenceEqual(b.Instructions) || !current.Calls.SequenceEqual(b.Calls) || !current.Exits.SequenceEqual(b.Exits))
            throw new InvalidDataException($"Inconsistent body: {b.Name}");
    }
    static void BodyIntegrityTests(Action<bool> ok)
    {
        Findings image = new("sample", "", "", "I386", 0x400000, 4, [new("code", 0, 0, 2, true, false)], [], []);
        byte[] bytes = [0xc3, 0xcc];
        Op[] ops = [new(0x400000, 1, "c3", "RET", "", "RET")];
        var measured = Walk("Sample", 0x400000, ops, bytes, 0, 2, true);
        VerifyBody(measured, image, bytes);
        ok(measured.Size == 1);
        void Reject(Body b) { try { VerifyBody(b, image, bytes); ok(false); } catch (InvalidDataException) { ok(true); } }
        Reject(measured with { Instructions = [.. ops, new(0x400001, 1, "cc", "INT3", "", "INT3")] });
        Reject(measured with { Calls = [0x400001] });
        Reject(measured with { Exits = [] });
        Reject(measured with { ByteHash = "changed" });
    }
    static int Render(string root, FlowBatch flow, Findings f, string raw)
    {
        var original = File.ReadAllBytes(f.Path);
        if (Convert.ToHexStringLower(SHA256.HashData(original)) != f.Sha256)
            throw new InvalidDataException("Original changed before rendering.");
        var result = Load<Decompilation>(raw);
        if (result.Binary != f.Path || result.Error != null || !result.Boundaries.Strict ||
            result.Count != result.Functions.Length || result.Functions.Any(x => !flow.Bodies.Any(b => b.Start == x.Address)))
            throw new InvalidDataException("Unscoped or invalid result. " + result.Error);
        var index = new List<CodeStatus>();
        foreach (var b in flow.Bodies)
        {
            var func = result.Functions.SingleOrDefault(x => x.Address == b.Start);
            string? issue = func == null ? "No result" : Problem(b, func, original.AsSpan(Offset(f, b.Start, b.Size, true), b.Size), f.PointerSize == 4);
            if (issue != null || func == null)
            {
                index.Add(new(b.Name, b.Start, b.Size, issue!, null, null, func?.Warnings ?? []));
                Console.Error.WriteLine($"GAP {b.Name}: {issue}");
                continue;
            }
            var file = b.Start.ToString("x") + ".c";
            var output = Path.Combine(root, file);
            using (var writer = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write)))
            {
                writer.WriteLine("/* Private static analysis. Kuna pseudocode. Types, prototypes, labels and control flow may be approximate.");
                writer.WriteLine($"   Build SHA-256 {f.Sha256}");
                writer.WriteLine($"   Label from analysis: {b.Name} (VA 0x{b.Start:x}..0x{b.End:x} exclusive, {b.Size} bytes).");
                writer.WriteLine($"   Input bytes SHA-256 {b.ByteHash}. Provider SHA-256 {flow.ProviderHash}.");
                foreach (var warning in func.Warnings) writer.WriteLine("   WARNING: " + warning.ToString().Replace("*/", "* /"));
                writer.WriteLine("*/");
                writer.WriteLine(func.Code);
            }
            index.Add(new(b.Name, b.Start, b.Size, "extent-matched", file, Hash(output), func.Warnings));
        }
        var notes = result.Warnings.Where(w => !w.EndsWith("dropped by --strict-boundaries", StringComparison.Ordinal)).ToArray();
        int gaps = index.Count(x => x.File == null);
        Save(Path.Combine(root, "index.json"), new Status(f.Id, f.Sha256, flow.ProviderHash, Hash(raw), result.Boundaries.Unlisted, notes, index.ToArray()));
        Console.WriteLine($"LIFT {f.Id} matched={index.Count - gaps} gaps={gaps} warnings={index.Sum(x => x.Warnings.Length)} diagnostics={notes.Length}");
        return gaps;
    }
    static void LiftTests(Action<bool> check)
    {
        var fixture = JsonSerializer.Deserialize<Lifted>("""
        {"name":"Test","address":8,"size":1,"code":"return;","warnings":[{"kind":"note","message":"check return"},"test"],"ranges":[{"start":8,"end":9}]}
        """, Json)!;
        var proof = new Body("Test", 8, 9, 1, "", [], [], []);
        check(Problem(proof, fixture) == null && fixture.Warnings[0].GetProperty("kind").GetString() == "note");
        check(Problem(proof, fixture with { Size = 2 }) != null);
        check(Problem(proof, fixture with { Error = "error" }) != null);
        check(Problem(proof, fixture with { Ranges = [] }) != null);
        check(Problem(proof, fixture with { Ranges = [new Extent(8, 10)] }) != null);
        check(Problem(proof, fixture with { Code = "" }) != null);
    }
    static int Lift(string tool, string catalog, string measured, string output)
    {
        var hash = RequireKuna(tool);
        NewFolder(output);
        int gaps = 0, n = 0;
        var grouped = Directory.EnumerateDirectories(measured).Select(d => Path.Combine(d, "bodies.json")).ToArray();
        var inputs = grouped.Length > 0 ? grouped : Directory.EnumerateFiles(measured, "*.json").ToArray();
        foreach (var file in inputs.Order())
        {
            var flow = Load<FlowBatch>(file);
            var f = Verified(catalog, flow.Game);
            if (f.Sha256 != flow.Sha256 || flow.ProviderHash != hash) throw new InvalidDataException("Build or provider changed.");
            if (flow.Bodies.Length is < 1 or > 64) throw new InvalidDataException("Empty or oversized job.");
            var bytes = File.ReadAllBytes(f.Path);
            var loc = Path.Combine(output, f.Id); NewFolder(loc);
            var args = new List<string> { "decompile-all", f.Path, "--strict-boundaries", "--json","--mode","fast",
                "--deobfuscate","off","--max-fn-seconds","18","--max-fn-memory","512","--jobs","1" };
            var unique = flow.Bodies.DistinctBy(x => x.Start).OrderBy(x => x.Start).ToArray();
            ulong last = 0;
            foreach (var b in unique)
            {
                VerifyBody(b, f, bytes);
                if (b.Start < last) throw new InvalidDataException("Overlapping boundaries.");
                last = b.End;
                args.AddRange(["--boundaries", $"0x{b.Start:x}-0x{b.End:x}={b.Name}", "--addr", $"0x{b.Start:x}"]);
            }
            string raw = Path.Combine(loc, "kuna.json");
            Save(Path.Combine(loc, "arguments.json"), args);
            Tool(tool, args, raw, 300);
            if (Hash(f.Path) != f.Sha256) throw new IOException("Build changed during decompilation.");
            gaps += Render(loc, flow with { Bodies = unique }, f, raw);
            n++;
        }
        return n == 0 || gaps > 0 ? 2 : 0;
    }
}
