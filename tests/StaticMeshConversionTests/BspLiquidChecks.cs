using System.Buffers.Binary;
using helengine.demake.windows;

internal static class BspLiquidChecks
{
    const int Planes = 124, Nodes = Planes + 40, Leaves = Nodes + 48, Models = Leaves + 112;

    static void Int(byte[] b, int p, int i) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(p), i);
    static void Short(byte[] b, int p, short i) => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(p), i);
    static void Float(byte[] b, int p, float f) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(p), f);

    // A dry corridor right of X = 24. On the left the water surface lies at Z = 8.
    // A separate liquid leaf belongs to a submodel, outside the world tree.
    static byte[] Fixture()
    {
        var b = new byte[Models + 128];
        Int(b, 0, 30);
        void Lump(int id, int start, int size)
        {
            Int(b, 4 + id * 8, start);
            Int(b, 8 + id * 8, size);
        }
        Lump(1, Planes, 40);
        Lump(5, Nodes, 48);
        Lump(10, Leaves, 112);
        Lump(14, Models, 128);
        Float(b, Planes, 1);
        Float(b, Planes + 12, 24);
        Float(b, Planes + 28, 1);
        Float(b, Planes + 32, 8);
        Int(b, Planes + 36, 2);
        Int(b, Models + 36, 1);
        Int(b, Nodes + 24, 0);
        Short(b, Nodes + 28, -1);
        Short(b, Nodes + 30, 0);
        Int(b, Nodes, 1);
        Short(b, Nodes + 4, -2);
        Short(b, Nodes + 6, -3);
        for (int i = 0; i < 4; ++i)
        {
            int at = Leaves + 28 * i;
            Int(b, at, i < 2 ? -1 : -3);
            Short(b, at + 10, -16);
            Short(b, at + 14, 64);
            Short(b, at + 16, 16);
            Short(b, at + 18, 32);
        }
        return b;
    }

    static void Reject(byte[] b)
    {
        try { WindowsLibrary.ReadLiquid(b); }
        catch (InvalidDataException) { return; }
        throw new InvalidDataException("Invalid liquid tree accepted.");
    }

    public static void Run()
    {
        var b = Fixture();
        foreach (int type in new[] { -3, -4, -5, -9, -10, -11, -12, -13, -14 })
        {
            Int(b, Leaves + 56, type);
            var liquid = WindowsLibrary.ReadLiquid(b).Single();
            if (liquid.Contents != type || !liquid.Bounds.SequenceEqual(new float[] {0,-16,0,24,16,8}))
                throw new InvalidDataException("Incorrect liquid cut, contents or axis.");
        }
        foreach (int type in new[] { -1, -2, -6, -7, -8, -15 })
        {
            Int(b, Leaves + 56, type);
            if (WindowsLibrary.ReadLiquid(b).Length != 0) throw new InvalidDataException("Unexpected liquid.");
        }
        b = Fixture();
        Float(b, Planes, .6f);
        Float(b, Planes + 4, .8f);
        Int(b, Planes + 16, 4);
        var boxes = WindowsLibrary.ReadLiquid(b);
        if (boxes.Length < 2 || boxes.Any(q => .6 * q.Bounds[3] + .8 * q.Bounds[4] > 24.00001 || q.Bounds[5] > 8))
            throw new InvalidDataException("Liquid extends into the dry half-space.");
        Reject(b[..^1]);
        foreach (var (at, value) in new (int, int)[] {
            (0,29), (44,int.MaxValue), (48,27), (Models+36,2), (Nodes+24,int.MaxValue),
            (Nodes+28,1), (Nodes+28,65531), (Planes,0), (Planes+12,BitConverter.SingleToInt32Bits(float.NaN)),
            (Leaves+56+8,128)
        })
        {
            b = Fixture();
            Int(b, at, value);
            Reject(b);
        }
    }
}
