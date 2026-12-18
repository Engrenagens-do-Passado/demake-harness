using System.Text;
using System.Security.Cryptography;

namespace helengine.demake.unreal3.Harness;

/// <summary>Literal local search over source, logs and readable data. No shell expansion, binary scans or symlink traversal.</summary>
internal static class TextQuery {
    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase) {
        ".git", ".vs", ".idea", ".ssh", ".aws", "node_modules", "bin", "obj", "cache", "__pycache__", ".nuget"
    };
    static readonly HashSet<string> TextTypes = new(StringComparer.OrdinalIgnoreCase) {
        ".cs",".csproj",".props",".targets",".ps1",".sh",".cmd",".bat",".c",".cpp",".h",".hpp",".inc",".hlsl",".glsl",
        ".md",".txt",".json",".jsonl",".csv",".log",".xml",".ini",".html",".js",".css",".ts",".tsx",".py",".yml",".yaml",".toml"
    };

    internal static int Run(Options options) {
        string root = Path.GetFullPath(options.Need("--raiz"));
        string term = options.Need("--termo");
        string pattern = options.Get("--arquivo");
        Encoding fallback = options.Get("--encoding","utf-8").ToLowerInvariant() switch {
            "utf-8" or "utf8" => new UTF8Encoding(false,true),
            "windows-1252" or "cp1252" => CodePagesEncodingProvider.Instance.GetEncoding(
                1252,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback)
                ?? throw new NotSupportedException("Windows-1252 indisponível nesta instalação."),
            "iso-8859-1" or "latin1" => Encoding.Latin1,
            _ => throw new ArgumentException("Use --encoding utf-8, windows-1252 ou iso-8859-1.")
        };
        using var hits = new Results(options,"texto");
        int files = 0;
        foreach (var path in Walk(root,hits)) {
            if (hits.IsOutput(path) || !Options.Matches(pattern, Path.GetFileName(path)) ||
                (pattern == null && root != path && !TextTypes.Contains(Path.GetExtension(path)))) continue;
            try {
                using var data = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(data, fallback,detectEncodingFromByteOrderMarks:true);
                int number = 0;
                string digest = null;
                while (reader.ReadLine() is string line) {
                    number++;
                    int at = line.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                    if (at < 0) continue;
                    digest ??= Hash(path);
                    int start = Math.Max(0, at - 55);
                    string sample = line.Substring(start, Math.Min(line.Length - start, 200)).Trim();
                    hits.Hit(new { path, line=number, column=at+1, sha256=digest, encoding=reader.CurrentEncoding.WebName, sample },
                        $"{path}({number},{at+1}) {sample}");
                }
                files++;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException) {
                hits.Failed(path + " " + ex.Message);
            }
        }
        return hits.Complete(files, root);
    }

    static string Hash(string path) {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    static IEnumerable<string> Walk(string root, Results hits) {
        if (!Path.Exists(root)) throw new FileNotFoundException("Caminho de busca ausente " + root);
        var paths = new Stack<string>();
        paths.Push(root);
        while (paths.TryPop(out string path)) {
            try {
                var attributes = File.GetAttributes(path);
                if (attributes.HasFlag(FileAttributes.ReparsePoint)) {
                    if (path == root) throw new InvalidDataException("Raiz redirecionada " + path);
                    continue;
                }
                if (attributes.HasFlag(FileAttributes.Directory)) {
                    if (root != path && Skip.Contains(Path.GetFileName(path))) continue;
                    foreach (var child in Directory.GetFileSystemEntries(path).OrderDescending(StringComparer.Ordinal)) paths.Push(child);
                    continue;
                }
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                hits.Failed(path + " " + ex.Message);
                continue;
            }
            yield return path;
        }
    }
}
