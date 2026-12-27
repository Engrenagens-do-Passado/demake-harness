using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    /// <summary>The project selects brushes by revision. Independent geometry remains at its model origin.</summary>
    public sealed record BspMapPlan(string Name, string Sha256, int[] Merged, int[] Independent, string? NavigationSha256 = null);

    public static BspMapPlan[] ReadMapPlan(string path)
    {
        var maps = JsonSerializer.Deserialize<BspMapPlan[]>(File.ReadAllBytes(path), new JsonSerializerOptions
        {
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException("Missing BSP map set");
        Check(maps.Length > 0, "Empty BSP map set");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var map in maps)
        {
            if (map?.Name == null || map.Sha256 == null || map.Merged == null || map.Independent == null)
                throw new InvalidDataException("Missing BSP revision or brush list");
            Check(Regex.IsMatch(map.Name, @"\A[A-Za-z0-9_-]{1,128}\z") && names.Add(map.Name),
                "Invalid or repeated BSP name");
            Check(Regex.IsMatch(map.Sha256, @"\A[0-9A-Fa-f]{64}\z"), "Expected BSP SHA256");
            Check(map.NavigationSha256 == null || Regex.IsMatch(map.NavigationSha256, @"\A[0-9A-Fa-f]{64}\z"),
                "Expected navigation graph SHA256");
            var seen = new HashSet<int>();
            foreach (int brush in map.Merged.Concat(map.Independent))
                Check(brush > 0 && seen.Add(brush), "Invalid or repeated brush");
        }
        return maps;
    }

    /// <summary>Convert a revision-pinned set. The completion manifest is written after all HELE readbacks.</summary>
    public static string ConvertBspSet(string mapsDirectory, string output, string profile)
    {
        Check(Path.IsPathFullyQualified(mapsDirectory) && Path.IsPathFullyQualified(output) && !Path.Exists(output),
            "Use an absolute maps directory and a fresh absolute output");
        var maps = ReadMapPlan(profile);
        var results = new List<object>();
        foreach (var map in maps)
        {
            var poses = map.Merged.Select(id => new BrushPose(id,0,0,0))
                .Concat(map.Independent.Select(id => new BrushPose(id,0,0,0,true))).ToArray();
            string summary = ConvertBsp(Path.Combine(mapsDirectory, map.Name+".bsp"),
                Path.Combine(output, map.Name), poses, map.Sha256, map.NavigationSha256);
            results.Add(new { map.Name, map.Sha256, map.NavigationSha256, summary=JsonSerializer.Deserialize<JsonElement>(summary) });
        }
        using var file = File.Open(Path.Combine(output,"maps.json"), FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, results, new JsonSerializerOptions { WriteIndented = true });
        return JsonSerializer.Serialize(new { levels=results.Count, output });
    }
}
