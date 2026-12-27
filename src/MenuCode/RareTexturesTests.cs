using System.Buffers.Binary;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void RareTextureTests(Action<bool> check)
    {
        byte[] header = new byte[80];
        void Configure(int format, ushort width, ushort height, int size)
        {
            BinaryPrimitives.WriteInt32BigEndian(header, format);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 28);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8), width);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(10), height);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(24), size);
            header[17] = 1;
            header[15] = 1;
        }
        void Reject(byte[] metadata, byte[] bytes)
        {
            try { RareTexture(metadata, bytes); check(false); }
            catch (InvalidDataException) { check(true); }
        }

        // Three independently placed DXT1 blocks exercise endian, tile pipe and Y parity.
        byte[] gpu = new byte[8192];
        Configure(1, 128, 128, gpu.Length);
        gpu[0] = 0xf8;
        gpu[64] = 0x07;
        gpu[65] = 0xe0;
        gpu[17] = 0x1f;
        var surface = RareTexture(header, gpu);
        check(surface.Width == 128 && surface.Height == 128 && surface.Format == "DXT1");
        check(surface.Rgba.AsSpan(0, 4).SequenceEqual(new byte[] {255, 0, 0, 255}));
        check(surface.Rgba.AsSpan(32 * 4, 4).SequenceEqual(new byte[] {0, 255, 0, 255}));
        check(surface.Rgba.AsSpan(128 * 4 * 4, 4).SequenceEqual(new byte[] {0, 0, 255, 255}));
        check(RareTiledAddress(32, 0, 64, 8) == 8192 && RareTiledAddress(0, 32, 64, 8) == 16384);
        byte[] pair = new byte[16384];
        pair[1] = 0x0d;
        pair[8] = 0xf8;
        Configure(2, 128, 128, pair.Length);
        check(RareTexture(header, pair).Rgba.AsSpan(0, 4).SequenceEqual(new byte[] {255, 0, 0, 221}));
        Configure(3, 128, 128, pair.Length);
        check(RareTexture(header, pair).Rgba.AsSpan(0, 4).SequenceEqual(new byte[] {255, 0, 0, 13}));
        pair[9] = 109;
        Configure(12, 128, 128, pair.Length);
        check(RareTexture(header, pair).Rgba.AsSpan(0, 4).SequenceEqual(new byte[] {13, 109, 0, 255}));
        Configure(4, 32, 32, 4096);
        new byte[] {1, 2, 3, 4}.CopyTo(gpu, 0);
        check(RareTexture(header, gpu.AsSpan(0, 4096)).Rgba.AsSpan(0, 4).SequenceEqual(new byte[] {2, 3, 4, 1}));
        Configure(6, 2, 2, 512);
        gpu[256] = 43;
        check(RareTexture(header, gpu.AsSpan(0, 512)).Rgba[11] == 43);
        var two = new byte[132];
        header.CopyTo(two, 0);
        two[17] = 2;
        gpu[512] = 98;
        check(RareFrameCount(two) == 2 && RareTexture(two, gpu.AsSpan(0, 1024), 1).Rgba[3] == 98);
        try { RareTexture(two, gpu.AsSpan(0, 1024), 2); check(false); }
        catch (InvalidDataException) { check(true); }
        Reject(two, new byte[512]);
        two[15] = 2;
        Reject(two, new byte[1024]);
        Reject(header, new byte[300]);
        Reject(new byte[27], gpu);
        Configure(1, 128, 128, 1024);
        Reject(header, gpu);
        Configure(99, 128, 128, 8192);
        Reject(header, gpu);
        Configure(1, 0, 128, 8192);
        Reject(header, gpu);
        Configure(1, 128, 128, 8192);
        header[12] = 1;
        Reject(header, gpu);
    }
}
