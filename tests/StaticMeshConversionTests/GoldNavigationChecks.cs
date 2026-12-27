using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using helengine.demake.windows;

internal static class GoldNavigationChecks
{
    const int Node = 8400, Edge = Node + 3 * 88;

    static void Put(byte[] data, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), value);
    static void Float(byte[] data, int at, float value) => BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(at), value);

    static void Reject(byte[] data)
    {
        try { GoldNavigation.Parse(data, 1); }
        catch (InvalidDataException) { return; }
        throw new InvalidDataException("Accepted malformed navigation graph.");
    }

    static void CheckObstacleModels(byte[] data)
    {
        // The source has four bytes for the model name. The largest names use all four.
        "*156"u8.CopyTo(data.AsSpan(Edge + 12));
        Put(data, Edge + 24 + 8, 1);
        "*7\0x"u8.CopyTo(data.AsSpan(Edge + 24 + 12));
        "*14\0"u8.CopyTo(data.AsSpan(Edge + 48 + 12)); // No binding marker.

        // Exercise the manifest round trip and the cost-only scene rescale.
        var source = GoldNavigation.Parse(data, 1);
        var graph = JsonSerializer.SerializeToElement(source).Deserialize<GoldNavigation.Graph>()!;
        var scaled = graph.Links.Select(link => link with { Cost = link.Cost * .25f }).ToArray();
        var links = JsonSerializer.SerializeToElement(scaled);
        if (!links[0].TryGetProperty("ObstacleModel", out var full) || full.GetInt32() != 156 ||
            !links[1].TryGetProperty("ObstacleModel", out var shortName) || shortName.GetInt32() != 7 ||
            links[2].TryGetProperty("ObstacleModel", out _) || scaled[0].Cost != 3)
            throw new InvalidDataException("Navigation obstacle identifiers lost or changed during scene scaling.");

        foreach (var name in new[] { "*000", "*1x2", "x123", "*\0\0\0" })
        {
            System.Text.Encoding.ASCII.GetBytes(name, data.AsSpan(Edge + 12, 4));
            Reject(data);
        }
    }

    public static void Run()
    {
        var data = new byte[Edge + 3 * 24 + 3 * 16 + 7 + 5 * 2];
        Put(data, 0, 16);
        Put(data, 28, 3);
        Put(data, 32, 3);
        Put(data, 36, 7);
        Put(data, 0x20c4, 5);
        Float(data, Node, 4);
        Float(data, Node + 4, -8);
        Float(data, Node + 8, 12);
        Float(data, Node + 20, 20);
        Put(data, Node + 28, 1);
        Put(data, Node + 32, 2);
        Put(data, Node + 36, 1);
        Put(data, Node + 88 + 28, 2);
        Put(data, Node + 88 + 32, 1);
        Put(data, Node + 176 + 28, 4);
        Put(data, Node + 176 + 36, 3);
        // Out-of-order adjacency spans, different reverse masks and one zero-cost, one-way link.
        Put(data, Edge, 1);
        Put(data, Edge + 8, -1);
        Put(data, Edge + 16, 3);
        Float(data, Edge + 20, 12);
        Put(data, Edge + 24 + 4, 1);
        Put(data, Edge + 24 + 16, 15);
        Float(data, Edge + 24 + 20, 20);
        Put(data, Edge + 48 + 4, 2);
        Put(data, Edge + 48 + 16, 8);
        var graph = GoldNavigation.Parse(data, .25f);
        if (graph.Sha256 != Convert.ToHexString(SHA256.HashData(data)) || graph.Nodes.Length != 3 ||
            graph.Nodes[0] != new GoldNavigation.Node(1, 3, 2, 1) ||
            !graph.Links.SequenceEqual(new GoldNavigation.Link[] { new(1,0,3,3), new(0,1,15,5), new(0,2,8,0) }))
            throw new InvalidDataException("Navigation graph identity, units or directed edge order.");
        CheckObstacleModels(data.ToArray());

        Reject(data[..(Node - 1)]);
        Reject(data[..^1]);
        Reject([..data, 0]);
        foreach (var (at,value) in new (int, int)[] {
            (0,15), (28,int.MaxValue), (32,-1), (36,-1), (0x20c4,int.MaxValue),
            (Node + 32,1), (Node + 32,-1), (Node + 36,0), (Node + 36,int.MaxValue),
            (Edge,2), (Edge + 4,-1), (Edge + 4,3), (Edge + 16,0), (Edge + 16,16),
            (Node,BitConverter.SingleToInt32Bits(float.NaN)),
            (Edge + 20,BitConverter.SingleToInt32Bits(-1f)),
            (Edge + 20,BitConverter.SingleToInt32Bits(float.PositiveInfinity))
        })
        {
            var invalid = data.ToArray();
            Put(invalid, at, value);
            Reject(invalid);
        }
        foreach (float scale in new[] { 0, -1, float.NaN, float.PositiveInfinity })
        {
            try { GoldNavigation.Parse(data, scale); }
            catch (ArgumentOutOfRangeException) { continue; }
            throw new InvalidDataException($"Accepted invalid navigation scale {scale}.");
        }
    }
}
