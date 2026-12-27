using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record XeniaFunction(uint Start, uint End, string Symbol, SortedDictionary<uint,uint> Words);
    sealed record XeniaSpan(string Address, int FileOffset, int SizeBytes, string Sha256);
    sealed record XeniaCall(string Site, string Target);

    static uint XeniaHex(string s) => uint.Parse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    // PPCHIRBuilder::Emit attaches both guest addresses and words as debug comments.
    // Compiler passes may discard some of those comments. Never recover them from nearby HIR.
    static XeniaFunction ParseXenia(string module, uint fileAddress, string text)
    {
        var header = new Regex(@"^; (.+?) fn ([\dA-Fa-f]{8})-([\dA-Fa-f]{8})(?: (.*))?$", RegexOptions.CultureInvariant);
        var instruction = new Regex(@"^; ([\dA-Fa-f]{8}) ([\dA-Fa-f]{8})(?:\s.*)?$", RegexOptions.CultureInvariant);
        bool entry = false;
        XeniaFunction? function = null;
        using var lines = new StringReader(text);
        while (lines.ReadLine() is string source)
        {
            string line = source.Trim();
            if (line == "<entry>:")
            {
                if (entry) throw new InvalidDataException("Multiple entry blocks.");
                entry = true;
            }
            if (!line.StartsWith("; ", StringComparison.Ordinal)) continue;
            var h = header.Match(line);
            if (h.Success)
            {
                if (!entry || function != null || !string.Equals(h.Groups[1].Value,module,StringComparison.Ordinal))
                    throw new InvalidDataException("Unexpected Xenia module or duplicate function header.");
                uint start = XeniaHex(h.Groups[2].Value), end = XeniaHex(h.Groups[3].Value);
                if (start != fileAddress || end < start || ((start | end) & 3) != 0 || end - start >= 1048576)
                    throw new InvalidDataException("Invalid function extent or filename.");
                function = new(start, end, h.Groups[4].Value, new());
                continue;
            }
            var i = instruction.Match(line);
            if (!i.Success) continue;
            uint address = XeniaHex(i.Groups[1].Value);
            if (function == null || address < function.Start || address > function.End || (address & 3) != 0 ||
                !function.Words.TryAdd(address, XeniaHex(i.Groups[2].Value)))
                throw new InvalidDataException($"Invalid or repeated source address {address:X8}.");
        }
        if (function == null || !function.Words.ContainsKey(fileAddress))
            throw new InvalidDataException("Missing Xenia header or source annotation at entry.");
        return function;
    }

    static List<XeniaSpan> VerifyXenia(XeniaFunction function, XenonImage image, byte[] bytes)
    {
        int offset = XenonOffset(image, function.Start, checked((int)(function.End - function.Start) + 4));
        List<XeniaSpan> spans = [];
        uint first = function.Start, last = first;
        void Record()
        {
            int size = checked((int)(last - first) + 4);
            int pos = offset + (int)(first - function.Start);
            spans.Add(new($"{first:X8}",pos,size,Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(pos,size)))));
        }
        foreach (var (address, word) in function.Words)
        {
            int pos = offset + (int)(address - function.Start);
            if (BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos,4)) != word)
                throw new InvalidDataException($"Guest word differs from executable at {address:X8}.");
            if (address - last > 4) { Record(); first = address; }
            last = address;
        }
        Record();
        return spans;
    }

    static string XeniaView(XeniaFunction function, List<XeniaCall> calls, out int unsupported)
    {
        int length = checked((int)(function.End - function.Start) + 4);
        var labels = new HashSet<uint>();
        var statements = new Dictionary<uint,string>();
        unsupported = 0;
        foreach (var (pc, word) in function.Words)
        {
            string? code = XenonStatement(pc,word,function.Start,length,labels);
            if (code == null) unsupported++;
            statements.Add(pc,code ?? $"unsupported(0x{word:X8});");
            if (code != null && Regex.Match(code, @"\bsub_([A-F0-9]{8})\(\)") is {Success:true} call)
                calls.Add(new($"{pc:X8}",call.Groups[1].Value));
        }
        var output = new StringBuilder();
        output.AppendLine("// Xenia PPC annotations checked against the executable. Unverified C++ pseudocode.");
        output.AppendLine("// Only observed words. No inferred instructions, parameter types or gameplay.");
        output.AppendLine($"void sub_{function.Start:X8}()").AppendLine("{");
        bool gap = false;
        for (int i=0; i<length; i+=4)
        {
            uint pc = function.Start+(uint)i;
            if (labels.Contains(pc)) output.AppendLine($"L_{pc:X8}:");
            if (statements.TryGetValue(pc,out string? code))
            {
                output.AppendLine($"    {code,-48} // {pc:X8}  {function.Words[pc]:X8}");
                gap = false;
            }
            else
            {
                if (!gap || labels.Contains(pc)) output.AppendLine($"    unobserved(0x{pc:X8});");
                gap = true;
            }
        }
        return output.AppendLine("}").ToString();
    }

    static int ImportXenia(string receipt, string module, string input, string output)
    {
        var expected = Load<XenonImage>(receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(expected.Sha256);
        ArgumentException.ThrowIfNullOrWhiteSpace(module);
        var (image,bytes) = ReadXenon(expected.Source,expected.Sha256);
        if (image.Encryption != 0 || image.Compression != 0 || image.Sections.Length == 0)
            throw new InvalidDataException("A readable executable with mapped code is required for byte verification.");
        string[] files = Directory.GetFiles(input).Order(StringComparer.Ordinal).ToArray();
        if (files.Length == 0) throw new InvalidDataException("No Xenia functions.");
        NewFolder(output);
        List<object> accepted = [], rejected = [];
        var coverage = new HashSet<uint>();
        var entries = new HashSet<uint>();
        int missing = 0, unsupported = 0;
        var utf8 = new UTF8Encoding(false,true);
        foreach (string file in files)
        {
            string name = Path.GetFileName(file);
            try
            {
                var info = new FileInfo(file);
                if (info.Length is < 1 or > 67108864 || info.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    !Regex.IsMatch(name, "^[A-Fa-f0-9]{1,8}$"))
                    throw new InvalidDataException("Expected a bounded, address-named Xenia file.");
                byte[] hir = File.ReadAllBytes(file);
                var function = ParseXenia(module,XeniaHex(name),utf8.GetString(hir));
                var spans = VerifyXenia(function,image,bytes);
                if (!entries.Add(function.Start)) throw new InvalidDataException("Repeated entry address.");
                List<XeniaCall> calls = [];
                string cpp = XeniaView(function,calls,out int gaps);
                string stem = function.Start.ToString("X8");
                using (var stream = new FileStream(Path.Combine(output,stem+".hir"),FileMode.CreateNew)) stream.Write(hir);
                using (var stream = new FileStream(Path.Combine(output,stem+".cpp"),FileMode.CreateNew)) stream.Write(utf8.GetBytes(cpp));
                coverage.UnionWith(function.Words.Keys);
                int absent = checked((int)(function.End-function.Start)/4+1-function.Words.Count);
                missing += absent;
                unsupported += gaps;
                accepted.Add(new {start=stem, endInclusive=$"{function.End:X8}",function.Symbol, status="unverified",
                    hirSha256=Convert.ToHexStringLower(SHA256.HashData(hir)), words=function.Words.Count,
                    unobservedWords=absent,unsupportedWords=gaps,spans,directCalls=calls});
            }
            catch (Exception e) when (e is InvalidDataException or DecoderFallbackException or OverflowException)
            {
                rejected.Add(new {file=name, error=e.Message});
            }
        }
        Save(Path.Combine(output,"xenia.json"),new {module,image.Sha256, image.TitleIdHex, image.MediaIdHex,
            image.VersionHex, distinctVerifiedWords=coverage.Count, unobservedWords=missing, unsupportedWords=unsupported,
            accepted,rejected});
        Console.WriteLine($"Xenia functions={accepted.Count}/{files.Length} distinctWords={coverage.Count} missing={missing} unsupported={unsupported} rejected={rejected.Count}");
        return accepted.Count == 0 ? 1 : rejected.Count == 0 ? 0 : 2;
    }
}
