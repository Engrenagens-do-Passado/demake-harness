using System.Text;
using System.Text.Json;

namespace helengine.demake.doomscript;

internal static class Program
{
    static byte[] Load(string path, int maximum = 8_388_608)
    {
        using var input = File.OpenRead(path);
        if (input.Length > maximum) throw new InvalidDataException("Input size limit exceeded.");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        return bytes;
    }

    static void Save(string path, string value)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        file.Write(Encoding.UTF8.GetBytes(value));
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args is ["inspect", var file, var json])
            {
                var catalog = new ScriptSource(Load(file)).Inventory();
                Save(json, JsonSerializer.Serialize(catalog, Contract.Json) + "\n");
                Console.WriteLine($"Indexed {catalog.Definitions.Length} definitions, {catalog.EventDeclarations.Length} event declarations, {catalog.NumericDefines.Length} numeric macros. No bodies converted. {Path.GetFullPath(json)}");
                return 0;
            }
            if (args is ["contracts", var headerPath, var specPath, var resultPath])
            {
                var header = DoomScriptCompiler.Inspect(Load(headerPath));
                byte[] specBytes = Load(specPath, 1_048_576);
                var checks = EventContracts.Compare(header, DoomScriptCompiler.ParseProfile(specBytes));
                int matches = checks.Count(x => x.Status == "match");
                Save(resultPath, JsonSerializer.Serialize(new {
                    headerSha256 = header.SourceSha256,
                    profileSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(specBytes)),
                    declarations = header.EventDeclarations.Length, matches, checks
                }, Contract.Json) + "\n");
                Console.WriteLine($"Event signatures: {matches}/{checks.Length} exact, " +
                    $"{checks.Count(x => x.Status == "different")} different, " +
                    $"{checks.Count(x => x.Status == "undeclared")} undeclared. {Path.GetFullPath(resultPath)}");
                return matches == checks.Length ? 0 : 2;
            }
            if (args is ["verify-set", var planPath, var coveragePath])
            {
                string root = Path.GetDirectoryName(Path.GetFullPath(planPath))!;
                var coverage = DoomScriptVerification.VerifySet(Load(planPath, 1_048_576),
                    path => Load(Path.GetFullPath(path, root), 67_108_864));
                Save(coveragePath, JsonSerializer.Serialize(coverage, Contract.Json) + "\n");
                Console.WriteLine($"Verified {coverage.Items.Length} items, {coverage.Converted}/{coverage.Definitions} " +
                    $"unique definitions across {coverage.Sources.Length} sources. {Path.GetFullPath(coveragePath)}");
                return 0;
            }
            if (args is [var mode, var input, var profileFile, var output, var report] && mode is "convert" or "verify")
            {
                byte[] spec = Load(profileFile, 1_048_576);
                var profile = DoomScriptCompiler.ParseProfile(spec);
                var tx = DoomScriptCompiler.Compile(Load(input), profile);
                string manifest = DoomScriptVerification.Receipt(spec, tx);
                if (mode == "verify")
                {
                    if (!File.ReadAllBytes(output).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(tx.Code))
                        || !File.ReadAllBytes(report).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(manifest)))
                        throw new InvalidDataException("Generated source or report does not match.");
                }
                else
                {
                    if (File.Exists(output) || File.Exists(report) || Directory.Exists(output) || Directory.Exists(report)
                        || Path.GetFullPath(output).Equals(Path.GetFullPath(report), StringComparison.OrdinalIgnoreCase)
                        || !Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(report))))
                        throw new IOException("Choose two fresh filenames in existing directories.");
                    Save(output, tx.Code);
                    Save(report, manifest);
                }
                Console.WriteLine($"{mode}: {tx.Report.Converted.Length}/{tx.Report.DefinitionsInSource} definitions, " +
                    $"{tx.Report.Sites.Length} sites, {tx.Report.RequiredBindings.Length} bindings. {Path.GetFullPath(report)}");
                return 0;
            }
            throw new ArgumentException("inspect SOURCE OUTPUT.json | contracts HEADER PROFILE.json REPORT.json | verify-set PLAN.json OUTPUT.json | convert|verify SOURCE PROFILE.json OUTPUT.g.cs REPORT.json");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
