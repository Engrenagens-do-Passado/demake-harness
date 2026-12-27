namespace helengine.demake.unreal3;

internal static partial class Program
{
    static byte[] RareRead(Stream file, long offset, int size)
    {
        if (size < 0 || size > 256 * 1024 * 1024 || offset < 0 || offset > file.Length - size)
            throw new InvalidDataException("Invalid Rare range.");
        file.Position = offset;
        byte[] bytes = new byte[size];
        file.ReadExactly(bytes);
        return bytes;
    }

    static int RareInspect(string source, string pattern, string output)
    {
        using var image = File.OpenRead(source);
        var files = DiscIndex(image).Where(f => f.Name.Contains(pattern, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (files.Length == 0) throw new InvalidDataException("No matching disc entries.");
        var results = files.Select(f =>
        {
            var prefix = RareRead(image, f.Offset, (int)Math.Min(f.Size, 512));
            return new { f.Name, f.Offset, f.Size, magic = Convert.ToHexString(prefix.AsSpan(0, Math.Min(prefix.Length, 4))),
                prefix = Convert.ToHexString(prefix), caff = prefix.AsSpan().IndexOf("CAFF"u8) };
        }).ToArray();
        Save(output, results);
        foreach (var group in results.GroupBy(f => f.magic).OrderByDescending(g => g.Count()).Take(10))
            Console.WriteLine($"{group.Count()} {group.First().Name} {group.First().prefix[..Math.Min(192,group.First().prefix.Length)]}");
        return 0;
    }
}
