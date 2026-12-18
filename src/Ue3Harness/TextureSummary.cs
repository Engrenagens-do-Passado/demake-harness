using System.Text.Json;
using helengine.demake.unreal3;

namespace helengine.demake.unreal3.Harness;

/// <summary>Read only the summary fields, skipping potentially large per-mip directories.</summary>
internal static class TextureSummary {
    sealed record Row(string Package,string PackageSha256,int Id,string Kind,string Format,int? SelectedMip,
        int Width,int Height,string BulkFile,string BulkSha256,int RgbaBytes,string RgbaSha256,string ExportSha256,
        string Version);
    sealed record Receipt(string Query,Row[] Matches,int Examined,int Count,int Errors,string[] Diagnostics,bool? Complete);
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web) { RespectRequiredConstructorParameters=true };

    static void CheckFile(Dictionary<string,string> seen,string file,string digest) {
        if (!PackageFiles.IsRelative(file) || !IsDigest(digest) || seen.TryGetValue(file,out var previous) && previous!=digest)
            throw new InvalidDataException("Invalid or conflicting file identity in texture report.");
        seen[file]=digest;
    }

    static bool IsDigest(string value)=>value?.Length==64 && value.All(char.IsAsciiHexDigit);

    // This also reads older receipts. Never infer an empty payload from a name or a missing format.
    internal static string Category(string diagnostic) {
        if (diagnostic.EndsWith(": Texture2D has no properties or native payload.",StringComparison.Ordinal)) return "emptyExport";
        if (diagnostic.EndsWith(": Texture2D has properties but no native payload.",StringComparison.Ordinal)) return "propertiesOnly";
        if (diagnostic.EndsWith(" Unknown Unreal package signature.",StringComparison.Ordinal) ||
            diagnostic.EndsWith(": Unknown Unreal package signature.",StringComparison.Ordinal)) return "unknownSignature";
        if (diagnostic.EndsWith(": No available texture mip.",StringComparison.Ordinal)) return "noAvailableMip";
        if (diagnostic.EndsWith(": Invalid mip count.",StringComparison.Ordinal)) return "invalidMipCount";
        if (diagnostic.EndsWith(": Missing texture pixel format.",StringComparison.Ordinal)) return "missingFormat";
        if (diagnostic.Contains(" package-memory-limit:",StringComparison.Ordinal)) return "memoryLimit";
        if (diagnostic.Contains(": External package not uniquely resolved:",StringComparison.Ordinal)) return "unresolvedBulk";
        if (diagnostic.Contains(": Package differs from selected index.",StringComparison.Ordinal)) return "indexMismatch";
        return "other";
    }

    internal static int Run(Stream stream) {
        stream.Position=0;
        var report=JsonSerializer.Deserialize<Receipt>(stream,Json) ?? throw new InvalidDataException("Empty texture receipt.");
        if (report.Query!="textura" || report.Matches==null || report.Diagnostics==null ||
            report.Count!=report.Matches.Length || report.Errors!=report.Diagnostics.Length ||
            report.Examined<report.Count || report.Examined-report.Count>report.Errors ||
            report.Complete!=(report.Errors==0) || report.Diagnostics.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Inconsistent texture report totals.");
        var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var ids=new HashSet<(string File,int Id)>();
        var images=new HashSet<(string Sha,int Width,int Height)>();
        int differentBulkFile=0;
        long bytes=0;
        foreach (var row in report.Matches) {
            if (row==null || row.Id<=0 || row.Kind!="Texture2D" || row.SelectedMip is not (>=0 and <64) ||
                string.IsNullOrWhiteSpace(row.Version) || !IsDigest(row.RgbaSha256) || !IsDigest(row.ExportSha256) ||
                !ids.Add((row.Package,row.Id)) || row.RgbaBytes!=4L*row.Width*row.Height)
                throw new InvalidDataException("Invalid or repeated texture in report.");
            TexturePixels.StorageBytes(row.Format,row.Width,row.Height);
            CheckFile(files,row.Package,row.PackageSha256);
            CheckFile(files,row.BulkFile,row.BulkSha256);
            if (row.BulkFile!=row.Package) differentBulkFile++;
            images.Add((row.RgbaSha256,row.Width,row.Height));
            bytes+=row.RgbaBytes;
        }
        var formats=report.Matches.GroupBy(row=>row.Format).OrderBy(g=>g.Key,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.Count());
        var versions=report.Matches.GroupBy(row=>row.Version).OrderBy(g=>g.Key,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.Count());
        var diagnostics=report.Diagnostics.GroupBy(Category).OrderBy(g=>g.Key,StringComparer.Ordinal).ToArray();
        var failures=diagnostics.ToDictionary(g=>g.Key,g=>g.Count());
        Console.WriteLine(JsonSerializer.Serialize(new { report.Examined, decoded=report.Count, report.Errors,report.Complete,
            packagesWithPixels=report.Matches.Select(r=>r.Package).Distinct().Count(),uniqueImages=images.Count,
            differentBulkFile,rgbaBytes=bytes,formats,versions,failures,examples=diagnostics.Select(g=>g.First()) },Json));
        return report.Errors>0?2:report.Count==0?3:0;
    }
}
