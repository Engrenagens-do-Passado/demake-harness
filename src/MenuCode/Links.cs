using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record Owner(string Encoding, string ClassRef, string BuilderRef, string Builder, string Jump, string Constructor, string TableStore, string Table, string NameEncoding = "utf16le");
    sealed record Route(string Sha256, Dictionary<string, Owner> Owners, Dictionary<string, string> Links);
    sealed record Edge(string Name, ulong Wrapper, string Method, ulong? Table, int? Slot, ulong Target, string[] Observations);
    static ulong Pointer(Findings f, byte[] bytes, ulong a)
    {
        int p = Offset(f, a, f.PointerSize, false);
        return f.PointerSize == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p)) : BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(p));
    }
    static ulong RefOperand(Findings f, byte[] bytes, ulong site, string kind)
    {
        uint Word(int p) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p));
        ulong Relative(int offset, int length) => checked((ulong)((long)site + length + unchecked((int)Word(offset + length - 4))));
        if (kind == "record") return Pointer(f, bytes, site);
        int size = kind switch { "push" or "jump" or "call" => 5, "store" => 6, "lea" => 7, "leaStore" => 10, _ => throw new InvalidDataException("Unsupported operand kind.") };
        int pos = Offset(f, site, size, true);
        var op = bytes.AsSpan(pos, size);
        return kind switch
        {
            "push" when f.PointerSize == 4 && op[0] == 0x68 => Word(pos + 1),
            "store" when f.PointerSize == 4 && op[0] == 0xc7 && op[1] == 0x06 => Word(pos + 2),
            "lea" when f.PointerSize == 8 && op[..3].SequenceEqual(new byte[] { 0x48, 0x8d, 0x0d }) => Relative(pos, 7),
            "leaStore" when f.PointerSize == 8 && op[..3].SequenceEqual(new byte[] { 0x48, 0x8d, 0x05 }) && op[7..].SequenceEqual(new byte[] { 0x48, 0x89, 0x03 }) => Relative(pos, 7),
            "jump" when op[0] == 0xe9 => Relative(pos, 5),
            "call" when op[0] == 0xe8 => Relative(pos, 5),
            _ => throw new InvalidDataException($"Unexpected {kind} opcode at 0x{site:x}.")
        };
    }
    static ulong OwnerTable(Findings f, byte[] bytes, string cls, Owner o)
    {
        var nameAt = Va(o.ClassRef);
        var codeAt = Va(o.BuilderRef);
        if (cls.Length < 2 || cls[0] is not ('A' or 'U') || Math.Abs((long)nameAt - (long)codeAt) > 96)
            throw new InvalidDataException("Invalid class metadata.");
        var text = RefOperand(f, bytes, nameAt, o.Encoding);
        bool IsName(string n)
        {
            var encoding = o.NameEncoding switch { "utf16le" => Encoding.Unicode, "ascii" => Encoding.ASCII, _ => throw new InvalidDataException("Unrecognized class string codec.") };
            var literal = encoding.GetBytes(n + "\0");
            return bytes.AsSpan(Offset(f, text, literal.Length, false), literal.Length).SequenceEqual(literal);
        }
        if (!IsName(cls[1..]) && !IsName(cls)) throw new InvalidDataException("Unexpected metadata label for " + cls);
        var builder = RefOperand(f, bytes, codeAt, o.Encoding);
        if (builder != Va(o.Builder)) throw new InvalidDataException("Missing builder reference.");
        var ctor = Va(o.Constructor);
        Offset(f, builder, 1, true); Offset(f, ctor, 1, true);
        if (o.Jump.Length == 0)
        {
            if (ctor != builder) throw new InvalidDataException("Builder does not match constructor.");
        }
        else
        {
            ulong j = Va(o.Jump);
            if (j < builder || j - builder > 32 || RefOperand(f, bytes, j, "jump") != ctor)
                throw new InvalidDataException("Missing constructor thunk.");
        }
        ulong set = Va(o.TableStore);
        var table = RefOperand(f, bytes, set, f.PointerSize == 4 ? "store" : "leaStore");
        if (set < ctor || set - ctor > 512 || table != Va(o.Table)) throw new InvalidDataException("Bad table assignment.");
        Offset(f, table, f.PointerSize, false);
        return table;
    }
    static Edge Link(Findings f, byte[] bytes, Body b, Route plan)
    {
        VerifyBody(b, f, bytes);
        if (b.Start != Registration(f, b.Name).Entry) throw new InvalidDataException("Wrong procedure.");
        var link = plan.Links[b.Name];
        if (link.StartsWith('+'))
        {
            var direct = Va(link[1..]);
            var call = b.Instructions.First(i => i.Mnemonic == "CALL" && i.Direct == direct);
            if (RefOperand(f, bytes, call.Address, "call") != direct) throw new InvalidDataException("Direct call operand mismatch.");
            Offset(f, direct, 1, true);
            return new(b.Name, b.Start, "direct", null, null, direct, [$"0x{call.Address:x} {call.Text}"]);
        }
        var owner = b.Name.Split("exec")[0];
        if (owner.StartsWith("int", StringComparison.Ordinal)) owner = owner[3..];
        ulong table = OwnerTable(f, bytes, owner, plan.Owners[owner]);
        int slot = checked((int)Va(link));
        if (slot < 0 || slot > 0x4000 || slot % f.PointerSize != 0) throw new InvalidDataException("Invalid virtual slot.");
        int load = Array.FindIndex(b.Instructions, x => x.Operands.EndsWith($" + 0x{slot:x}]", StringComparison.Ordinal));
        if (load < 0) throw new InvalidDataException("Offset absent in dispatch.");
        var op = b.Instructions[load];
        int transfer = load;
        if (op.Mnemonic == "MOV")
        {
            var reg = op.Operands.Split(',')[0];
            transfer = Array.FindIndex(b.Instructions, load + 1, x => x.Mnemonic is "CALL" or "JMP" && x.Operands == reg);
            if (transfer <= load || transfer - load > 12 ||
                b.Instructions[(load + 1)..transfer].Any(x => x.Mnemonic is "CALL" or "JMP" || x.Operands.StartsWith(reg + ",", StringComparison.Ordinal)))
                throw new InvalidDataException("Cannot confirm register dispatch for " + b.Name);
        }
        else if (op.Mnemonic is not ("CALL" or "JMP")) throw new InvalidDataException("Unexpected transfer.");
        var target = Pointer(f, bytes, table + (uint)slot); Offset(f, target, 1, true);
        return new(b.Name, b.Start, "static class candidate", table, slot, target,
            b.Instructions[Math.Max(0, load - 2)..(transfer + 1)].Select(x => $"0x{x.Address:x} {x.Text}").ToArray());
    }
    static void LinkTests(Action<bool> ok)
    {
        const int size = 512;
        byte[] data = new byte[size];
        Findings f = new("test", "", "", "I386", 0x400000, 4, [new("code", 0, 0, 256, true, false), new("data", 256, 256, 256, false, true)], [], []);
        void Word(int i, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(i), value);
        data[0] = 0x68; Word(1, 0x400100);
        data[5] = 0x68; Word(6, 0x400010);
        data[16] = 0xe9; Word(17, 11);
        data[32] = 0xc7; data[33] = 0x06; Word(34, 0x400120);
        Encoding.Unicode.GetBytes("Menu\0").CopyTo(data, 256);
        var metadata = new Owner("push", "400000", "400005", "400010", "400010", "400020", "400020", "400120");
        ok(OwnerTable(f, data, "UMenu", metadata) == 0x400120);
        void Reject(Owner o) { try { OwnerTable(f, data, "UMenu", o); ok(false); } catch (InvalidDataException) { ok(true); } }
        Reject(metadata with { Builder = "400018" }); Reject(metadata with { Jump = "" });
        Reject(metadata with { NameEncoding = "ascii" }); Reject(metadata with { Table = "40012c" });
        data[33] = 0; Reject(metadata); data[33] = 0x06;
        Word(288, 0x400080);
        ok(Pointer(f, data, 0x400120) == 0x400080);
        data[40] = 0xe8; Word(41, -13); ok(RefOperand(f, data, 0x400028, "call") == 0x400020);
        var x64 = f with { Machine = "Amd64", PointerSize = 8, ImageBase = 0x140000000 };
        new byte[] { 0x48, 0x8d, 0x05, 0x19, 1, 0, 0, 0x48, 0x89, 0x03 }.CopyTo(data, 0);
        ok(RefOperand(x64, data, 0x140000000, "leaStore") == 0x140000120);
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(288), 0x140000050);
        ok(Pointer(x64, data, 0x140000120) == 0x140000050);
        data[9] = 0x43;
        try { RefOperand(x64, data, 0x140000000, "leaStore"); ok(false); } catch (InvalidDataException) { ok(true); }
    }
    static int Links(string kuna, string catalog, string measured, string recipes, string folder, bool probe)
    {
        string hash = RequireKuna(kuna);
        var routes = Load<Dictionary<string, Route>>(recipes);
        NewFolder(folder);
        int gaps = 0, total = 0;
        foreach (var (id, route) in routes)
        {
            var f = Verified(catalog, id);
            var observed = Load<FlowBatch>(Path.Combine(measured, id + ".json"));
            if (f.Sha256 != route.Sha256 || f.Sha256 != observed.Sha256 || hash != observed.ProviderHash)
                throw new InvalidDataException("Build mismatch.");
            var bytes = File.ReadAllBytes(f.Path);
            var edges = route.Links.Select(kv => Link(f, bytes, observed.Bodies.Single(b => b.Name == kv.Key), route)).ToArray();
            var root = Path.Combine(folder, id);
            NewFolder(root);
            Save(Path.Combine(root, "edges.json"), edges);
            Console.WriteLine(id + " links=" + edges.Length + " distinct=" + edges.DistinctBy(e => e.Target).Count());
            if (probe) continue;
            var jobs = edges.DistinctBy(e => e.Target).Select(e => new Target("impl_" + e.Name, 0, e.Target)).ToArray();
            var bodies = new List<Body>(); var gapsHere = new Dictionary<string, string>();
            foreach (var t in jobs)
            {
                var path = Path.Combine(root, $"{t.Entry:x}.json");
                var section = f.Sections.Single(s => s.Code && t.Entry >= f.ImageBase + s.Rva && t.Entry - f.ImageBase - s.Rva < (ulong)s.Size);
                var end = Math.Min(t.Entry + 3072, f.ImageBase + section.Rva + (ulong)section.Size);
                Tool(kuna, ["disassemble", f.Path, $"0x{t.Entry:x}-0x{end:x}", "--as", "code", "--mode", "fast", "--json"], path);
                try
                {
                    var b = Measure(f, bytes, path, t, 3072);
                    bodies.Add(b);
                    total++;
                    Console.WriteLine($"0x{t.Entry:x} {b.Size} {t.Name}");
                }
                catch (InvalidDataException ex)
                {
                    gaps++; gapsHere.Add(t.Name, ex.Message); Console.Error.WriteLine($"GAP {t.Name}: {ex.Message}");
                }
            }
            if (Hash(f.Path) != f.Sha256) throw new InvalidDataException("Changed input during collection.");
            Save(Path.Combine(root, "bodies.json"), new FlowBatch(id, f.Sha256, hash, bodies.ToArray(), gapsHere));
        }
        Console.WriteLine($"NATIVE_BODIES count={total} unresolved={gaps}");
        return gaps == 0 ? 0 : 2;
    }
}
