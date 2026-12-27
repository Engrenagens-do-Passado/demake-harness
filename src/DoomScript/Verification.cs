using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace helengine.demake.doomscript;

public sealed record VerificationItem(string Source, string Profile, string Code, string Report);
public sealed record VerificationPlan(int Version, VerificationItem[] Items);
public sealed record VerifiedItem(VerificationItem Files, string SourceSha256, string ProfileSha256,
    string CodeSha256, string ReportSha256, int Converted);
public sealed record VerifiedSource(string SourceSha256, int Definitions, string[] Converted, string[] Unselected);
public sealed record VerifiedSet(int Version, string PlanSha256, int Definitions, int Converted,
    VerifiedSource[] Sources, VerifiedItem[] Items);

/// <summary>Check reproducibility against original inputs. A regenerated function
/// is counted once per source digest and qualified name regardless of the number
/// of adapters. This is not branch coverage or runtime evidence.</summary>
public static class DoomScriptVerification
{
    static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    public static string Receipt(ReadOnlySpan<byte> profileBytes, Translation translation)
        => JsonSerializer.Serialize(new {
            profileSha256 = Hash(profileBytes), conversion = translation.Report
        }, Contract.Json) + "\n";

    public static VerifiedSet VerifySet(byte[] planBytes, Func<string, byte[]> read)
    {
        using var document = JsonDocument.Parse(planBytes);
        Contract.RejectDuplicates(document.RootElement);
        var plan = JsonSerializer.Deserialize<VerificationPlan>(planBytes, Contract.Json);
        if (plan is not { Version: 1, Items.Length: > 0 and <= 4096 })
            throw new InvalidDataException("Use a version 1 verification plan with at least one item.");
        var items = new List<VerifiedItem>();
        var groups = new Dictionary<string, (HashSet<string> All, HashSet<string> Seen)>(StringComparer.Ordinal);
        foreach (var item in plan.Items)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Source) || string.IsNullOrWhiteSpace(item.Profile) ||
                string.IsNullOrWhiteSpace(item.Code) || string.IsNullOrWhiteSpace(item.Report))
                throw new InvalidDataException("Each item must identify a source, profile, code and report.");
            byte[] source = read(item.Source);
            byte[] profile = read(item.Profile);
            if (source.Length > 8_388_608 || profile.Length > 1_048_576)
                throw new InvalidDataException("Input size limit exceeded for " + item.Source);
            var tx = DoomScriptCompiler.Compile(source, DoomScriptCompiler.ParseProfile(profile));
            if (!read(item.Code).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(tx.Code)))
                throw new InvalidDataException("Generated source mismatch: " + item.Code);
            byte[] manifest = Encoding.UTF8.GetBytes(Receipt(profile, tx));
            if (!read(item.Report).AsSpan().SequenceEqual(manifest))
                throw new InvalidDataException("Conversion report mismatch: " + item.Report);
            var result = tx.Report;
            items.Add(new(item, result.SourceSha256, Hash(profile), result.CodeSha256, Hash(manifest), result.Converted.Length));
            if (!groups.TryGetValue(result.SourceSha256, out var group))
            {
                var all = result.Converted.Select(x => x.Name).Concat(result.Unselected).ToHashSet(StringComparer.Ordinal);
                if (all.Count != result.DefinitionsInSource) throw new InvalidDataException("Incomplete definition list.");
                group = (all, new(StringComparer.Ordinal));
                groups.Add(result.SourceSha256, group);
            }
            group.Seen.UnionWith(result.Converted.Select(f => f.Name));
        }
        var sources = groups.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new VerifiedSource(
            p.Key, p.Value.All.Count, p.Value.Seen.Order(StringComparer.Ordinal).ToArray(),
            p.Value.All.Except(p.Value.Seen).Order(StringComparer.Ordinal).ToArray())).ToArray();
        return new(1, Hash(planBytes), sources.Sum(s => s.Definitions), sources.Sum(s => s.Converted.Length), sources, [.. items]);
    }
}
