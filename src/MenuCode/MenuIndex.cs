using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace helengine.demake.unreal3;

// Read-only catalog of menu-related identifiers and adjacent native registration candidates.
// A name in a data section never implies that a function is reachable at runtime.
internal sealed record UiName(string Name, string Encoding, string Section, int FileOffset, uint Rva);
internal sealed record UiPair(string Name, uint NameRva, uint EntryRva, uint ProcedureRva, int ConsecutivePairs);
internal sealed record Segment(string Name, uint Rva, int Offset, int Size, bool Code, bool Data);
internal sealed record Findings(string Id, string Path, string Sha256, string Machine, ulong ImageBase, int PointerSize,
    Segment[] Sections, UiName[] Names, UiPair[] Pairs)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MenuQuery? Query { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InitializedRow[]? Initialized { get; init; }
    public IEnumerable<UiPair> Registrations() => Pairs.Concat((Initialized ?? []).Select(r => r.Pair));
}

internal static class MenuIndex
{
    static readonly Regex Theme = new(
        @"menu|frontend|front_end|campaign|difficulty|selectprofile|loadprofile|chooseprofile|selectgame|newgame|loadgame|savegame|startgame|startnew|choosegame|storymode|screensave|option(s|page|scene)|pressstart|confirmquit|confirmexit|quitgame|exitgame|gameplaysettings|UIScene|UIAction|UIInteraction|UISubmenu|UIDataStore|UIWidget|UIComp_Event|UIObject|UIList|MenuItem|UIButton|GFxMovie(Player|Menu)|OnPressed|OnClicked|OnSubmit|ButtonClick|ButtonPressed|AcceptButton|CancelButton|HandleAccept|HandleBack|HandleInputKey|HandleInputAxis|ProcessInputKey|SubmitSelection|SubmitButton|SliderChanged|ValueChanged|SelectItem|ShowSettings|ApplySettings|DisplaySettings|Brightness|AudioSettings|VideoSettings|ControlSettings|LanguageWarning|GoreWarning|Overwrite|ResetToDefaults",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static Findings Read(string id, string file, MenuQuery? query = null)
    {
        if (!Path.IsPathFullyQualified(file) || !File.Exists(file)) throw new FileNotFoundException(file);
        if (new FileInfo(file).Length > 512L * 1024 * 1024) throw new InvalidDataException("Menu host exceeds analysis limit.");
        var bytes = File.ReadAllBytes(file);
        using var reader = new PEReader(new MemoryStream(bytes, false));
        var image = reader.PEHeaders.PEHeader ?? throw new BadImageFormatException("PE header required.");
        var machine = reader.PEHeaders.CoffHeader.Machine;
        int size = (machine, image.Magic) switch
        {
            (Machine.I386, PEMagic.PE32) => 4,
            (Machine.Amd64, PEMagic.PE32Plus) => 8,
            _ => throw new BadImageFormatException("Expected x86 or x64 PE.")
        };
        var sections = reader.PEHeaders.SectionHeaders.Where(h => h.SizeOfRawData > 0).Select(h =>
            new Segment(h.Name, checked((uint)h.VirtualAddress), h.PointerToRawData,
                h.VirtualSize == 0 ? h.SizeOfRawData : Math.Min(h.VirtualSize, h.SizeOfRawData),
                h.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute),
                h.SectionCharacteristics.HasFlag(SectionCharacteristics.MemRead) && h.Name is not (".rsrc" or ".reloc" or ".pdata"))).ToArray();
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var (names, pairs) = Analyze(bytes, image.ImageBase, size, sections, query?.AdditionalNames(sha));
        return Program.WithInitializers(new(id, file, sha, machine.ToString(), image.ImageBase,
            size, sections, names, pairs) { Query = query }, bytes);
    }

    internal static (UiName[], UiPair[]) Analyze(byte[] bytes, ulong imageBase, int width, Segment[] sections, Regex? extra = null)
    {
        if (width is not (4 or 8)) throw new InvalidDataException("Unsupported pointer width.");
        foreach (var s in sections)
            if (s.Offset < 0 || s.Size < 0 || s.Offset > bytes.Length - s.Size || s.Rva + (long)s.Size > uint.MaxValue)
                throw new InvalidDataException("Section outside original file.");
        var names = new Dictionary<uint, UiName>();
        foreach (var s in sections.Where(s => s.Data && !s.Code))
            foreach (int step in new[] { 1, 2 })
            {
                int end = s.Offset + s.Size;
                for (int at = s.Offset; at <= end - step;)
                {
                    int start = at;
                    while (at <= end - step && bytes[at] is >= 32 and <= 126 && (step == 1 || bytes[at + 1] == 0)) at += step;
                    int length = at - start;
                    if (at <= end - step && bytes[at] == 0 && (step == 1 || bytes[at + 1] == 0) && length >= 5 * step && length <= 240 * step)
                    {
                        string name = (step == 1 ? Encoding.ASCII : Encoding.Unicode).GetString(bytes, start, length);
                        if ((Theme.IsMatch(name) || extra?.IsMatch(name) == true) && !name.Contains('\\') && !name.Contains("://", StringComparison.Ordinal))
                        {
                            uint rva = s.Rva + (uint)(start - s.Offset);
                            names.TryAdd(rva, new(name, step == 1 ? "ascii" : "utf16le", s.Name, start, rva));
                        }
                    }
                    at += step;
                }
            }
        var entries = new List<UiPair>();
        bool IsCode(uint rva)
        {
            foreach (var s in sections) if (s.Code && rva >= s.Rva && rva - s.Rva < s.Size) return true;
            return false;
        }
        bool IsStringStart(uint rva)
        {
            foreach (var s in sections) if (s.Data && !s.Code && rva >= s.Rva && (long)rva - s.Rva + 10 < s.Size)
            {
                int i = s.Offset + (int)(rva - s.Rva);
                int stride = bytes[i + 1] == 0 ? 2 : 1;
                for (int j = 0; j < 4; j++)
                    if (bytes[i + j * stride] is < 32 or > 126 || (stride == 2 && bytes[i + j * stride + 1] != 0)) return false;
                return true;
            }
            return false;
        }
        uint Pointer(int index)
        {
            ulong value = width == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(index))
                : BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(index));
            return value < imageBase || value - imageBase > uint.MaxValue ? uint.MaxValue : (uint)(value - imageBase);
        }
        foreach (var s in sections.Where(s => s.Data && !s.Code))
        {
            int end = s.Offset + s.Size;
            for (int at = s.Offset; at <= end - 2 * width; at += width)
            {
                if (!names.TryGetValue(Pointer(at), out var item)) continue;
                uint proc = Pointer(at + width);
                if (!IsCode(proc)) continue;
                int count = 1;
                foreach (int sign in new[] { -1, 1 })
                    for (int d = 1; d <= 5; d++)
                    {
                        int other = at + sign * d * width * 2;
                        if (other < s.Offset || other > end - 2 * width || !IsCode(Pointer(other + width)) || !IsStringStart(Pointer(other))) break;
                        count++;
                    }
                entries.Add(new(item.Name, item.Rva, s.Rva + (uint)(at - s.Offset), proc, count));
            }
        }
        return (names.Values.OrderBy(n => n.Rva).ToArray(), entries.ToArray());
    }
}
