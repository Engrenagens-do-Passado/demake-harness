using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using helengine;

namespace helengine.demake.play;

/// <summary>One stream in the disc's HELE catalogue. Several streams can share a source name.</summary>
public sealed record GardenAsset(string Id, string Name, string Package, string RelativePath, string Sha256,
    int Width, int Height, int Vertices, int Triangles)
{
    public bool IsModel => Id.EndsWith(".model", StringComparison.Ordinal);
}

/// <summary>
/// Opens the private recursos.tsv directory for one Viva Piñata revision. Assets are read on demand.
/// The caller owns the result. Model order, materials, placement and physical units are left to the game.
/// </summary>
public sealed class GardenAssets
{
    readonly Dictionary<string, GardenAsset> entries = new(StringComparer.Ordinal);
    readonly string root;
    public string Source { get; }
    public IReadOnlyCollection<GardenAsset> Entries => entries.Values;
    public GardenAsset this[string id] => entries.TryGetValue(id, out var asset)
        ? asset : throw new KeyNotFoundException($"Missing {Source} HELE stream {id}.");

    public GardenAssets(string directory, string source)
    {
        if (source is not ("vp" or "tip")) throw new ArgumentOutOfRangeException(nameof(source));
        Source = source;
        root = Path.GetFullPath(directory);
        var prefix = source + "\t";
        int line = 0;
        foreach (var text in File.ReadLines(Path.Combine(root, "recursos.tsv"), new UTF8Encoding(false, true)))
        {
            ++line;
            if (!text.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var cells = text.Split('\t');
            InvalidDataException BadRow() => new($"Invalid {source} stream at recursos.tsv line {line}.");
            if (cells.Length != 10 || cells[1].Length == 0 || cells[2].Length == 0) throw BadRow();
            string id = cells[3], digest = cells[9];
            bool mesh = id.EndsWith(".model", StringComparison.Ordinal);
            if ((!mesh && !id.EndsWith(".texture", StringComparison.Ordinal)) ||
                digest.Length != 64 || !digest.All(Uri.IsHexDigit)) throw BadRow();
            var parts = cells[4].Split('\\', '/');
            if (parts.Length < 2 || parts[0] != source ||
                parts.Any(part => part is "" or "." or ".." || part.Contains(':')) ||
                Path.GetExtension(parts[^1]) != Path.GetExtension(id)) throw BadRow();

            int Count(int field) => int.TryParse(cells[field], NumberStyles.None, CultureInfo.InvariantCulture,
                out int count) && count > 0 ? count : throw BadRow();
            var item = new GardenAsset(id, cells[2], cells[1], Path.Combine(parts), digest,
                mesh ? 0 : Count(5), mesh ? 0 : Count(6), mesh ? Count(7) : 0, mesh ? Count(8) : 0);
            if (!entries.TryAdd(id, item)) throw BadRow();
        }
        if (entries.Count == 0) throw new InvalidDataException($"Empty HELE catalogue for {source}.");
    }

    public ModelAsset LoadModel(string id) => Load<ModelAsset>(this[id], true);
    public TextureAsset LoadTexture(string id) => Load<TextureAsset>(this[id], false);

    T Load<T>(GardenAsset item, bool model) where T : Asset, IDisposable
    {
        if (item.IsModel != model) throw new InvalidDataException("Wrong HELE stream type for " + item.Id);
        using var stream = File.OpenRead(Path.Combine(root, item.RelativePath));
        if (!string.Equals(item.Sha256, Convert.ToHexString(SHA256.HashData(stream)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("HELE digest mismatch for " + item.Id);
        stream.Position = 0;
        var asset = PackagedAssetBinarySerializer.Deserialize(stream, NumericPrecisionPolicy.Default);
        try
        {
            if (asset is not T value || stream.Position != stream.Length || value.Id != item.Id ||
                value.RuntimeAssetId != RuntimeAssetIdGenerator.Generate(item.Id))
                throw new InvalidDataException("HELE identity or length mismatch for " + item.Id);
            if (value is ModelAsset m && (m.Positions?.Length != item.Vertices ||
                (m.Indices16?.Length ?? 0) + (m.Indices32?.Length ?? 0) != 3L * item.Triangles))
                throw new InvalidDataException("HELE mesh counts differ for " + item.Id);
            if (value is TextureAsset t && (t.Width != item.Width || t.Height != item.Height))
                throw new InvalidDataException("HELE texture dimensions differ for " + item.Id);
            return value;
        }
        catch
        {
            (asset as IDisposable)?.Dispose();
            throw;
        }
    }
}
