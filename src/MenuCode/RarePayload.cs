using System.Buffers.Binary;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    /// <summary>
    /// One CAFF slice. Block and Asset are zero based. Offset is relative to
    /// the uncompressed section. The label includes its timestamp and revision.
    /// </summary>
    internal sealed record RarePayload(string Package, int Block, int Asset, string Name, string Section,
        int Offset, byte[] Data);

    /// <summary>
    /// Read one standalone CAFF at a known boundary, using the same checks as a
    /// PKG block. The temporary header is in memory only. Offsets stay relative
    /// to the decoded section, including when the physical block is padded.
    /// </summary>
    internal static IEnumerable<RarePayload> RareStandalone(byte[] caff, string name,
        Func<string, bool> select, string section = ".data")
        => RarePayloads(RareEnvelope(caff), name, select, section);

    /// <summary>Read the labels for actual parts without expanding the CPU or GPU payloads.</summary>
    internal static string[] RareStandaloneNames(byte[] caff, string name)
    {
        var bundle = RareParse(RareEnvelope(caff), name, 0);
        return bundle.Parts.Select(part => part.Id).Distinct().Order()
            .Select(id => bundle.Names[id - 1]).ToArray();
    }

    static byte[] RareEnvelope(byte[] caff)
    {
        const int envelope = 20;
        if (caff.Length is < 120 or > 256 * 1024 * 1024)
            throw new InvalidDataException("Invalid standalone CAFF length.");
        byte[] bytes = new byte[envelope + caff.Length];
        BinaryPrimitives.WriteInt32BigEndian(bytes, 1);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(12), envelope);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), caff.Length);
        caff.CopyTo(bytes, envelope);
        return bytes;
    }

    /// <summary>
    /// Read named slices without an ISO or a GPU. This is deliberately agnostic
    /// to the schema of the game. Preserve distinct parts of the same asset.
    /// </summary>
    internal static IEnumerable<RarePayload> RarePayloads(byte[] bytes, string package,
        Func<string, bool> select, string section = ".data")
    {
        ArgumentNullException.ThrowIfNull(select);
        int count = RareCount(bytes);
        for (int block = 0; block < count; block++)
        {
            var bundle = RareParse(bytes, package, block);
            var expanded = new byte[bundle.Sections.Length][];
            foreach (var part in bundle.Parts)
            {
                var stream = bundle.Sections[part.Section];
                if (!string.Equals(stream.Name, section, StringComparison.Ordinal)) continue;
                int asset = part.Id - 1;
                string name = bundle.Names[asset];
                if (!select(name)) continue;
                var data = expanded[part.Section] ??= RareExpand(bytes, stream.Start, stream.Stored, stream.Size,
                    bundle.Compressed);
                yield return new RarePayload(package, block, asset, name, stream.Name, part.Offset,
                    data.AsSpan(part.Offset, part.Size).ToArray());
            }
        }
    }
}
