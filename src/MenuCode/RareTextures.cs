using System.Buffers.Binary;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record RareSurface(int Width, int Height, string Format, byte[] Rgba);

    // Xbox 360 dbTexture_s (PinataTex.cpp / PinataTex.h in OlieGamerTV/CAFFeinated).
    // Input spans are the CPU record and its matching GPU allocation, both relative to the resource.
    static int RareFrameCount(ReadOnlySpan<byte> header)
    {
        if (header.Length < 28) throw new InvalidDataException("Truncated dbTexture header.");
        int count = header[17];
        if (header[12] != 0) throw new InvalidDataException($"Unsupported dbTexture type {header[12]} (expected direct 2D).");
        if (count < 1 || header.Length != 28 + 52 * count ||
            BinaryPrimitives.ReadInt32BigEndian(header[4..]) != 28 ||
            BinaryPrimitives.ReadInt32BigEndian(header[20..]) != 0)
            throw new InvalidDataException("Unsupported dbTexture frame table or GPU base.");
        return count;
    }

    static RareSurface RareTexture(ReadOnlySpan<byte> header, ReadOnlySpan<byte> pixels, int frame = 0)
    {
        int count = RareFrameCount(header);
        if ((uint)frame >= count) throw new InvalidDataException("Frame outside dbTexture table.");
        int format = BinaryPrimitives.ReadInt32BigEndian(header);
        int width = BinaryPrimitives.ReadUInt16BigEndian(header[8..]);
        int height = BinaryPrimitives.ReadUInt16BigEndian(header[10..]);
        int frameSize = BinaryPrimitives.ReadInt32BigEndian(header[24..]);
        if (width is < 1 or > 4096 || height is < 1 or > 4096)
            throw new InvalidDataException($"Invalid dbTexture size {width}x{height}.");
        if (header[15] != 1 && Math.Min(width, height) <= 16)
            throw new InvalidDataException("Ambiguous packed mip tail for a small dbTexture.");
        if (frameSize <= 0 || (long)frameSize * count != pixels.Length)
            throw new InvalidDataException($"Invalid dbTexture frame stride {frameSize} x {count} in {pixels.Length} bytes.");
        pixels = pixels.Slice(frame * frameSize, frameSize);

        string name = format switch
        {
            1 => "DXT1", 2 => "DXT3", 3 => "DXT5", 4 => "A8R8G8B8", 5 => "X8R8G8B8",
            6 => "LIN_A8R8G8B8", 7 => "LIN_X8R8G8B8", 8 => "L8",
            12 => "DXN", _ => throw new InvalidDataException($"Unsupported dbTexture format {format}.")
        };
        int block = format is 1 or 2 or 3 or 12 ? 4 : 1;
        int stride = format switch { 1 => 8, 2 or 3 or 12 => 16, 8 => 1, _ => 4 };
        int columns = (width + block - 1) / block;
        int rows = (height + block - 1) / block;
        bool tiled = format is not (6 or 7);
        int pitch = tiled ? (columns + 31) & ~31 : ((columns * stride + 255) & ~255) / stride;
        if (columns * rows * stride > frameSize)
            throw new InvalidDataException("Frame is smaller than the requested mip.");
        byte[] linear = new byte[columns * rows * stride];
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < columns; x++)
        {
            int from = tiled ? RareTiledAddress(x, y, pitch, stride) : (y * pitch + x) * stride;
            if (from > frameSize - stride)
                throw new InvalidDataException("Texture storage extends outside its GPU frame.");
            int to = (y * columns + x) * stride;
            if (block == 4)
            {
                // Xbox 360 DXT data is byte-swapped within each 16-bit word.
                for (int b = 0; b < stride; b++) linear[to + b] = pixels[from + (b ^ 1)];
            }
            else if (format == 8) linear[to] = pixels[from];
            else
            {
                linear[to] = pixels[from + 1];
                linear[to + 1] = pixels[from + 2];
                linear[to + 2] = pixels[from + 3];
                linear[to + 3] = format is 5 or 7 ? (byte)255 : pixels[from];
            }
        }
        string? codec = format switch
        {
            1 => "PF_DXT1", 2 => "PF_DXT3", 3 => "PF_DXT5", 8 => "PF_G8", 12 => "PF_BC5", _ => null
        };
        return new(width, height, name, codec == null ? linear : TexturePixels.Rgba(codec, width, height, linear));
    }

    // Xenos 2D addressing in blocks, including bank and pipe selection. See Xenia Canary
    // f21ebd49, gpu/texture_address.h (Tiled2D). The high address bits select 32x32 macrotiles.
    static int RareTiledAddress(int x, int y, int pitch, int bytes)
    {
        int macro = (y / 32) * (pitch / 32) + x / 32;
        int local = (y / 2 % 8) * 8 + x % 8;
        int offset = (macro * 64 + local) * bytes;
        int pipe = ((x >> 3) ^ (y >> 2 & 2)) & 3;
        return (offset & 15) | ((y & 1) << 4) | ((offset & 16) << 1) | (pipe << 6) |
            ((offset & 224) << 3) | ((y & 16) << 7) | ((offset & ~255) << 4);
    }
}
