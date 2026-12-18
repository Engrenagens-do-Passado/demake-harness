using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>The version copied from the first eight bytes, before selecting an object serializer.</summary>
public readonly record struct PackageVersion(ushort Version, ushort Licensee, bool BigEndian) {
    /// <summary>Unreal package signature, interpreted with the package's own byte order.</summary>
    public const uint Tag = 0x9e2a83c1;

    /// <summary>The native pair as an unsigned stamp, independent of host endianness.</summary>
    public uint Stamp => ((uint)Licensee << 16) | Version;

    /// <summary>Byte order of fixed-width numbers in this package.</summary>
    public string ByteOrder => BigEndian ? "BE" : "LE";

    /// <summary>Inspect just the prefix. A valid signature alone does not establish UE3 table compatibility.</summary>
    public static PackageVersion Read(ReadOnlySpan<byte> header) {
        if (header.Length < 8) throw new InvalidDataException("Truncated Unreal package signature or version.");
        bool big = BinaryPrimitives.ReadUInt32LittleEndian(header) != Tag;
        if (big && BinaryPrimitives.ReadUInt32BigEndian(header) != Tag)
            throw new InvalidDataException("Unknown Unreal package signature.");
        var stamp = big ? BinaryPrimitives.ReadUInt32BigEndian(header[4..]) : BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        return new((ushort)stamp,(ushort)(stamp >> 16),big);
    }

    /// <summary>Read just the original stamp without opening tables or allocating a full package.</summary>
    public static PackageVersion Inspect(string path) {
        using var file = File.OpenRead(path);
        Span<byte> bytes = stackalloc byte[8];
        file.ReadExactly(bytes);
        return Read(bytes);
    }

    /// <summary>Human-readable variant for logs, including byte order.</summary>
    public override string ToString() => $"{Version}/{Licensee} {ByteOrder} (0x{Stamp:x8})";
}
