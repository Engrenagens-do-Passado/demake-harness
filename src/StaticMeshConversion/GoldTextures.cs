using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace helengine.demake.windows;

/// <summary>GoldSrc BSP30 miptex and WAD3 type 0x43. Reads only materials declared by the map.</summary>
internal sealed class GoldTextures
{
    readonly record struct Entry(int Width, int Height, ReadOnlyMemory<byte> Bytes);
    readonly Dictionary<string,Entry> entries = new(StringComparer.OrdinalIgnoreCase);

    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    static int Int(ReadOnlySpan<byte> data, int pos) => BinaryPrimitives.ReadInt32LittleEndian(data[pos..]);

    static string Name(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        if (end >= 0) field = field[..end];
        Require(!field.IsEmpty && !field.ContainsAnyExceptInRange((byte)32, (byte)126), "Invalid miptex name");
        return Encoding.ASCII.GetString(field);
    }

    static ReadOnlyMemory<byte> Lump(byte[] bsp, int index)
    {
        int offset = Int(bsp, 4 + index * 8), size = Int(bsp, 8 + index * 8);
        Require(size >= 0 && (size == 0 || offset >= 124) && offset >= 0 && offset <= bsp.Length - size, "Invalid BSP lump");
        return bsp.AsMemory(offset, size);
    }

    /// <param name="gameRoot">Local game data directory containing the WAD files.</param>
    /// <param name="bsp">Map bytes, retained for embedded textures. Keep unchanged during conversion.</param>
    public GoldTextures(string gameRoot, byte[] bsp)
    {
        Require(bsp.Length >= 124 && Int(bsp, 0) == 30, "Expected BSP30");
        var lump = Lump(bsp, 2);
        var data = lump.Span;
        if (data.IsEmpty) return;
        Require(data.Length >= 4, "Missing miptex count");
        int count = Int(data, 0);
        Require(count >= 0 && count <= (data.Length - 4) / 4, "Invalid miptex count");
        var offsets = new List<int>();
        for (int i = 0; i < count; ++i)
        {
            int offset = Int(data, 4 + i * 4);
            if (offset == -1) continue;
            Require(offset >= 4 + count * 4 && offset <= data.Length - 40, "Invalid miptex offset");
            offsets.Add(offset);
        }
        offsets.Sort();
        offsets.Add(data.Length);
        int external = 0;
        for (int i = 0; i + 1 < offsets.Count; ++i)
        {
            int start = offsets[i], size = offsets[i+1] - start;
            Require(size >= 40, "Overlapping miptex headers");
            var header = data.Slice(start, 40);
            string name = Name(header[..16]);
            int w = Int(header, 16), h = Int(header, 20);
            Require(w is > 0 and <= 4096 && h is > 0 and <= 4096 && w % 16 == 0 && h % 16 == 0, "Invalid miptex dimensions");
            bool embedded = Int(header, 24) != 0;
            if (!embedded)
            {
                Require(!header[24..].ContainsAnyExcept((byte)0), "Partial miptex header");
                ++external;
            }
            Require(entries.TryAdd(name, new Entry(w, h, embedded ? lump.Slice(start, size) : default)), "Duplicate miptex name");
        }
        if (external == 0) return;

        // Never open a path from worldspawn. Map only its basenames to files in the supplied root.
        var files = Directory.EnumerateFiles(gameRoot)
            .Where(f => Path.GetExtension(f).Equals(".wad", StringComparison.OrdinalIgnoreCase)
                     && (File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0)
            .ToDictionary(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
        string entities = Encoding.ASCII.GetString(Lump(bsp, 0).Span);
        var wad = Regex.Match(entities, "\"wad\"\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (string path in wad.Groups[1].Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string file = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
            if (files.Remove(file, out var local)) external -= LoadWad(local);
            if (external == 0) break;
        }
    }

    int LoadWad(string file)
    {
        using var stream = File.OpenRead(file);
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        Require(header.StartsWith("WAD3"u8), "Expected WAD3");
        int count = Int(header, 4), dir = Int(header, 8);
        Require(count >= 0 && dir >= 12 && dir + 32L * count <= stream.Length, "Invalid WAD directory");
        Span<byte> row = stackalloc byte[32];
        int found = 0;
        for (int i = 0; i < count; ++i)
        {
            stream.Position = dir + i * 32L;
            stream.ReadExactly(row);
            if (row[12] != 0x43) continue;
            string name = Name(row[16..]);
            if (!entries.TryGetValue(name, out var entry) || !entry.Bytes.IsEmpty) continue;
            int offset = Int(row, 0), size = Int(row, 4);
            Require(row[13] == 0 && size == Int(row, 8), "Compressed WAD miptex unsupported");
            Require(offset >= 12 && size >= 40 && size <= entry.Width * entry.Height * 2 + 816 &&
                    offset <= stream.Length - size && (offset + (long)size <= dir || offset >= dir + count * 32L),
                    "Invalid WAD miptex extent");
            var bytes = new byte[size];
            stream.Position = offset;
            stream.ReadExactly(bytes);
            Require(name.Equals(Name(bytes.AsSpan(0,16)), StringComparison.OrdinalIgnoreCase)
                 && Int(bytes,16) == entry.Width && Int(bytes,20) == entry.Height, "WAD miptex mismatch");
            entries[name] = entry with { Bytes = bytes };
            ++found;
        }
        return found;
    }

    /// <summary>Returns the top mip in row-major RGBA8. Masked materials use index 255 for transparency.</summary>
    public (int Width, int Height, byte[] Rgba)? Read(string material)
    {
        if (!entries.TryGetValue(material, out var entry) || entry.Bytes.IsEmpty) return null;
        var data = entry.Bytes.Span;
        int pixels = entry.Width * entry.Height, end = 40;
        for (int level = 0; level < 4; ++level)
        {
            int offset = Int(data, 24 + 4 * level), size = pixels >> (2 * level);
            Require(offset >= end && offset <= data.Length - size, "Invalid miptex level");
            end = offset + size;
        }
        Require(end <= data.Length - 770 && BinaryPrimitives.ReadUInt16LittleEndian(data[end..]) == 256, "Invalid miptex palette");
        var palette = data.Slice(end + 2, 768);
        var indices = data.Slice(Int(data, 24), pixels);
        var rgba = new byte[pixels * 4];
        bool masked = material.StartsWith('{');
        for (int i = 0; i < pixels; ++i)
        {
            byte index = indices[i];
            palette.Slice(index * 3, 3).CopyTo(rgba.AsSpan(i * 4));
            rgba[i * 4 + 3] = masked && index == 255 ? (byte)0 : (byte)255;
        }
        return (entry.Width, entry.Height, rgba);
    }
}
