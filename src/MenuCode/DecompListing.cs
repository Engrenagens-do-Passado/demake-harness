using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record DecompIndex(string Tool, string Version, DecompSymbol[] Functions);
    sealed record DecompSymbol(string Name, string BinarySha256, string Architecture, string Address, int Size,
        string Sha256, string Status, int InstructionCount, string? AssemblyFile, string? AssemblySha256,
        string? PseudocodeFile, string? PseudocodeSha256, int? RenderedExact = null, int? UnmodeledInstructions = null,
        string? Confidence = null, string[]? Warnings = null, DecompRelocation[]? Relocations = null);
    sealed record DecompRelocation(string Address, string Target, string Original, string Loaded);
    readonly record struct DecompKey(string Binary, uint Va);
    sealed record DecompInstruction(string Bytes, string Text, string Mnemonic, string? Target, string? Slot, bool Invalid);
    sealed record CodeGap(string Address, int Size);
    sealed record DecompListing(DecompSymbol Source, int FileOffset, int ListedBytes, int PseudocodeLines, CodeGap[] Gaps,
        [property: JsonIgnore] SortedDictionary<uint, DecompInstruction> Instructions,
        [property: JsonIgnore] string? Pseudocode);

    static string DecompVa(uint va) => $"0x{va:x8}";

    static uint ParseDecompVa(string address)
    {
        if (address.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) address = address[2..];
        if (address.Length is < 1 or > 8 || !uint.TryParse(address, NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out uint va)) throw new InvalidDataException("Invalid 32-bit VA.");
        return va;
    }

    // Only explicit immediate jump and call operands. Do not infer indirect targets from displacements.
    static string? DecompTarget(bool powerpc, string mnemonic, string text)
    {
        if (powerpc ? !mnemonic.StartsWith('b') : !(mnemonic.StartsWith('j') || mnemonic == "call")) return null;
        int last = text.LastIndexOfAny([' ', '\t', ',']);
        if (last < 0 || text.Contains('[')) return null;
        string arg = text[(last + 1)..];
        if (arg.EndsWith('h') || arg.EndsWith('H')) arg = arg[..^1];
        else if (arg.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) arg = arg[2..];
        else return null;
        return uint.TryParse(arg, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint va)
            ? DecompVa(va) : null;
    }

    static string? DecompText(string directory, string? name, string? sha)
    {
        if (name == null && sha == null) return null;
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(['\\','/',':']) >= 0 ||
            name != Path.GetFileName(name) || string.IsNullOrEmpty(sha))
            throw new InvalidDataException("Expected one hashed sibling text file per artifact.");
        string path = Path.Combine(directory, name);
        var file = new FileInfo(path);
        if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length > 16 * 1024 * 1024)
            throw new InvalidDataException("Expected a regular text file up to 16 MiB.");
        byte[] data = File.ReadAllBytes(path);
        if (!Convert.ToHexStringLower(SHA256.HashData(data)).Equals(sha, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Artifact changed: {name}");
        return new UTF8Encoding(false, true).GetString(data).TrimStart('\ufeff');
    }

    static DecompListing DecompRead(DecompSymbol symbol, DecompElf elf, string? assembly, string? pseudocode)
    {
        uint start = ParseDecompVa(symbol.Address);
        if (string.IsNullOrWhiteSpace(symbol.Name) || string.IsNullOrWhiteSpace(symbol.Status) ||
            !elf.Architecture.Equals(symbol.Architecture, StringComparison.OrdinalIgnoreCase) ||
            !elf.Sha256.Equals(symbol.BinarySha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid symbol or different executable.");
        int offset = elf.Offset(start, symbol.Size);
        var code = elf.Code(start, symbol.Size);
        if (!Convert.ToHexStringLower(SHA256.HashData(code)).Equals(symbol.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Function bytes changed: {symbol.Name}");
        bool ppc = elf.Architecture == "powerpc:be:32";
        var map = new SortedDictionary<uint, DecompInstruction>();
        var slots = (symbol.Relocations ?? []).ToDictionary(x => ParseDecompVa(x.Address));
        using var lines = new StringReader(assembly ?? "");
        while (lines.ReadLine() is string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string[] cells = raw.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (cells.Length != 3 || cells[1].Length is < 2 or > 30)
                throw new InvalidDataException($"Invalid listing row for {symbol.Name}.");
            uint va = ParseDecompVa(cells[0]);
            var bytes = Convert.FromHexString(cells[1]);
            if (va < start || (long)va + bytes.Length > (long)start + code.Length ||
                (ppc && (bytes.Length != 4 || va % 4 != 0)))
                throw new InvalidDataException($"Instruction outside symbol or misaligned at {DecompVa(va)}.");
            var expected = code.Slice((int)(va - start), bytes.Length);
            bool changed = !expected.SequenceEqual(bytes);
            string? slot = null;
            if (changed)
            {
                for (int i = 0; i <= bytes.Length - 4; i++)
                {
                    uint address = va + (uint)i;
                    if (!slots.TryGetValue(address, out var rel) ||
                        !Convert.ToHexStringLower(expected).Equals(rel.Original, StringComparison.OrdinalIgnoreCase) ||
                        !cells[1].Equals(rel.Loaded, StringComparison.OrdinalIgnoreCase)) continue;
                    slot = elf.Slot(va, address, expected, bytes);
                    if (slot == null) continue;
                    slots.Remove(address);
                    break;
                }
            }
            string mnemonic = cells[2].Split((char[]?)null, 2)[0].ToLowerInvariant();
            string? target = DecompTarget(ppc, mnemonic, cells[2]);
            if (!map.TryAdd(va, new(cells[1].ToLowerInvariant(), cells[2], mnemonic, target, slot, changed && slot == null)))
                throw new InvalidDataException("Duplicate instruction VA.");
        }
        if (map.Count != symbol.InstructionCount || slots.Count > 0 ||
            symbol.RenderedExact < 0 || symbol.RenderedExact > map.Count ||
            symbol.UnmodeledInstructions < 0 || symbol.UnmodeledInstructions > map.Count)
            throw new InvalidDataException($"Inconsistent instruction or relocation evidence for {symbol.Name}.");
        var gaps = new List<CodeGap>();
        long at = start;
        foreach (var (va, instruction) in map)
        {
            if (va < at) throw new InvalidDataException("Overlapping instructions.");
            if (va > at) gaps.Add(new(DecompVa((uint)at), (int)(va - at)));
            at = (long)va + instruction.Bytes.Length / 2;
        }
        long end = (long)start + code.Length;
        if (at < end) gaps.Add(new(DecompVa((uint)at), (int)(end - at)));
        int lineCount = pseudocode?.Split('\n').Count(line => !string.IsNullOrWhiteSpace(line)) ?? 0;
        return new(symbol, offset, symbol.Size - gaps.Sum(x => x.Size), lineCount, gaps.ToArray(), map, pseudocode);
    }
}
