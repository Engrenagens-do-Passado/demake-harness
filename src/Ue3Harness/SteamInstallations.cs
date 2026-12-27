using Microsoft.Win32;

namespace helengine.demake.unreal3.Harness;

/// <summary>Local installation discovery only. Never opens profiles, account data, clients or executable files.</summary>
internal static class SteamInstallations {
    static string Root() {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates;
        if (OperatingSystem.IsWindows()) {
            candidates = [
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string,
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath",null) as string,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam")
            ];
        } else {
            candidates = [Path.Combine(home,".local/share/Steam"), Path.Combine(home,".steam/steam"),
                Path.Combine(home,".var/app/com.valvesoftware.Steam/.local/share/Steam"),Path.Combine(home,"Library/Application Support/Steam")];
        }
        return candidates.FirstOrDefault(c=>!string.IsNullOrWhiteSpace(c) && Directory.Exists(Path.Combine(c,"steamapps"))) ??
            throw new DirectoryNotFoundException("Indique a pasta Steam ou steamapps em --raiz.");
    }

    /// @brief Resolve the Steam root and registered library paths for local inventory consumers.
    internal static IEnumerable<string> Libraries(string root) {
        string primary = Path.GetFileName(root).Equals("steamapps",StringComparison.OrdinalIgnoreCase) ? root : Path.Combine(root,"steamapps");
        if (!Directory.Exists(primary)) throw new DirectoryNotFoundException(primary);
        yield return primary;
        string path = Path.Combine(primary,"libraryfolders.vdf");
        if (!File.Exists(path)) yield break;
        if (SteamManifest.Read(path).GetValueOrDefault("libraryfolders") is not Dictionary<string,object> record)
            throw new InvalidDataException("libraryfolders.vdf incompleto.");
        foreach (var item in record) {
            if (!uint.TryParse(item.Key,out _)) continue;
            var folder = item.Value is Dictionary<string,object> fields ? fields.GetValueOrDefault("path") as string : item.Value as string;
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
                throw new InvalidDataException("Caminho de biblioteca Steam inválido.");
            yield return Path.GetFullPath(Path.Combine(folder,"steamapps"));
        }
    }

    static string Field(Dictionary<string,object> fields, string key) =>
        fields.GetValueOrDefault(key) as string ?? throw new InvalidDataException("Campo ausente " + key);

    public static int Run(Options options, Action<uint,string> onReady = null) {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Get("--raiz") ?? Root()));
        var names = options.Get("--nome",options.Get("--app") != null ? "*" : "").Split('|',StringSplitOptions.TrimEntries);
        if (names.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Informe padrões de nome separados por |.");
        var ids = new HashSet<uint>();
        if (options.Get("--app") is string requested)
            foreach (string token in requested.Split(',')) {
                if (!uint.TryParse(token,out uint id) || id==0 || !ids.Add(id)) throw new ArgumentException("ID de app inválido ou repetido.");
            }
        int examined=0;
        using var hits = new Results(options,"steam");
        foreach (var library in Libraries(root).Distinct(OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal)) {
            string[] files;
            try {
                files=Directory.GetFiles(library,"appmanifest_*.acf").Order(StringComparer.Ordinal).ToArray();
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                hits.Failed(library + " " + ex.Message);
                continue;
            }
            foreach (string path in files) {
                if (ids.Count > 0 && (!uint.TryParse(Path.GetFileNameWithoutExtension(path).AsSpan("appmanifest_".Length),out var requestedId) || !ids.Contains(requestedId))) continue;
                examined++;
                try {
                    if (SteamManifest.Read(path).GetValueOrDefault("AppState") is not Dictionary<string,object> item)
                        throw new InvalidDataException("AppState ausente.");
                    string name = Field(item,"name");
                    if (!names.Any(pattern=>Options.Matches(pattern,name))) continue;
                    if (!uint.TryParse(Field(item,"appid"),out var appId) || !uint.TryParse(Field(item,"StateFlags"),out var flags) ||
                        !Path.GetFileName(path).Equals($"appmanifest_{appId}.acf",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Identidade de manifesto inválida.");
                    string folder = Field(item,"installdir");
                    if (!PackageFiles.IsRelative(folder) || folder.Contains('/')) throw new InvalidDataException("Pasta de jogo inválida.");
                    string location = Path.GetFullPath(Path.Combine(library,"common",folder));
                    bool present = Directory.Exists(location), ready = present && (flags & 4) != 0;
                    long? downloaded = Size(item,"BytesDownloaded"), planned = Size(item,"BytesToDownload");
                    long? staged = Size(item,"BytesStaged"), toStage = Size(item,"BytesToStage");
                    if (ready && flags == 4 && !(planned > 0 && !(downloaded >= planned)) &&
                        !(toStage > 0 && !(staged >= toStage))) onReady?.Invoke(appId,location);
                    string progress = planned > 0 && downloaded.HasValue ? $" download={downloaded}/{planned}" : "";
                    hits.Hit(new {appId,name,path=location,manifest=path,flags,present,ready,downloaded,planned,staged,toStage},
                        $"{appId} {name} local={(ready?"sim":"incompleto")} flags={flags}{progress} {location}");
                } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.DecoderFallbackException) {
                    hits.Failed(Path.GetFileName(path) + " " + ex.Message);
                }
            }
        }
        return hits.Complete(examined,"manifestos-locais");
    }

    static long? Size(Dictionary<string,object> item, string field) =>
        long.TryParse(item.GetValueOrDefault(field) as string,out long n) && n>=0 ? n : null;
}
