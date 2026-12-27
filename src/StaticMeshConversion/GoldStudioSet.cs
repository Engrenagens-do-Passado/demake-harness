using System.Text.Json;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    /// <summary>Imports explicit Studio filenames or all primary candidates in one directory.
    /// An optional secondary directory supplies missing primary files only. Companions stay with their model.</summary>
    public static string ConvertStudioSet(string directory, string output, string selection, string? fallback = null)
    {
        Check(BitConverter.IsLittleEndian && Path.IsPathFullyQualified(directory) &&
              Path.IsPathFullyQualified(output) && !Path.Exists(output) &&
              (fallback == null || Path.IsPathFullyQualified(fallback)) &&
              (selection == "--all" ? fallback == null : Path.IsPathFullyQualified(selection)),
              "Expected absolute model directories, a fresh absolute output and a selection file or --all");
        var primary = StudioFiles(directory);
        var secondary = fallback == null ? null : StudioFiles(fallback);
        var companions = new List<string>();
        string[] files;
        if (selection == "--all")
        {
            files = primary.Keys.OrderBy(x => x,StringComparer.Ordinal).Where(name =>
            {
                if (!StudioCompanion(primary[name])) return true;
                companions.Add(name);
                return false;
            }).ToArray();
        }
        else
        {
            Check(new FileInfo(selection).Length is > 0 and <= 1_048_576, "Invalid Studio selection size");
            files = JsonSerializer.Deserialize<string[]>(File.ReadAllBytes(selection)) ??
                    throw new InvalidDataException("Expected an array of Studio filenames");
        }
        Check(files.Length is > 0 and <= 4096, "Expected between 1 and 4096 Studio models");
        var stems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
            Check(!string.IsNullOrEmpty(file) && stems.Add(StudioStem(file)), "Missing or repeated Studio filename");

        Directory.CreateDirectory(output);
        int converted = 0, missing = 0, rejected = 0, fromFallback = 0;
        long triangles = 0, clips = 0, textures = 0, hitboxes = 0;
        var models = new List<object>();
        foreach (string file in files)
        {
            string source = "primary";
            if (!primary.TryGetValue(file,out var path))
            {
                if (secondary == null || !secondary.TryGetValue(file,out path))
                {
                    models.Add(new {file,status="missing"});
                    missing++;
                    continue;
                }
                source = "fallback";
            }
            try
            {
                var details = JsonSerializer.Deserialize<JsonElement>(ImportStudio(path,output,true));
                models.Add(new {file,source,status="converted",details});
                triangles += details.GetProperty("triangles").GetInt32();
                textures += details.GetProperty("textures").GetInt32();
                clips += details.GetProperty("clips").GetInt32();
                hitboxes += details.GetProperty("hitboxes").GetInt32();
                if (source == "fallback") fromFallback++;
                converted++;
            }
            catch (InvalidDataException e)
            {
                models.Add(new {file,source,status="rejected",reason=e.Message});
                rejected++;
            }
        }
        bool complete = converted == files.Length;
        var summary = new {complete,selected=files.Length,converted,fromFallback,missing,rejected,
                           triangles,textures,clips,hitboxes,companions=companions.Count};
        StudioReport(output,"studio-set.htext",new {summary,models,companions},complete);
        Check(complete,$"Studio set incomplete: {converted}/{files.Length} converted. See studio-set.json");
        return JsonSerializer.Serialize(summary);
    }

    static Dictionary<string,string> StudioFiles(string directory)
    {
        var files = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            if (!Path.GetExtension(path).Equals(".mdl",StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
            Check(files.TryAdd(Path.GetFileName(path),path), "Ambiguous Studio filenames in the model directory");
        }
        return files;
    }

    // A bad signature or version must reach the normal decoder and be reported as rejected.
    static bool StudioCompanion(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length < 76) return false;
        byte[] header = new byte[Math.Min(StudioHeaderSize,stream.Length)];
        stream.ReadExactly(header);
        if (I(header,4) != 10 || I(header,72) != stream.Length) return false;
        return header.AsSpan().StartsWith("IDSQ"u8) ||
               (header.Length == StudioHeaderSize && header.AsSpan().StartsWith("IDST"u8) &&
                I(header,140) == 0 && I(header,180) > 0 && I(header,204) == 0);
    }
}
