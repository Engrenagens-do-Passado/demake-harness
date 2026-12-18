namespace helengine.demake.unreal3;

/// <summary>Native signed UE3 identifiers and byte ranges into a verified, losslessly expanded package.</summary>
public sealed record PackageTable(string File, string Sha256, int ExpandedBytes, string ExpandedSha256,
    PackageTable.Import[] Imports, PackageTable.Export[] Exports) {
    public sealed record Import(int Id, string Kind, string Name, int Parent, string ClassPackage);
    public sealed record Export(int Id, string Kind, string Name, int Parent, int Class, int Super,
        int Archetype, ulong Flags, int Offset, int Bytes, string Sha256);

    /// <summary>Decode only after an exact version match. The SHA-256 identifies the original, possibly compressed, file.</summary>
    public static PackageTable Read(string file, string hash, byte[] expanded) =>
        PackageLayouts.Default.Require(expanded).Read(file,hash,expanded);

    /// <summary>Input must be an unwrapped package. A caller may supply additional verified layouts.</summary>
    public static PackageTable Open(string file, byte[] bytes, PackageLayouts? layouts = null) {
        var layout = (layouts ?? PackageLayouts.Default).Require(bytes);
        var raw = layout.Expand(bytes);
        return layout.Read(file,Hash(bytes),raw);
    }

    public static string Hash(ReadOnlySpan<byte> data) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data));

    /// <summary>Resolve signed UE3 outers with exact FNames, never a partial name match.</summary>
    public string ObjectPath(int id) {
        var visited = new HashSet<int>();
        var names = new Stack<string>();
        bool local = id > 0;
        while (id != 0) {
            if (id > Exports.Length || id < -Imports.Length || !visited.Add(id))
                throw new InvalidDataException("Invalid object ancestry in " + File);
            if (id > 0) {
                var item = Exports[id-1];
                names.Push(item.Name);
                id = item.Parent;
            } else {
                var item = Imports[-1-id];
                names.Push(item.Name);
                id = item.Parent;
            }
        }
        if (local) names.Push(System.IO.Path.GetFileNameWithoutExtension(File));
        return string.Join('.', names);
    }
}
