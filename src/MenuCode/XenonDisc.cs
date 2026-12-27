using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record DiscFile(string Name, long Offset, long Size);

    // XDVDFS directory nodes use little-endian sectors and child offsets in four-byte units.
    static DiscFile[] DiscIndex(Stream image)
    {
        const int sector = 2048;
        long partition = -1;
        byte[] header = new byte[28];
        foreach (long start in new long[] { 0, 0xfb20, 0x20600, 0x2080000, 0xfd90000 })
        {
            image.Position = start + 32 * sector;
            if (image.Length - image.Position < header.Length) continue;
            image.ReadExactly(header);
            if (!header.AsSpan(0, 20).SequenceEqual("MICROSOFT*XBOX*MEDIA"u8)) continue;
            partition = start;
            break;
        }
        if (partition < 0) throw new InvalidDataException("Expected an XDVDFS image.");
        long Offset(ReadOnlySpan<byte> b) => partition + sector * (long)BinaryPrimitives.ReadUInt32LittleEndian(b);
        var pending = new Stack<DiscFile>();
        pending.Push(new("", Offset(header.AsSpan(20)), BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(24))));
        var visited = new HashSet<long>();
        var files = new List<DiscFile>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var text = Encoding.GetEncoding(1252);
        while (pending.TryPop(out var directory))
        {
            if (directory.Size is < 14 or > 33554432 || directory.Offset > image.Length - directory.Size ||
                !visited.Add(directory.Offset) || directory.Name.Length > 2048)
                throw new InvalidDataException("Invalid or circular XDVDFS directory.");
            image.Position = directory.Offset;
            var data = new byte[directory.Size];
            image.ReadExactly(data);
            var nodes = new Stack<int>();
            var seen = new HashSet<int>();
            nodes.Push(0);
            while (nodes.TryPop(out int at))
            {
                if (at > data.Length - 14 || !seen.Add(at)) throw new InvalidDataException("Invalid XDVDFS node.");
                var row = data.AsSpan(at);
                foreach (int child in new int[] { BinaryPrimitives.ReadUInt16LittleEndian(row), BinaryPrimitives.ReadUInt16LittleEndian(row[2..]) })
                    if (child != 0) nodes.Push(child * 4);
                if (row[13] == 0 || row[13] > row.Length - 14) throw new InvalidDataException("Invalid XDVDFS name.");
                string leaf = text.GetString(row.Slice(14, row[13]));
                string path = directory.Name + leaf;
                if (leaf is "." or ".." || leaf.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
                    !paths.Add(path) || paths.Count > 500000)
                    throw new InvalidDataException("Unsafe, ambiguous or excessive XDVDFS entries.");
                long offset = Offset(row[4..]), size = BinaryPrimitives.ReadUInt32LittleEndian(row[8..]);
                if (offset > image.Length - size) throw new InvalidDataException("File outside disc: " + path);
                if ((row[12] & 16) == 0) files.Add(new(path, offset, size));
                else if (size > 0) pending.Push(new(path + "/", offset, size));
            }
        }
        return files.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    static int XenonDisc(string source, string output, string[] maps)
    {
        using var iso = File.OpenRead(source);
        var files = DiscIndex(iso);
        var selected = maps.Select(name =>
        {
            if (!name.EndsWith(".map", StringComparison.OrdinalIgnoreCase) ||
                !System.Text.RegularExpressions.Regex.IsMatch(name, @"\A[a-zA-Z0-9_-]+[.][mM][aA][pP]\z"))
                throw new ArgumentException("Supply individual map basenames.");
            return files.Single(f => Path.GetFileName(f.Name).Equals(name, StringComparison.OrdinalIgnoreCase));
        }).Distinct().ToArray();
        NewFolder(output);
        Save(Path.Combine(output, "disc.json"), new { source = Path.GetFullPath(source), iso.Length, files });
        Console.WriteLine($"XDVDFS files={files.Length} maps={files.Count(f => f.Name.EndsWith(".map", StringComparison.OrdinalIgnoreCase))}");
        var buffer = new byte[1024 * 1024];
        foreach (var f in selected)
        {
            string path = Path.Combine(output, Path.GetFileName(f.Name));
            iso.Position = f.Offset;
            using var dest = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (long left = f.Size; left > 0;)
            {
                int n = (int)Math.Min(left, buffer.Length);
                iso.ReadExactly(buffer.AsSpan(0, n));
                hash.AppendData(buffer, 0, n);
                dest.Write(buffer, 0, n);
                left -= n;
            }
            string sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
            Save(path + ".json", new { file = f, sha256 });
            Console.WriteLine($"{f.Name} bytes={f.Size} sha256={sha256}");
        }
        return 0;
    }
}
