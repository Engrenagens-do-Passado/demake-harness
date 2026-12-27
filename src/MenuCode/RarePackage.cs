using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record RarePart(int Id, int Offset, int Size, int Section);
    sealed record RareSection(string Name, int Start, int Size, int Stored);
    sealed record RareBundle(string Package, int Index, int BundleId, string[] Names, RareSection[] Sections, RarePart[] Parts, bool Compressed);
    static int RareInt(byte[] b, int pos)
    {
        if (pos < 0 || pos > b.Length - 4) throw new InvalidDataException("Field outside Rare table.");
        return BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(pos));
    }

    static byte[] RareExpand(byte[] b, int start, int stored, int length, bool compressed)
    {
        if (stored < 0 || start < 0 || start > b.Length - stored || length < 0 || length > 256 * 1024 * 1024)
            throw new InvalidDataException("Invalid CAFF stream size.");
        if (!compressed && length == stored) return b.AsSpan(start, length).ToArray();
        if (!compressed) throw new InvalidDataException("Raw CAFF sizes differ.");
        using var reader = new ZLibStream(new MemoryStream(b, start, stored, false), CompressionMode.Decompress);
        byte[] result = new byte[length];
        reader.ReadExactly(result);
        if (reader.ReadByte() != -1) throw new InvalidDataException("CAFF stream exceeds declared size.");
        return result;
    }

    static string RareString(byte[] table, int pos, int end)
    {
        if (pos < 0 || pos >= end || end > table.Length) throw new InvalidDataException("Invalid CAFF string pointer.");
        int length = table.AsSpan(pos, end - pos).IndexOf((byte)0);
        if (length < 0 || length > 4096) throw new InvalidDataException("Invalid CAFF string.");
        return Encoding.Latin1.GetString(table, pos, length);
    }

    // The offsets within the section table are relative to their respective string pools.
    static RareBundle RareParse(byte[] package, string name, int index)
    {
        checked
        {
            int entry = 8 + index * 12;
            int id = RareInt(package, entry);
            int pos = RareInt(package, entry + 4), len = RareInt(package, entry + 8);
            if (pos < 8 + 12 * RareInt(package, 4) || len < 120 || pos > package.Length - len)
                throw new InvalidDataException("CAFF outside PKG.");
            if (!package.AsSpan(pos, 20).StartsWith("CAFF07.08.06.0036\0"u8) || package[pos + 72] != 1)
                throw new InvalidDataException("Unsupported CAFF: " + Convert.ToHexString(package.AsSpan(pos, 20)));
            int header = RareInt(package, pos + 20);
            int names = RareInt(package, pos + 28), parts = RareInt(package, pos + 32);
            int types = package[pos + 73], compression = package[pos + 74];
            int typeBytes = RareInt(package, pos + 76);
            if (header < 120 || header > len || compression > 1 || names is < 0 or > 200000 ||
                parts is < 0 or > 500000 || types is 0 or > 32 || typeBytes < 0)
                throw new InvalidDataException("Unsupported CAFF header.");
            int plain = RareInt(package, pos + 80);
            int stored = compression == 1 ? RareInt(package, pos + 96) : plain;
            int reloc = RareInt(package, pos + (compression == 1 ? 116 : 100));
            if (stored < 0 || reloc < 0 || header + stored + reloc > len || plain > 33554432)
                throw new InvalidDataException("Invalid CAFF table sizes.");
            var table = RareExpand(package, pos + header, stored, plain, compression == 1);
            int data = pos + header + stored + reloc;
            int typeStrings = types * 33;
            int labels = typeStrings + typeBytes;
            var sections = new RareSection[types];
            for (int i = 0; i < types; i++)
            {
                int p = i * 33;
                int size = RareInt(table, p + 9);
                int packed = compression == 1 ? RareInt(table, p + 29) : size;
                if (size < 0 || packed < 0 || data + packed > pos + len)
                    throw new InvalidDataException("Invalid CAFF section sizes.");
                sections[i] = new(RareString(table, typeStrings + RareInt(table, p), labels), data, size, packed);
                data += packed;
            }
            int strings = labels + 4 + names * 4;
            int adb = strings + RareInt(table, labels);
            int rows = adb + 4 + RareInt(table, adb);
            if (strings > adb || rows < adb + 4 || rows + parts * 14 > table.Length)
                throw new InvalidDataException("Invalid CAFF asset offsets.");
            var assets = new string[names];
            for (int i = 0; i < names; i++)
                assets[i] = RareString(table, strings + RareInt(table, labels + 4 + i * 4), adb);
            var slices = new RarePart[parts];
            for (int i = 0; i < parts; i++)
            {
                int p = rows + i * 14;
                int asset = RareInt(table, p), start = RareInt(table, p + 4), size = RareInt(table, p + 8);
                int section = table[p + 12] - 1;
                if (asset < 1 || asset > names || section < 0 || section >= types ||
                    start < 0 || size < 0 || start > sections[section].Size - size)
                    throw new InvalidDataException($"Invalid CAFF slice {i} asset={asset} section={section} start={start} size={size}.");
                slices[i] = new(asset, start, size, section);
            }
            return new(name, index, id, assets, sections, slices, compression == 1);
        }
    }

    static int RareCount(byte[] package)
    {
        int count = RareInt(package, 4);
        if (RareInt(package, 0) is not (1 or 2) || count is <= 0 or > 65536 || 8 + 12 * count > package.Length)
            throw new InvalidDataException("Unsupported Xbox PKG table.");
        return count;
    }
}
