using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

/// <summary>Recheck a local reference library against its receipts without following paths contained in JSON.</summary>
internal static class ReferenceInventory {
    static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) {
        ".mp4", ".mkv", ".webm", ".avi", ".mov", ".m4v", ".ts"
    };
    sealed record Summary(FileIdentity File, decimal? Duration, Track[]? Tracks, int? Width, int? Height, string? Failure);
    sealed record Claim(string Role, FileIdentity Expected, string Status);
    sealed record Evidence(string Path, string? Kind, string? YouTubeId, string? Title, bool? Decoded, List<Claim> Claims, string? Failure);

    static IEnumerable<string> Walk(string path) {
        var flags = File.GetAttributes(path);
        if(flags.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Choose the physical path for " + path);
        if(!flags.HasFlag(FileAttributes.Directory)) { yield return path; yield break; }
        foreach(string file in Directory.EnumerateFileSystemEntries(path).Order(StringComparer.Ordinal)) {
            if(File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Unscanned link: " + file);
            foreach(string child in Walk(file)) yield return child;
        }
    }

    internal static string Match(FileIdentity expected, IReadOnlyDictionary<string,FileIdentity> identities) {
        if(!identities.TryGetValue(expected.Path,out var current)) return "outside-selection";
        return expected.Bytes==current.Bytes && string.Equals(expected.Sha256,current.Sha256,StringComparison.OrdinalIgnoreCase)
            ? "verified" : "changed";
    }

    static Evidence Receipt(string path,IReadOnlyDictionary<string,FileIdentity> files) {
        var claims = new List<Claim>();
        try {
            using var input=File.OpenRead(path);
            using var document=JsonDocument.Parse(input);
            var root=document.RootElement;
            if(root.GetProperty("schema").GetInt32()!=1) throw new InvalidDataException("Unknown receipt schema");
            var config=root.GetProperty("config");
            foreach(string role in new[]{"source","window"}) {
                if(!root.TryGetProperty(role,out var value) || value.ValueKind==JsonValueKind.Null)continue;
                var expected=value.Deserialize<FileIdentity>(Program.Json) ?? throw new InvalidDataException("Missing file identity");
                if(string.IsNullOrWhiteSpace(expected.Path) || expected.Bytes<0 || expected.Sha256 is not {Length:64} ||
                    !expected.Sha256.All(char.IsAsciiHexDigit)) throw new InvalidDataException("Invalid receipt identity");
                claims.Add(new(role,expected,Match(expected,files)));
            }
            Program.Require(claims.Any(c=>c.Role=="source"),"No recorded source");
            return new(path,Program.Text(config,"sourceKind"),Program.Text(config,"youTubeId"),Program.Text(config,"title"),
                root.GetProperty("decodePassed").GetBoolean(),claims,null);
        } catch(Exception error) when(error is InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException) {
            return new(path,null,null,null,null,claims,error.Message);
        }
    }

    static async Task<Summary> Inspect(string ffprobe,FileIdentity file) {
        if(!Extensions.Contains(Path.GetExtension(file.Path)))return new(file,null,null,null,null,null);
        try {
            var probe=await Program.Run(ffprobe,["-v","error","-protocol_whitelist","file","-show_entries",
                "format=start_time,duration,format_name:stream=index,codec_type,codec_name,width,height,time_base,start_time,duration,avg_frame_rate,r_frame_rate,nb_frames,sample_rate,channels",
                "-of","json","-i",file.Path],120);
            Program.Successful(probe);
            var media=Program.Parse(probe.StandardOutput);
            Program.Require(media.DurationSeconds is >0 && media.Tracks.Any(t=>t.Type=="video"),"Missing video or duration");
            var video=media.Raw.GetProperty("streams").EnumerateArray().First(s=>Program.Text(s,"codec_type")=="video");
            return new(file,media.DurationSeconds,media.Tracks,video.GetProperty("width").GetInt32(),video.GetProperty("height").GetInt32(),null);
        } catch(Exception error) when(error is InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException) {
            return new(file,null,null,null,null,error.Message);
        }
    }

    internal static async Task<int> Run(string toolDirectory,string output,string[] roots) {
        Program.Require(roots.Length>0 && roots.All(p=>Path.IsPathFullyQualified(p) && !p.StartsWith(@"\\"))
            && Path.IsPathFullyQualified(output) && !Path.Exists(output),"Select local roots and a fresh absolute report path");
        string ffprobe=Path.Combine(toolDirectory,"ffprobe.exe");
        Program.Require(Path.IsPathFullyQualified(ffprobe) && File.Exists(ffprobe),"Select an absolute FFmpeg directory");
        var comparer=OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal;
        var selected=roots.Select(Path.GetFullPath).SelectMany(Walk).Distinct(comparer).Order(StringComparer.Ordinal).ToArray();
        Program.Require(selected.Length>0,"Empty selection");
        var files=new Dictionary<string,FileIdentity>(comparer);
        var rows=new List<Summary>();
        foreach(var path in selected) {
            var id=Program.Identity(path);
            files.Add(path,id);
            var row=await Inspect(ffprobe,id);
            rows.Add(row);
            if(row.Tracks!=null)Console.WriteLine($"video {row.Duration}s {row.Width}x{row.Height} {Path.GetFileName(path)}");
        }
        var receipts=selected.Where(p=>Path.GetFileName(p).Equals("receipt.json",StringComparison.OrdinalIgnoreCase))
            .Select(path=>Receipt(path,files)).ToArray();
        var claims=receipts.SelectMany(r=>r.Claims).ToArray();
        var duplicates=files.Values.GroupBy(f=>f.Sha256).Where(group=>group.Count()>1)
            .Select(group=>new {sha256=group.Key,paths=group.Select(f=>f.Path).ToArray()}).ToArray();
        foreach(var file in files.Values) {
            var end=new FileInfo(file.Path);
            Program.Require(end.Exists && end.Length==file.Bytes && end.LastWriteTimeUtc==file.LastWriteTimeUtc,
                "File changed during inspection: "+file.Path);
        }
        int verified=claims.Count(c=>c.Status=="verified"), unselected=claims.Count(c=>c.Status=="outside-selection");
        int problems=receipts.Count(r=>r.Failure!=null)+claims.Count(c=>c.Status=="changed")+rows.Count(r=>r.Failure!=null);
        Program.WriteNew(output,new { schema=1, createdUtc=DateTime.UtcNow, roots, entries=rows, receipts, duplicates,
            verified, unselected, problems, probe=Program.Identity(ffprobe),
            scope="SHA-256 of selected files and container metadata only. Decode flags describe the original window check. No media is copied." });
        Console.WriteLine($"Inventory files={files.Count} videos={rows.Count(r=>r.Tracks!=null)} receipts={receipts.Length} verified={verified} outside={unselected} problems={problems}");
        return problems>0 ? 1 : unselected>0 ? 2 : 0;
    }
}
