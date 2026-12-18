namespace helengine.demake.unreal3;

/// <summary>One verified package layout. Game-specific class payloads belong in downstream readers.</summary>
public interface IPackageLayout {
    string Name { get; }
    bool Accepts(PackageVersion version);
    PackageHeader ReadHeader(byte[] bytes);
    byte[] Expand(byte[] bytes);
    PackageTable Read(string file, string sha256, byte[] expanded);
}

/// <summary>Header facts used for inspection and safe bounds checks, even before opening table data.</summary>
public sealed record PackageHeader(PackageVersion Version, string Layout, int Generations, int TableStart,
    int Names, int Imports, int Exports, int CompressionFlags, int Chunks, int SummaryOffset);

/// <summary>Explicit version dispatch. Neither a package extension nor a nearby version is sufficient.</summary>
public sealed class PackageLayouts {
    readonly IPackageLayout[] Layouts;

    /// <summary>Only variants checked against known layouts are enabled by default.</summary>
    public static PackageLayouts Default { get; } = new(new Tables490(),new LaterTables(536,43,true),new LaterTables(576,21,false),new Tables727(),
        new LaterTables(631,19,false,extended:true),new LaterTables(737,22,false,extended:true),
        new LaterTables(740,26,false,extended:true,allocations:true),
        new LaterTables(801,30,false,extended:true,allocations:true),
        new LaterTables(887,41,false,extended:true,allocations:true));

    public PackageLayouts(params IPackageLayout[] readers) {
        ArgumentNullException.ThrowIfNull(readers);
        if (readers.Length == 0 || readers.Any(r => r == null || string.IsNullOrWhiteSpace(r.Name)))
            throw new ArgumentException("A layout needs a name and a reader.");
        Layouts = readers.ToArray();
    }

    public IPackageLayout? Identify(PackageVersion version) {
        IPackageLayout? match = null;
        foreach (var candidate in Layouts) {
            if (!candidate.Accepts(version)) continue;
            if (match != null) throw new InvalidDataException($"Ambiguous package version {version}: {match.Name}, {candidate.Name}.");
            match = candidate;
        }
        return match;
    }

    public IPackageLayout Require(ReadOnlySpan<byte> prefix) {
        var version = PackageVersion.Read(prefix);
        return Identify(version) ?? throw new InvalidDataException($"Unsupported Unreal package version {version}. No table reader registered.");
    }
}
