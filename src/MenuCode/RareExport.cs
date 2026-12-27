using System.Security.Cryptography;
using System.Text.Json;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record RareImage(string Name, int Width, int Height, string Rgba);
    static string RareHash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    static int RareExport(string source, string output, string[] packages)
    {
        using var image = File.OpenRead(source);
        var executable = DiscIndex(image).Single(f => f.Name.Equals("default.xex", StringComparison.OrdinalIgnoreCase));
        string xexSha256 = RareHash(RareRead(image, executable.Offset, checked((int)executable.Size)));
        NewFolder(output);
        var seen = new Dictionary<(bool, string, string, string), string>();
        var errors = new List<object>();
        var accepted = new List<object>();
        var aliases = new List<object>();
        var textures = new List<RareImage>();
        var models = new List<RareMesh>();
        int vertices = 0, frames = 0, meshes = 0, modelCount = 0, textureCount = 0;
        var batches = new List<object>();
        string BatchName() => $"batch-{batches.Count:D4}";
        void Flush()
        {
            if (textures.Count == 0 && models.Count == 0) return;
            string path = Path.Combine(output, BatchName() + ".json");
            using (var stream = new FileStream(path, FileMode.CreateNew))
                JsonSerializer.Serialize(stream, new { textures, models }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            batches.Add(new { name = BatchName(), sha256 = Hash(path), textures = textures.Count, models = models.Count });
            textures.Clear();
            models.Clear();
            vertices = 0;
        }
        foreach (var input in RarePairs(image, packages, errors))
        {
            var p = input.Pair;
            bool isModel = p.Name.StartsWith("aid_model_", StringComparison.Ordinal);
            string version = p.Name.Split(',').Last().Split('(')[0];
            string cpu = RareHash(input.Cpu.Span), gpu = RareHash(input.Gpu.Span);
            var identity = (isModel, version, cpu, gpu);
            if (seen.TryGetValue(identity, out string? previous))
            {
                aliases.Add(new { p.Key, p.Name, p.Package, p.Bundle, p.Asset, sameDataAs = previous });
                continue;
            }
            seen.Add(identity, p.Key);
            try
            {
                if (isModel)
                {
                    if (version is not ("4.00" or "4.01")) throw new InvalidDataException("Unsupported model version " + version);
                    var geometry = RareModels(p.Key, input.Cpu.ToArray(), input.Gpu.ToArray());
                    models.AddRange(geometry);
                    int count = geometry.Sum(g => g.Positions.Length / 3);
                    vertices += count;
                    meshes += geometry.Length;
                    modelCount++;
                    accepted.Add(new { pair = p, batch = BatchName(), cpu, gpu, meshes = geometry.Length,
                        vertices = count, triangles = geometry.Sum(g => g.Indices.Length / 3) });
                }
                else
                {
                    int count = RareFrameCount(input.Cpu.Span);
                    var layers = new List<RareImage>();
                    string? format = null;
                    for (int frame = 0; frame < count; frame++)
                    {
                        var surface = RareTexture(input.Cpu.Span, input.Gpu.Span, frame);
                        format = surface.Format;
                        string name = $"{p.Key}-{frame}";
                        RareWrite(Path.Combine(output, name + ".rgba"), surface.Rgba);
                        layers.Add(new(name, surface.Width, surface.Height, name + ".rgba"));
                    }
                    textures.AddRange(layers);
                    textureCount++;
                    frames += count;
                    accepted.Add(new { pair = p, batch = BatchName(), cpu, gpu, format, frames = count });
                }
            }
            catch (Exception e) when (e is InvalidDataException or OverflowException)
            {
                errors.Add(new { pair = p, cpu, gpu, error = e.Message });
            }
            if (vertices >= 150000 || textures.Count >= 512) Flush();
        }
        Flush();
        using (var stream = new FileStream(Path.Combine(output, "source.json"), FileMode.CreateNew))
            JsonSerializer.Serialize(stream, new { xexSha256, packages, textureCount, frames, modelCount, meshes,
                batches, accepted, rejected = errors, aliases }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Console.WriteLine($"textures={textureCount} frames={frames} models={modelCount} meshes={meshes} aliases={aliases.Count} rejected={errors.Count} batches={batches.Count}");
        return errors.Count == 0 ? 0 : 2;
    }
}
