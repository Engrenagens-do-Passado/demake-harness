using System.IO.Enumeration;

namespace helengine.demake.unreal3;

/// <summary>Source-tree enumeration explicitly shared by probes, checks and index construction.</summary>
public static class PackageFiles {
    public const int MaximumBytes = 512 << 20;

    public static bool IsRelative(string? path) => !string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path) &&
        !path.Contains('\\') && !path.Contains(':') && !path.Any(char.IsControl) &&
        path.Split('/').All(s => s is not ("" or "." or ".."));

    public static string[] List(string root, string? pattern = null) {
        root = Path.GetFullPath(root);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var result = new List<string>();
        var todo = new Stack<string>();
        todo.Push(root);
        while (todo.Count > 0) {
            string item = todo.Pop();
            var attrs = File.GetAttributes(item);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Please choose a source without redirected paths: " + item);
            if ((attrs & FileAttributes.Directory) != 0) {
                foreach (var child in Directory.EnumerateFileSystemEntries(item)) todo.Push(child);
            } else {
                var name = Path.GetRelativePath(root,item).Replace(Path.DirectorySeparatorChar,'/');
                if (!IsRelative(name)) throw new InvalidDataException("Unsafe package path: " + name);
                if (pattern == null || FileSystemName.MatchesSimpleExpression(pattern,name,true)) result.Add(name);
            }
        }
        if (result.Distinct(StringComparer.OrdinalIgnoreCase).Count() != result.Count)
            throw new InvalidDataException("Ambiguous source tree, including case variants.");
        result.Sort(StringComparer.Ordinal);
        return result.ToArray();
    }

    /// <summary>Bound input allocations even if a file changes size while it is being opened.</summary>
    public static byte[] Read(string path) {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaximumBytes) throw new InvalidDataException($"Package exceeds {MaximumBytes} bytes.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() >= 0) throw new InvalidDataException("File changed during read.");
        return bytes;
    }

    public static string Digest(string path) {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
    }
}
