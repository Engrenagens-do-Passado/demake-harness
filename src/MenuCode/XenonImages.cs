using System.Buffers.Binary;
using System.Security.Cryptography;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    // BLF records have a four-byte type, inclusive big-endian size and two version fields.
    static (int Offset, int Size, bool Png) BlfImage(ReadOnlySpan<byte> data)
    {
        if (!data.StartsWith("_blf"u8)) throw new InvalidDataException("Missing BLF header.");
        int position = 0, offset = -1, size = 0;
        bool png = false;
        while (position < data.Length)
        {
            var chunk = data[position..];
            if (chunk.Length < 12) throw new InvalidDataException("Truncated BLF record.");
            int length = BinaryPrimitives.ReadInt32BigEndian(chunk[4..]);
            if (length < 12 || length > chunk.Length) throw new InvalidDataException("Invalid BLF length.");
            if (chunk.StartsWith("mapi"u8))
            {
                if (offset >= 0 || length < 24) throw new InvalidDataException("Ambiguous or short map image.");
                size = BinaryPrimitives.ReadInt32BigEndian(chunk[16..]);
                var payload = chunk[20..length];
                bool jpeg = payload.StartsWith((ReadOnlySpan<byte>)[0xff, 0xd8, 0xff]) &&
                    payload.EndsWith((ReadOnlySpan<byte>)[0xff, 0xd9]);
                png = payload.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]) &&
                    payload.EndsWith((ReadOnlySpan<byte>)[73, 69, 78, 68, 174, 66, 96, 130]);
                if (size != length - 20 || !(jpeg || png))
                    throw new InvalidDataException("Unsupported map image payload: " + Convert.ToHexString(chunk[12..24]));
                offset = position + 20;
            }
            position += length;
            if (chunk.StartsWith("_eof"u8) && position == data.Length && offset >= 0) return (offset, size, png);
        }
        throw new InvalidDataException("Missing map image or final BLF record.");
    }

    static int XenonImages(string source, string output)
    {
        using var iso = File.OpenRead(source);
        var files = DiscIndex(iso).Where(f => f.Name.EndsWith(".blf", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (files.Length == 0) throw new InvalidDataException("Disc contains no BLF files.");
        NewFolder(output);
        var textures = new List<object>();
        var receipts = new List<object>();
        var rejected = new List<object>();
        foreach (var file in files)
        {
            try
            {
                if (file.Size > 16777216) throw new InvalidDataException("BLF exceeds 16 MiB.");
                byte[] bytes = new byte[file.Size];
                iso.Position = file.Offset;
                iso.ReadExactly(bytes);
                var (offset, size, png) = BlfImage(bytes);
                string name = Path.ChangeExtension(file.Name, null);
                string path = $"image-{textures.Count:D4}" + (png ? ".png" : ".jpg");
                var image = bytes.AsSpan(offset, size);
                using (var stream = new FileStream(Path.Combine(output, path), FileMode.CreateNew))
                    stream.Write(image);
                textures.Add(png ? new { name, png = path } : new { name, jpeg = path });
                receipts.Add(new { file, path, offset, size, sha256 = Convert.ToHexStringLower(SHA256.HashData(image)) });
            }
            catch (InvalidDataException e) { rejected.Add(new { file, error = e.Message }); }
        }
        Save(Path.Combine(output, "images.json"), new { textures, models = Array.Empty<object>() });
        Save(Path.Combine(output, "images-source.json"), new { receipts, rejected });
        Console.WriteLine($"BLF files={files.Length} images={textures.Count} rejected={rejected.Count}");
        return rejected.Count == 0 ? 0 : 2;
    }
}
