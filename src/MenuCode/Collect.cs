using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record Target(string Name, ulong Registration, ulong Entry);
    sealed record Batch(string Game, string Machine, string Sha256, string ProviderHash, Target[] Targets);

    static string Hash(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(f));
    }
    static void NewFolder(string path)
    {
        if (!Path.IsPathFullyQualified(path) || Path.Exists(path)) throw new IOException("Use a fresh absolute path: " + path);
        Directory.CreateDirectory(path);
    }
    static string RequireKuna(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path) ||
            (Path.GetFileName(path) is not ("kuna.exe" or "kuna"))) throw new ArgumentException("Supply a verified local Kuna CLI.");
        return Hash(path);
    }
    static void Tool(string app, IEnumerable<string> args, string output, int timeout = 120)
    {
        var dir = Path.GetDirectoryName(output)!;
        var psi = new ProcessStartInfo(app) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir };
        foreach (var x in args) psi.ArgumentList.Add(x);
        psi.Environment["RAYON_NUM_THREADS"] = "1";
        using var dest = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
        using var errors = new FileStream(output + ".stderr", FileMode.CreateNew, FileAccess.Write);
        using var proc = Process.Start(psi) ?? throw new IOException("Cannot start " + app);
        var stdout = proc.StandardOutput.BaseStream.CopyToAsync(dest);
        var stderr = proc.StandardError.BaseStream.CopyToAsync(errors);
        if (!proc.WaitForExit(timeout * 1000))
        {
            proc.Kill(true); proc.WaitForExit(); Task.WaitAll(stdout, stderr); throw new TimeoutException(output);
        }
        Task.WaitAll(stdout, stderr);
        if (proc.ExitCode != 0) throw new IOException($"Provider returned {proc.ExitCode}. See {output}.stderr");
        if (errors.Length > 0) Console.Error.WriteLine("Provider diagnostics: " + output + ".stderr");
    }
    static bool IdOk(string id) => Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9-]{0,79}\z");
    static Target Registration(Findings game, string name)
    {
        if (!Regex.IsMatch(name, @"\A[A-Za-z_][a-zA-Z0-9_]{1,200}\z") || !name.Contains("exec", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a named UnrealScript exec registration.");
        var row = game.Registrations().Single(p => p.Name == name && p.ConsecutivePairs >= 2 && game.Sections.Any(
            s => s.Data && !s.Code && p.EntryRva >= s.Rva && (long)p.EntryRva - s.Rva <= s.Size - game.PointerSize * 2));
        return new(name, game.ImageBase + row.EntryRva, game.ImageBase + row.ProcedureRva);
    }
    // Rebuild the index from the actual file at analysis time. Never use a VA supplied by a stale catalog.
    static Findings Verified(string root, string id)
    {
        if (!IdOk(id)) throw new InvalidDataException("Invalid game id.");
        var recorded = Load<Findings>(Path.Combine(root, id + ".json"));
        if (recorded.Id != id || !recorded.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Mismatched catalog.");
        var game = MenuIndex.Read(id, recorded.Path, recorded.Query);
        if (game.Sha256 != recorded.Sha256) throw new InvalidDataException("Executable changed: " + id);
        return game;
    }
    static int Collect(string kuna, string source, string plan, string folder)
    {
        var hash = RequireKuna(kuna);
        var tasks = Load<Dictionary<string, string[]>>(plan);
        if (tasks.Count == 0) throw new InvalidDataException("Empty plan.");
        NewFolder(folder);
        foreach (var (id, names) in tasks)
        {
            if (names.Length is < 1 or > 64 || names.Distinct().Count() != names.Length) throw new InvalidDataException("Invalid selection.");
            var game = Verified(source, id);
            var loc = Path.Combine(folder, id);
            NewFolder(loc);
            var jobs = names.Select(n => Registration(game, n)).ToArray();
            Save(Path.Combine(loc, "batch.json"), new Batch(id, game.Machine, game.Sha256, hash, jobs));
            foreach (var t in jobs.DistinctBy(j => j.Entry))
            {
                var section = game.Sections.Single(s => s.Code && t.Entry >= game.ImageBase + s.Rva && t.Entry - game.ImageBase - s.Rva < (ulong)s.Size);
                var end = Math.Min(t.Entry + 768, game.ImageBase + section.Rva + (ulong)section.Size);
                string target = $"0x{t.Entry:x}-0x{end:x}";
                Tool(kuna, ["disassemble", game.Path, target, "--as", "code", "--mode", "fast", "--json"], Path.Combine(loc, $"{t.Entry:x}.json"));
                Console.WriteLine($"{id} 0x{t.Entry:x} {t.Name}");
            }
            if (Hash(game.Path) != game.Sha256) throw new IOException("Executable changed during analysis.");
        }
        return 0;
    }
}
