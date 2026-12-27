using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static ulong Va(string x) => ulong.Parse(x.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? x[2..] : x, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    static (Findings, byte[]) Input(string report)
    {
        var record = Load<Findings>(report);
        var contents = File.ReadAllBytes(record.Path);
        if (record.Sha256 != Convert.ToHexStringLower(SHA256.HashData(contents))) throw new InvalidDataException("Wrong build");
        return (record, contents);
    }

    static int Offset(Findings image, ulong a, int length, bool? code = null)
    {
        if (a < image.ImageBase || a - image.ImageBase > uint.MaxValue || length < 1) throw new InvalidDataException("Invalid address.");
        uint rva = (uint)(a - image.ImageBase);
        var s = image.Sections.Single(s => rva >= s.Rva && (long)rva - s.Rva <= s.Size - length && (code == null || code == s.Code));
        return checked(s.Offset + (int)(rva - s.Rva));
    }

    // Operand locations are raw candidates. Validate instruction boundaries and the owner separately.
    static int FindClass(string report, string cls)
    {
        var (f, data) = Input(report);
        if (cls.Length < 4 || cls[0] is not ('U' or 'A') || !f.Registrations().Any(p => p.Name.StartsWith(cls + "exec", StringComparison.Ordinal) || p.Name.StartsWith("int" + cls + "exec", StringComparison.Ordinal)))
            throw new InvalidDataException("Supply an Unreal class present in the menu registration index.");
        var sites = new HashSet<ulong>();
        foreach (var s in f.Sections.Where(x => x.Data && !x.Code))
            foreach (var enc in new[] { System.Text.Encoding.Unicode, System.Text.Encoding.ASCII })
            {
                var value = enc.GetBytes(cls[1..] + "\0");
                int size = enc.GetByteCount("A");
                for (int pos = s.Offset; pos <= s.Offset + s.Size - value.Length;)
                {
                    int offset = data.AsSpan(pos, s.Offset + s.Size - pos).IndexOf(value);
                    if (offset < 0) break;
                    pos += offset;
                    var address = f.ImageBase + s.Rva + (uint)(pos - s.Offset);
                    sites.Add(address);
                    if (pos >= s.Offset + size && data.AsSpan(pos - size, size).SequenceEqual(enc.GetBytes(cls[..1]))) sites.Add(address - (uint)size);
                    Console.WriteLine($"{s.Name} {enc.WebName} suffix=0x{address:x}");
                    pos += value.Length;
                }
            }
        return Refs(report, sites.Take(32).Select(x => x.ToString("x")).ToArray());
    }
    static int Refs(string report, string[] targets)
    {
        var (image, bytes) = Input(report);
        var requested = targets.Select(Va).Distinct().ToArray();
        foreach (var expected in requested)
        {
            int hits = 0;
            Console.Write($"0x{expected:x}");
            foreach (var section in image.Sections.Where(s => s.Code || s.Data))
            {
                int size = image.PointerSize;
                for (int i = 0; i <= section.Size - 4; i++)
                {
                    var data = bytes.AsSpan(section.Offset + i);
                    var site = image.ImageBase + section.Rva + (uint)i;
                    uint value = BinaryPrimitives.ReadUInt32LittleEndian(data);
                    bool abs = size == 4 ? value == expected : i <= section.Size - 8 && BinaryPrimitives.ReadUInt64LittleEndian(data) == expected;
                    bool rel = section.Code && (size == 8 || (i > 0 && bytes[section.Offset + i - 1] is 0xe8 or 0xe9)) &&
                        unchecked((ulong)((long)site + 4 + (int)value)) == expected;
                    if (!abs && !rel) continue;
                    if (++hits <= 24) Console.Write($" {section.Name}/{(abs ? "ptr" : "rel")}@{site:x}");
                }
            }
            Console.WriteLine($" hits={hits}");
        }
        return 0;
    }
    static int View(string report, string va, string count)
    {
        var (f, data) = Input(report);
        int w = f.PointerSize;
        ulong start = Va(va);
        int n = int.Parse(count, CultureInfo.InvariantCulture);
        if (n < 1 || n > 256) throw new ArgumentException("Limit view to 256 pointers");
        int pos = Offset(f, start, n * w, false);
        for (int i = 0; i < n; i++)
        {
            var span = data.AsSpan(pos + i * w);
            ulong entry = w == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(span) : BinaryPrimitives.ReadUInt64LittleEndian(span);
            var where = f.Sections.SingleOrDefault(s => entry >= f.ImageBase + s.Rva && entry - f.ImageBase - s.Rva < (ulong)s.Size);
            var name = f.Names.SingleOrDefault(s => entry == f.ImageBase + s.Rva)?.Name;
            Console.WriteLine($"{start + (ulong)(i * w):x} +{i * w:x} {entry:x} {where?.Name} {name}");
        }
        return 0;
    }
}
