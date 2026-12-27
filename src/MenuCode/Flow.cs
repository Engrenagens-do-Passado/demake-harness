using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record Op(ulong Address, int Size, string Bytes, string Mnemonic, string Operands, string Text)
    {
        public ulong Next => checked(Address + (ulong)Size);
        public ulong? Direct => Regex.IsMatch(Operands, @"\A0x[0-9a-fA-F]+\z") ? Va(Operands) : null;
    }
    sealed record Listing(string Binary, ulong Start, bool Truncated, Op[] Instructions);
    sealed record Body(string Name, ulong Start, ulong End, int Size, string ByteHash, string[] Exits, ulong[] Calls, Op[] Instructions, JumpProof[]? Switches = null);
    sealed record FlowBatch(string Game, string Sha256, string ProviderHash, Body[] Bodies, Dictionary<string, string> Unresolved);

    // Follow local control flow, never following a CALL into some other function.
    // Unconditional tail transfers are left visible as transfers, not interpreted as returns.
    static Body Walk(string name, ulong start, Op[] instructions, byte[] image, int fileOffset, int limit, bool x86 = false)
    {
        if (instructions.Length == 0 || fileOffset < 0 || limit < 1 || fileOffset > image.Length - limit) throw new InvalidDataException("Bad span.");
        var tables = new List<JumpProof>();
        var todo = new Stack<ulong>();
        var index = instructions.ToDictionary(x => x.Address);
        var visited = new SortedDictionary<ulong, Op>();
        var exits = new List<string>();
        todo.Push(start);
        var bound = checked(start + (ulong)limit);
        while (todo.TryPop(out ulong at))
        {
            if (visited.ContainsKey(at)) continue;
            if (at < start || at >= bound || !index.TryGetValue(at, out var op) || op.Size is < 1 or > 15 || op.Next > bound)
                throw new InvalidDataException($"Missing or out-of-range instruction at 0x{at:x}.");
            if (!image.AsSpan(fileOffset + (int)(at - start), op.Size).SequenceEqual(Convert.FromHexString(op.Bytes)))
                throw new InvalidDataException($"Byte mismatch at 0x{at:x}.");
            visited.Add(at, op);
            var m = op.Mnemonic.ToUpperInvariant();
            if (m is "RET" or "RETN") { exits.Add($"0x{at:x} {op.Text}"); continue; }
            if (m is "INT3" or "INT" or "HLT" or "UD2" or "IRET" or "RETF" or "" || m.StartsWith("UNDEFINED", StringComparison.Ordinal))
                throw new InvalidDataException($"Unsupported instruction at 0x{at:x}: {m}.");
            if (m == "JMP")
            {
                if (op.Direct is ulong dest && dest >= start && dest < bound) todo.Push(dest);
                else if (op.Direct is null && op.Operands.Contains('*'))
                {
                    if (!x86) throw new InvalidDataException($"Unresolved indexed jump at 0x{at:x}.");
                    var table = ReadCases(op, visited, start, image, fileOffset, limit);
                    foreach (var branch in table.Cases) todo.Push(branch);
                    tables.Add(table);
                }
                else exits.Add($"0x{at:x} transfer: {op.Text}");
                continue;
            }
            if (m.StartsWith('J') || m.StartsWith("LOOP", StringComparison.Ordinal))
            {
                if (op.Direct is not ulong target) throw new InvalidDataException($"Unresolved branch at 0x{at:x}.");
                todo.Push(target);
            }
            todo.Push(op.Next);
        }
        if (exits.Count == 0) throw new InvalidDataException("No reachable endpoint.");
        ulong end = visited.Values.Last().Next;
        if (tables.Any(t => t.Table < end)) throw new InvalidDataException("Table inside executable paths.");
        int length = checked((int)(end - start));
        var next = start;
        foreach (var op in visited.Values)
        {
            if (op.Address < next) throw new InvalidDataException("Overlapping instructions.");
            if (op.Address > next)
            {
                if (!KnownPadding(image.AsSpan(fileOffset + (int)(next - start), (int)(op.Address - next)), x86))
                    throw new InvalidDataException($"Non-padding hole at 0x{next:x}.");
            }
            next = op.Next;
        }
        return new(name, start, end, length, Convert.ToHexStringLower(SHA256.HashData(image.AsSpan(fileOffset, length))),
            exits.ToArray(), visited.Values.Where(o => o.Mnemonic == "CALL" && o.Direct.HasValue).Select(o => o.Direct!.Value).Distinct().ToArray(), visited.Values.ToArray(), tables.ToArray());
    }

    static Body Measure(Findings f, byte[] bytes, string path, Target t, int limit)
    {
        var asm = Load<Listing>(path);
        if (asm.Binary != f.Path || asm.Start != t.Entry || asm.Truncated) throw new InvalidDataException("Wrong or truncated listing.");
        var position = Offset(f, t.Entry, 1, true);
        var s = f.Sections.Single(s => s.Code && position >= s.Offset && position < s.Offset + s.Size);
        return Walk(t.Name, t.Entry, asm.Instructions, bytes, position, Math.Min(limit, s.Offset + s.Size - position), f.PointerSize == 4);
    }
    static int MeasureAll(string catalog, string raw, string results)
    {
        NewFolder(results);
        int gaps = 0, count = 0;
        foreach (var path in Directory.EnumerateDirectories(raw).Order())
        {
            var batch = Load<Batch>(Path.Combine(path, "batch.json"));
            var f = Verified(catalog, batch.Game);
            if (f.Sha256 != batch.Sha256 || f.Machine != batch.Machine || batch.Game != Path.GetFileName(path)) throw new InvalidDataException("Mismatched batch.");
            var bytes = File.ReadAllBytes(f.Path);
            var valid = new List<Body>();
            var unresolved = new Dictionary<string, string>();
            foreach (var t in batch.Targets)
            {
                if (t != Registration(f, t.Name)) throw new InvalidDataException("Inconsistent registration.");
                try
                {
                    var b = Measure(f, bytes, Path.Combine(path, $"{t.Entry:x}.json"), t, 768);
                    valid.Add(b);
                    count++;
                    Console.WriteLine($"{batch.Game} {t.Name.Split("exec").Last()} {b.Start:x}+{b.Size} calls={string.Join(",", b.Calls.Select(x => x.ToString("x")))}");
                }
                catch (InvalidDataException ex)
                {
                    gaps++; unresolved.Add(t.Name, ex.Message); Console.Error.WriteLine($"GAP {t.Name} {ex.Message}");
                }
            }
            Save(Path.Combine(results, batch.Game + ".json"), new FlowBatch(batch.Game, f.Sha256, batch.ProviderHash, valid.ToArray(), unresolved));
        }
        Console.WriteLine($"MEASURE count={count} unresolved={gaps}");
        return gaps > 0 || count == 0 ? 2 : 0;
    }

    static void FlowTests(Action<bool> check)
    {
        Op[] fixture = [
            new(0x1000,2,"7502","JNZ","0x1004","JNZ 0x1004"),
            new(0x1002,1,"c3","RET","","RET"),
            new(0x1003,1,"cc","INT3","","INT3"),
            new(0x1004,3,"c20800","RET","0x8","RET 0x8"),
            new(0x1007,1,"cc","INT3","","INT3")];
        var bytes = Convert.FromHexString("7502c3ccc20800cc");
        Body Run(Op[] list, byte[] data) => Walk("proof", 0x1000, list, data, 0, data.Length);
        var good = Run(fixture, bytes);
        check(good.Size == 7 && good.Exits.Length == 2 && good.Instructions.Length == 3);
        void Reject(Op[] list, byte[] data)
        {
            try { Run(list, data); check(false); } catch (InvalidDataException) { check(true); }
        }
        Reject(fixture[..3], bytes);
        Reject(fixture, bytes[..6]);
        Reject(fixture, Convert.FromHexString("7502ccccC20800cc"));
        Reject(fixture, Convert.FromHexString("7502c301c20800cc"));
        Reject([fixture[0] with { Operands = "0x1003" }, .. fixture[1..]], bytes);
        Reject([fixture[0] with { Mnemonic = "JMP", Operands = "0x1000" }], bytes);
        Reject([fixture[0] with { Mnemonic = "JMP", Operands = "[eax*4]" }], bytes);
        check(Run([new(0x1000, 2, "ffe0", "JMP", "EAX", "JMP EAX")], [0xff, 0xe0]).Exits[0].Contains("transfer"));
    }
}
