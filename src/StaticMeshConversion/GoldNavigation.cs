using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace helengine.demake.windows;

/// <summary>Static, directed navigation from little-endian GoldSrc v16 graphs. Positions and weights are metres.</summary>
public static class GoldNavigation
{
    public sealed record Graph(string Sha256, Node[] Nodes, Link[] Links);
    public sealed record Node(float X, float Y, float Z, int Type);
    public sealed record Link(int From, int To, int Mask, float Cost)
    {
        /// <summary>Local BSP submodel index, if bound. The consumer decides if the link is usable.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ObstacleModel { get; init; }
    }

    // CGraph::FLoadGraph reads a version word, a 32-bit graph header, nodes, links and three caches.
    const int Header = 8400, NodeSize = 88, LinkSize = 24;

    public static Graph Read(string path, float scale) => Parse(File.ReadAllBytes(path), scale);

    static int Int(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]);

    static int? ReadObstacleModel(ReadOnlySpan<byte> edge)
    {
        // CGraph::FSetGraphPointers tests the saved pointer for presence only.
        // The four-byte name may fill its entire field without a trailing NUL.
        var name = edge.Slice(12, 4);
        if (Int(edge, 8) == 0 || name[0] == 0) return null;
        if (name[0] != '*' || name[1] < '1' || name[1] > '9')
            throw new InvalidDataException("Invalid navigation obstacle model.");
        int model = name[1] - '0';
        for (int i = 2; i < name.Length && name[i] != 0; i++)
        {
            if (name[i] < '0' || name[i] > '9')
                throw new InvalidDataException("Invalid navigation obstacle model.");
            model = model * 10 + name[i] - '0';
        }
        return model;
    }

    static float Metres(ReadOnlySpan<byte> bytes, int at, float scale)
    {
        float value = BinaryPrimitives.ReadSingleLittleEndian(bytes[at..]) * scale;
        if (!float.IsFinite(value)) throw new InvalidDataException("Nonfinite navigation coordinate or cost.");
        return value;
    }

    public static Graph Parse(ReadOnlySpan<byte> bytes, float scale)
    {
        if (!float.IsFinite(scale) || scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale));
        if (bytes.Length < Header || Int(bytes, 0) != 16)
            throw new InvalidDataException("Expected a complete v16 navigation header.");

        int n = Int(bytes, 28), l = Int(bytes, 32), routes = Int(bytes, 36), hash = Int(bytes, 0x20c4);
        long length = Header + (long)n * (NodeSize + 16) + (long)l * LinkSize + routes + 2L * hash;
        if (n <= 0 || l < 0 || routes < 0 || hash < 0 || length != bytes.Length)
            throw new InvalidDataException("Invalid navigation table dimensions.");

        var nodes = new Node[n];
        var links = new Link[l];
        int linkTable = Header + n * NodeSize;
        int covered = 0;
        for (int i = 0; i < n; i++)
        {
            var node = bytes.Slice(Header + i * NodeSize, NodeSize);
            int count = Int(node, 32), first = Int(node, 36);
            if (first < 0 || count < 0 || first > l - count || count > l - covered)
                throw new InvalidDataException($"Invalid navigation link span at node {i}.");
            // Use the foot position, not the eye position or the cached route pointers.
            nodes[i] = new(Metres(node, 0, scale), Metres(node, 8, scale), -Metres(node, 4, scale), Int(node, 28));
            covered += count;
            for (int j = first; j < first + count; j++)
            {
                var edge = bytes.Slice(linkTable + j * LinkSize, LinkSize);
                int to = Int(edge, 4), mask = Int(edge, 16);
                float cost = Metres(edge, 20, scale);
                // The source check makes spans disjoint without assuming node order or a reverse edge.
                if (Int(edge, 0) != i || (uint)to >= n || mask is < 1 or > 15 || cost < 0)
                    throw new InvalidDataException($"Invalid navigation link {j} at node {i}.");
                links[j] = new(i, to, mask, cost) { ObstacleModel = ReadObstacleModel(edge) };
            }
        }
        if (covered != l) throw new InvalidDataException("Unreferenced navigation links.");
        return new(Convert.ToHexString(SHA256.HashData(bytes)), nodes, links);
    }
}
