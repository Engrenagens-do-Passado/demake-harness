using System.Security.Cryptography;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record RarePair(string Key, string Name, string Package, string PackageSha256, int Bundle, int BundleId,
        int Asset, RarePart Cpu, RarePart Gpu);
    sealed record RareInput(RarePair Pair, ReadOnlyMemory<byte> Cpu, ReadOnlyMemory<byte> Gpu);

    static IEnumerable<RareInput> RarePairs(FileStream image, string[] packages, List<object> errors)
    {
        var files = DiscIndex(image).Where(f => f.Name.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase) &&
            (packages.Length == 0 || packages.Contains(Path.GetFileName(f.Name), StringComparer.OrdinalIgnoreCase))).ToArray();
        if (files.Length == 0 || (packages.Length != 0 && files.Length != packages.Length))
            throw new InvalidDataException("Missing or ambiguous PKG selection.");
        foreach (var f in files.OrderBy(f => f.Offset))
        {
            string stem = Path.GetFileNameWithoutExtension(f.Name);
            if (!int.TryParse(stem, out int number) || number < 0 || stem != number.ToString())
                throw new InvalidDataException("Expected a numeric PKG name.");
            byte[] bytes = RareRead(image, f.Offset, checked((int)f.Size));
            string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            int count = RareCount(bytes);
            for (int i = 0; i < count; i++)
            {
                var b = RareParse(bytes, f.Name, i);
                var expanded = new Dictionary<int, byte[]>();
                ReadOnlyMemory<byte> Slice(RarePart p)
                {
                    if (!expanded.TryGetValue(p.Section, out var raw))
                    {
                        var s = b.Sections[p.Section];
                        raw = RareExpand(bytes, s.Start, s.Stored, s.Size, b.Compressed);
                        expanded.Add(p.Section, raw);
                    }
                    return raw.AsMemory(p.Offset, p.Size);
                }
                foreach (var group in b.Parts.GroupBy(x => x.Id))
                {
                    string name = b.Names[group.Key - 1];
                    if (!name.StartsWith("aid_texture_", StringComparison.Ordinal) &&
                        !name.StartsWith("aid_model_", StringComparison.Ordinal)) continue;
                    var cpu = group.Where(x => b.Sections[x.Section].Name == ".data").ToArray();
                    var gpu = group.Where(x => b.Sections[x.Section].Name == ".gpu").ToArray();
                    string key = $"p{number}-b{i}-a{group.Key}";
                    if (cpu.Length != 1 || gpu.Length != 1)
                    {
                        errors.Add(new { key, name, error = $"CPU={cpu.Length} GPU={gpu.Length}" });
                        continue;
                    }
                    yield return new(new(key, name, f.Name, sha, i, b.BundleId, group.Key, cpu[0], gpu[0]),
                        Slice(cpu[0]), Slice(gpu[0]));
                }
            }
        }
    }

    static void RareWrite(string path, ReadOnlySpan<byte> bytes)
    {
        using var output = new FileStream(path, FileMode.CreateNew);
        output.Write(bytes);
    }

    static int RareSamples(string source, string output, string[] packages)
    {
        if (packages.Length == 0) throw new ArgumentException("Select specific packages for raw samples.");
        using var image = File.OpenRead(source);
        NewFolder(output);
        var pairs = new List<RarePair>();
        var errors = new List<object>();
        foreach (var input in RarePairs(image, packages, errors))
        {
            string path = Path.Combine(output, input.Pair.Key);
            RareWrite(path + ".cpu", input.Cpu.Span);
            RareWrite(path + ".gpu", input.Gpu.Span);
            pairs.Add(input.Pair);
        }
        Save(Path.Combine(output, "pairs.json"), new { pairs, errors });
        Console.WriteLine($"pairs={pairs.Count} rejected={errors.Count}");
        return errors.Count == 0 ? 0 : 2;
    }
}
