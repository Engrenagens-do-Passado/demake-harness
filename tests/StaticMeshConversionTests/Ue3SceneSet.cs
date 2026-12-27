using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using helengine.demake.unreal3;

/// <summary>Combine already converted UE3 scenes in one source coordinate system.
/// Local actor and component numbers remain scoped to their package.</summary>
internal static class Ue3SceneSet
{
    static string Text(JsonObject row, string key) =>
        row[key]?.GetValue<string>() is string s && !string.IsNullOrWhiteSpace(s)
            ? s : throw new InvalidDataException("Missing scene field " + key);

    static int Number(JsonObject row, string key) =>
        row[key]?.GetValue<int>() ?? throw new InvalidDataException("Missing scene ordinal " + key);

    static JsonArray Rows(JsonObject row, string key) =>
        row[key] as JsonArray ?? throw new InvalidDataException("Missing scene array " + key);

    static JsonObject Tagged(JsonNode? item, string source)
    {
        var result = item?.DeepClone().AsObject() ?? throw new InvalidDataException("Null scene row");
        if (result.ContainsKey("source")) throw new InvalidDataException("Expected a single-package scene");
        result.Add("source", source);
        return result;
    }

    static string Local(string root, string file)
    {
        if (!PackageFiles.IsRelative(file) || file.IndexOfAny(['/', '\\']) != -1)
            throw new InvalidDataException("Expected a local asset basename");
        string path = Path.Combine(root, file);
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("Expected an ordinary asset file");
        return path;
    }

    static JsonObject Read(string root, string file) =>
        JsonNode.Parse(PackageFiles.Read(Local(root, file))) as JsonObject
            ?? throw new InvalidDataException("Expected a scene manifest " + file);

    static void Save(string path, object document)
    {
        using var file = File.Open(path, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, document);
    }

    public static int Write(string destination, params string[] inputs)
    {
        if (inputs.Length < 2) throw new ArgumentException("Expected at least two converted UE3 scene folders");
        string output = Path.GetFullPath(destination);
        if (Path.Exists(output)) throw new IOException("Use a new output directory");
        List<JsonObject> sources = [], assets = [], bindings = [], placements = [], skipped = [];
        Dictionary<string, string> diffuse = new(StringComparer.Ordinal);
        Dictionary<string, (string File, string Hash)> files = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> packages = new(StringComparer.OrdinalIgnoreCase), digests = [];
        string? revision = null;
        foreach (string input in inputs)
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
            if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0 ||
                output.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Use separate input and output folders");
            var library = Read(root, "assets.json");
            var world = Read(root, "world.json");
            var source = library["source"] as JsonObject ?? throw new InvalidDataException("Missing package identity");
            string name = Text(source, "name"), hash = Text(source, "sha256");
            revision ??= Text(source, "revision");
            if (!JsonNode.DeepEquals(source, world["source"]) || revision != Text(source, "revision") ||
                Text(source, "axes") != "XYZ" || Text(source, "winding") != "source" ||
                world["yRight"]?.GetValue<bool>() != true || world["inspectionColors"]?.GetValue<bool>() != true)
                throw new InvalidDataException("Inconsistent source revision or coordinate convention");
            if (!Regex.IsMatch(hash, @"\A[a-f0-9]{64}\z") || !packages.Add(name) || !digests.Add(hash))
                throw new InvalidDataException("Invalid or duplicate scene source");
            sources.Add(source);
            HashSet<string> local = new(StringComparer.Ordinal);
            foreach (var node in Rows(library, "assets"))
            {
                var asset = Tagged(node, name);
                string id = Text(asset, "id"), file = Text(asset, "file"), digest = Text(asset, "heleSha256");
                if (id != file || !Regex.IsMatch(id, @"\A[a-zA-Z0-9_-]+\.(model|texture)\z") || !local.Add(id))
                    throw new InvalidDataException("Noncanonical or duplicate scene asset " + id);
                string path = Local(root, file);
                if (PackageFiles.Digest(path) != digest || !files.TryAdd(id, (path, digest)))
                    throw new InvalidDataException("Duplicate HELE identity or wrong digest " + id);
                assets.Add(asset);
            }
            if (world["diffuse"] is JsonObject textures)
                foreach (var pair in textures)
                {
                    string id = Text(textures, pair.Key);
                    if (!id.EndsWith(".texture", StringComparison.Ordinal) || !local.Contains(id) ||
                        !diffuse.TryAdd(pair.Key, id))
                        throw new InvalidDataException("Duplicate or unresolved material " + pair.Key);
                }
            var parts = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
            foreach (var node in Rows(world, "bindings"))
            {
                var part = Tagged(node, name);
                string model = Text(part, "model");
                int index = Number(part, "part");
                if (!parts.TryGetValue(model, out var indices)) parts.Add(model, indices = []);
                if (!local.Contains(model + ".model") || index < 0 || !indices.Add(index) || part["bitmap"] != null)
                    throw new InvalidDataException("Invalid local section binding " + model);
                bindings.Add(part);
            }
            foreach (var indices in parts.Values)
                if (indices.Max() != indices.Count - 1) throw new InvalidDataException("Nonconsecutive section bindings");
            HashSet<(int, int)> actors = [];
            foreach (var node in Rows(world, "placements"))
            {
                var placed = Tagged(node, name);
                string model = Text(placed, "model");
                var matrix = Rows(placed, "matrix");
                if (!parts.TryGetValue(model, out var indices) || matrix.Count != 16 ||
                    matrix.Any(v => v == null || !float.IsFinite(v.GetValue<float>())) ||
                    !actors.Add((Number(placed, "actor"), Number(placed, "slot"))) ||
                    placed["materials"] != null && Rows(placed, "materials").Count != indices.Count)
                    throw new InvalidDataException("Invalid local placement " + model);
                placements.Add(placed);
            }
            if (actors.Count == 0) throw new InvalidDataException("Empty UE3 scene " + name);
            foreach (var item in Rows(world, "skipped")) skipped.Add(Tagged(item, name));
        }
        Directory.CreateDirectory(output);
        foreach (var (id, data) in files)
        {
            string target = Path.Combine(output, id);
            File.Copy(data.File, target, overwrite: false);
            if (PackageFiles.Digest(target) != data.Hash)
                throw new InvalidDataException("HELE file changed during composition " + id);
        }
        Save(Path.Combine(output, "assets.json"), new { sources, assets });
        Save(Path.Combine(output, "world.json"),
            new { sources, yRight = true, inspectionColors = true, placements, bindings, skipped, diffuse });
        Console.WriteLine($"UE3_SCENE_SET packages={sources.Count} actors={placements.Count} " +
            $"assets={assets.Count} diffuse={diffuse.Count} skipped={skipped.Count}");
        return 0;
    }
}
