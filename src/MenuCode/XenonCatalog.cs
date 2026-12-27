using System.Text;
using System.Text.Json;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record XenonOrigin(string Source, string Name);

    static string TabField(string value)
    {
        value = value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Replace('"', '\'');
        return value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' ? "'" + value : value;
    }

    static Dictionary<string, XenonOrigin> XenonOrigins(JsonElement root)
    {
        var origins = new Dictionary<string, XenonOrigin>();
        foreach (var record in root.GetProperty("accepted").EnumerateArray())
        {
            if (record.TryGetProperty("pair", out var pair))
            {
                bool mesh = record.TryGetProperty("meshes", out var parts);
                int count = (mesh ? parts : record.GetProperty("frames")).GetInt32();
                var origin = new XenonOrigin(pair.GetProperty("package").GetString()!, pair.GetProperty("name").GetString()!);
                for (int i = 0; i < count; i++)
                    origins.Add($"{pair.GetProperty("key")}-{i}" + (mesh ? ".model" : ".texture"), origin);
            }
            else
            {
                var tag = record.GetProperty("tag");
                var origin = new XenonOrigin(root.GetProperty("source").GetProperty("map").GetString()!,
                    tag.GetProperty("tagName").GetString() ?? tag.GetProperty("id").ToString());
                if (record.TryGetProperty("surfaces", out var surfaces))
                    foreach (var surface in surfaces.EnumerateArray())
                        origins.Add(surface.GetProperty("texture").GetProperty("name") + ".texture", origin);
                else
                    foreach (var part in record.GetProperty("meshes").EnumerateArray())
                        origins.Add(part.GetProperty("name") + ".model", origin);
            }
        }
        return origins;
    }

    // Use the names recorded by each reader, never the order of files in a directory.
    static int XenonTable(string folder, string output)
    {
        string root = Path.GetFullPath(folder);
        var table = new StringBuilder("Disco\tOrigem\tNome original\tID HELE\tArquivo\tLargura\tAltura\tVértices\tTriângulos\tSHA-256\n");
        int total = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string manifest in Directory.EnumerateFiles(root, "target.json", options).Order(StringComparer.Ordinal))
        {
            string disc = Path.GetDirectoryName(manifest)!;
            string id = Path.GetFileName(disc);
            int start = total;
            foreach (string bank in Directory.EnumerateDirectories(disc, "*-hele").Order(StringComparer.Ordinal))
            {
                string stem = Path.GetFileName(bank)[..^5];
                string source = stem switch
                {
                    "images" => "",
                    "assets" => Path.Combine(bank, "source.json"),
                    "map" => Path.Combine(disc, "source.json"),
                    _ => Path.Combine(disc, stem + "-index", "source.json")
                };
                Dictionary<string, XenonOrigin>? lookup = null;
                if (source != "")
                {
                    using var file = File.OpenRead(source);
                    using var parsed = JsonDocument.Parse(file);
                    lookup = XenonOrigins(parsed.RootElement);
                }
                foreach (string report in Directory.EnumerateFiles(bank, "assets.json", options).Order(StringComparer.Ordinal))
                {
                    using var parsed = JsonDocument.Parse(File.ReadAllBytes(report));
                    foreach (var item in parsed.RootElement.GetProperty("assets").EnumerateArray())
                    {
                        string Field(string key) => item.TryGetProperty(key, out var value) ? value.ToString() : "";
                        string asset = Field("id");
                        string file = Path.Combine(Path.GetDirectoryName(report)!, Field("file"));
                        if (!File.Exists(file)) throw new InvalidDataException("Missing HELE file: " + file);
                        XenonOrigin origin = new("BLF", Path.ChangeExtension(asset, ".blf"));
                        if (lookup != null && !lookup.Remove(asset, out origin!)) throw new InvalidDataException("Unknown ID " + asset);
                        table.AppendLine(string.Join('\t', new[] { id, origin.Source, origin.Name, asset, Path.GetRelativePath(root, file),
                            Field("width"), Field("height"), Field("vertices"), Field("triangles"), Field("heleSha256") }.Select(TabField)));
                        total++;
                    }
                }
                if (lookup?.Count > 0) throw new InvalidDataException($"Missing assets in {bank}: {lookup.Count}");
            }
            Console.WriteLine($"{id} files={total-start}");
        }
        if (total == 0) throw new InvalidDataException("No linked HELE outputs.");
        using var writer = new StreamWriter(new FileStream(output, FileMode.CreateNew), new UTF8Encoding(true));
        writer.Write(table);
        Console.WriteLine($"HELE total={total}");
        return 0;
    }

    static void XenonCatalogTests(Action<bool> check)
    {
        using var doc = JsonDocument.Parse("""
        {"source":{"map":"test.map"},"accepted":[
          {"tag":{"tagName":"floor"},"meshes":[{"name":"mode-7-0"}]},
          {"tag":{"tagName":"stone"},"surfaces":[{"texture":{"name":"bitm-8"}}]},
          {"pair":{"package":"1.pkg","key":"p1","name":"icon"},"frames":2}
        ]}
        """);
        var origins = XenonOrigins(doc.RootElement);
        check(origins.Count == 4 && origins["p1-1.texture"].Name == "icon");
        check(origins["mode-7-0.model"].Name == "floor" && origins["bitm-8.texture"].Name == "stone");
        check(TabField("=A\tB\nC") == "'=A B C");
    }
}
