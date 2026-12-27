using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record XenonImage(string Source, string Sha256, long DiscOffset, int Size,
        uint ImageBase, uint EntryPoint, string? TitleIdHex, string? MediaIdHex, string? VersionHex,
        ushort Encryption, ushort Compression, Segment[] Sections);

    static (XenonImage Info, byte[] Bytes) ReadXenon(string path, string? expected = null)
    {
        using var file = File.OpenRead(path);
        var entry = Path.GetExtension(path).ToLowerInvariant() is ".iso" or ".000"
            ? DiscIndex(file).Single(f => f.Name.Equals("default.xex", StringComparison.OrdinalIgnoreCase))
            : new DiscFile(path, 0, file.Length);
        if (entry.Size is < 24 or > 536870912) throw new InvalidDataException("Invalid executable size.");
        file.Position = entry.Offset;
        var bytes = new byte[entry.Size];
        file.ReadExactly(bytes);
        string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (expected != null && sha != expected) throw new InvalidDataException("Executable hash changed.");
        return (ParseXenon(bytes, Path.GetFullPath(path), entry.Offset, sha), bytes);
    }

    // Only public XEX2 metadata is available for encrypted or compressed payloads.
    static XenonImage ParseXenon(byte[] bytes, string path, long discOffset, string sha)
    {
        uint Be(int i) => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(i));
        int payload = 0;
        ushort encryption = 0, compression = 0;
        uint imageBase = 0, entry = 0;
        string? title = null, media = null, version = null;
        if (bytes.AsSpan().StartsWith("XEX2"u8))
        {
            if (bytes.Length < 24) throw new InvalidDataException("Short XEX2 header.");
            payload = checked((int)Be(8));
            uint count = Be(20);
            long tableEnd = 24 + 8L * count;
            if (payload >= bytes.Length || tableEnd > payload || count > 4096)
                throw new InvalidDataException("Invalid XEX2 table.");
            var keys = new Dictionary<uint, uint>();
            for (int i = 24; i < tableEnd; i += 8)
                if (!keys.TryAdd(Be(i), Be(i + 4))) throw new InvalidDataException("Duplicate XEX2 field.");
            int Block(uint key, int size)
            {
                if (!keys.TryGetValue(key, out uint offset) || offset < tableEnd || (long)offset + size > payload)
                    throw new InvalidDataException($"Invalid XEX2 field 0x{key:X}.");
                return (int)offset;
            }
            if (!keys.TryGetValue(0x10100, out entry) || !keys.TryGetValue(0x10201, out imageBase))
                throw new InvalidDataException("Missing XEX2 entry or image base.");
            int format = Block(0x3ff, 8);
            if (Be(format) < 8 || Be(format) > payload - format) throw new InvalidDataException("Invalid XEX2 format.");
            encryption = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(format + 4));
            compression = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(format + 6));
            if (keys.ContainsKey(0x40006))
            {
                int execution = Block(0x40006, 24);
                media = Be(execution).ToString("X8");
                version = Be(execution + 4).ToString("X8");
                title = Be(execution + 12).ToString("X8");
            }
        }

        Segment[] code = [];
        if (encryption == 0 && compression == 0)
        {
            using var reader = new PEReader(new MemoryStream(bytes, payload, bytes.Length - payload, false));
            var headers = reader.PEHeaders;
            if ((ushort)headers.CoffHeader.Machine != 0x1f2 || headers.PEHeader is not { Magic: PEMagic.PE32 } pe)
                throw new InvalidDataException("Expected a PowerPC big-endian PE32 image.");
            uint peBase = checked((uint)pe.ImageBase);
            uint peEntry = checked(peBase + (uint)pe.AddressOfEntryPoint);
            if (payload != 0 && (peBase != imageBase || entry != peEntry))
                throw new InvalidDataException("XEX2 and PE mapping disagree.");
            imageBase = peBase;
            entry = peEntry;
            code = headers.SectionHeaders.Where(s => s.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute) &&
                    s.SizeOfRawData > 0).Select(s =>
            {
                int length = s.VirtualSize == 0 ? s.SizeOfRawData : Math.Min(s.SizeOfRawData, s.VirtualSize);
                // Helengine's XEX2 contains an image mapped by RVA. Standalone PE files use raw offsets.
                int offset = payload == 0 ? s.PointerToRawData : checked(payload + s.VirtualAddress);
                if (length < 1 || s.VirtualAddress < 0 || offset < payload || offset > bytes.Length - length ||
                    (long)imageBase + s.VirtualAddress + length > 1L << 32)
                    throw new InvalidDataException("Invalid executable section.");
                return new Segment(s.Name, (uint)s.VirtualAddress, offset, length, true, false);
            }).ToArray();
            if (code.Length == 0) throw new InvalidDataException("No executable sections.");
        }
        return new(path, sha, discOffset, bytes.Length, imageBase, entry, title, media, version, encryption, compression, code);
    }

    static int XenonTarget(string source, string output)
    {
        var image = ReadXenon(source).Info;
        Save(output, image);
        Console.WriteLine($"sha256={image.Sha256} title={image.TitleIdHex} entry=0x{image.EntryPoint:X8} " +
            $"encryption={image.Encryption} compression={image.Compression} code_sections={image.Sections.Length}");
        return 0;
    }

    static int XenonOffset(XenonImage image, uint address, int size)
    {
        if (image.Encryption != 0 || image.Compression != 0)
            throw new InvalidDataException("Metadata only. Code requires an unencrypted, uncompressed image.");
        if (size is <= 0 or > 1048576 || (size & 3) != 0 || (address & 3) != 0)
            throw new InvalidDataException("Supply an aligned PowerPC address and a multiple of four bytes (up to 1 MiB).");
        long rva = (long)address - image.ImageBase;
        var sections = image.Sections.Where(s => rva >= s.Rva && rva + size <= (long)s.Rva + s.Size).ToArray();
        if (sections.Length != 1 || image.Sections.Any(s => s != sections[0] && rva < (long)s.Rva + s.Size && rva + size > s.Rva))
            throw new InvalidDataException("Expected one unambiguous executable range.");
        return checked(sections[0].Offset + (int)(rva - sections[0].Rva));
    }

    static int XenonCode(string target, string start, string length, string output, string[] providers)
    {
        var prior = Load<XenonImage>(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(prior.Sha256);
        var (image, bytes) = ReadXenon(prior.Source, prior.Sha256);
        uint address = checked((uint)Va(start));
        int size = int.Parse(length, System.Globalization.CultureInfo.InvariantCulture);
        int offset = XenonOffset(image, address, size);
        byte[] window = bytes.AsSpan(offset, size).ToArray();
        string? provider = providers.SingleOrDefault();
        if (provider != null && (!Path.IsPathFullyQualified(provider) ||
            Path.GetFileName(provider) is not ("powerpc-eabi-objdump.exe" or "powerpc-eabi-objdump")))
            throw new ArgumentException("Supply a local devkitPPC objdump.");
        NewFolder(output);
        string? providerHash = null;
        if (provider != null)
        {
            providerHash = Hash(provider);
            long delta = (long)address - image.DiscOffset - offset;
            string listing = Path.Combine(output, "code.asm");
            Tool(provider, ["-D", "-z", "-b", "binary", "-m", "powerpc:common", "-EB",
                $"--adjust-vma={delta}", $"--start-address=0x{address:X}", $"--stop-address=0x{(long)address + size:X}", image.Source], listing);
            int at = 0;
            foreach (string line in File.ReadLines(listing))
            {
                var match = Regex.Match(line, @"^\s*([0-9a-fA-F]+):\s+((?:[0-9a-fA-F]{2}\s+){4})");
                if (!match.Success) continue;
                var word = Convert.FromHexString(Regex.Replace(match.Groups[2].Value, @"\s", ""));
                if (at >= size || Va(match.Groups[1].Value) != (ulong)address + (uint)at ||
                    !window.AsSpan(at, 4).SequenceEqual(word)) throw new InvalidDataException("PowerPC listing mismatch.");
                at += 4;
            }
            if (at != size) throw new InvalidDataException("Incomplete PowerPC listing.");
        }
        string cpp = Path.Combine(output, "code.cpp");
        using (var writer = new StreamWriter(new FileStream(cpp, FileMode.CreateNew)))
            writer.Write(XenonLift(address, window));
        Save(Path.Combine(output, "evidence.json"), new { image.Sha256, address, size, fileOffset = offset,
            image.DiscOffset, rangeSha256 = Convert.ToHexStringLower(SHA256.HashData(window)),
            providerHash, pseudocodeSha256 = Hash(cpp), status = "unverified" });
        Console.WriteLine($"PPC 0x{address:X8} words={size / 4} listing_checked={provider != null} {cpp}");
        return 0;
    }
}
