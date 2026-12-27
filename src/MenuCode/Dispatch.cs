using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record DispatchQuery(string Game, string Registration, string Receiver, string Via, string[] Helpers);
    sealed record ClassRecord(string Name, ulong Site, ulong Factory, ulong Parent, ulong Result, ulong Registrar, uint Size, string Bytes);
    sealed record Literal(ulong Instruction, ulong Address, string Text);
    static string? ReadLabel(Findings f, byte[] image, ulong address, int limit)
    {
        var section = f.Sections.SingleOrDefault(s => s.Data && !s.Code && address >= f.ImageBase + s.Rva
                                            && address - f.ImageBase - s.Rva < (ulong)s.Size);
        if (section == null) return null;
        int pos = Offset(f, address, 1, false);
        var data = image.AsSpan(pos, Math.Min(2 * (limit + 1), section.Offset + section.Size - pos));
        if (data.Length < 3) return null;
        var wide = data[1] == 0;
        int width = wide ? 2 : 1;
        for (int i = 0; i <= limit && (i + 1) * width <= data.Length; i++)
        {
            if (wide && data[i * width + 1] != 0) return null;
            var c = data[i * width];
            if (c == 0) return i < 3 ? null : (wide ? Encoding.Unicode : Encoding.ASCII).GetString(data[..(i * width)]);
            if (c is < 32 or > 126) return null;
        }
        return null;
    }

    // One supported x86 class registration shape. The class-name argument, builder,
    // parent callback and common registrar must form a connected chain.
    static ClassRecord ReadClassRecord(Findings f, byte[] data, ulong start)
    {
        if (f.PointerSize != 4 || f.Machine != "I386") throw new InvalidDataException("Unsupported registration layout.");
        int p = Offset(f, start, 63, true);
        uint Arg(int i) => checked((uint)RefOperand(f, data, start + (uint)i, "push"));
        foreach (int i in new[] { 0, 5, 10, 15, 20, 25, 34, 39, 44, 49 }) _ = Arg(i);
        if (data[p + 30] != 0x6a || data[p + 31] != 0 || data[p + 32] != 0x6a ||
            !data.AsSpan(p + 59, 4).SequenceEqual(new byte[] { 0x83, 0xc4, 0x30, 0xc3 }))
            throw new InvalidDataException("Unexpected registration frame.");
        ulong registrar = RefOperand(f, data, start + 54, "call");
        var text = ReadLabel(f, data, Arg(25), 110);
        if (text == null || !Regex.IsMatch(text, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
            throw new InvalidDataException("Missing class name.");
        Offset(f, registrar, 1, true);
        Offset(f, Arg(10), 1, true);
        return new(text, start, Arg(10), Arg(44), Arg(49), registrar, Arg(34), Convert.ToHexStringLower(data.AsSpan(p, 63)));
    }
    static ClassRecord[] RegistrationPath(Findings f, byte[] data, ulong from, ulong to)
    {
        var chain = new List<ClassRecord>();
        while (chain.Count < 8 && !chain.Any(c => c.Site == from))
        {
            var r = ReadClassRecord(f, data, from);
            if (chain.Any(c => c.Registrar != r.Registrar || c.Size < r.Size || c.Name == r.Name || c.Result == r.Result))
                throw new InvalidDataException("Inconsistent class record chain.");
            chain.Add(r);
            if (r.Site == to && chain.Count >= 2) return chain.ToArray();
            from = r.Parent;
        }
        throw new InvalidDataException("No verified chain to the declaring class.");
    }

    static Op SlotUse(Body body, int slot)
    {
        // Require the supported x86 receiver prologue, followed by a call through this object's table.
        var calls = body.Instructions.Where(i => i.Mnemonic == "CALL" && i.Size == 6).Where(i =>
        {
            var data = Convert.FromHexString(i.Bytes);
            return data.Length == 6 && data[0] == 0xff && data[1] == 0x90 && BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(2)) == slot;
        }).ToArray();
        if (calls.Length != 1) throw new InvalidDataException("Missing unique slot invocation.");
        int n = Array.IndexOf(body.Instructions, calls[0]);
        if (n < 5 || body.Instructions[0].Bytes != "56" || body.Instructions[1].Size != 5 ||
            !body.Instructions[1].Bytes.StartsWith("68", StringComparison.Ordinal) || body.Instructions[2].Bytes != "8bf1" ||
            body.Instructions[3..(n - 2)].Any(i => i.Operands == "ESI" || i.Operands.StartsWith("ESI,", StringComparison.Ordinal)) ||
            body.Instructions[n - 2].Bytes != "8b06" || body.Instructions[n - 1].Bytes != "8bce" ||
            body.Instructions[n - 2].Next != body.Instructions[n - 1].Address || body.Instructions[n - 1].Next != calls[0].Address)
            throw new InvalidDataException("Unconfirmed receiver access.");
        return calls[0];
    }
    static bool DirectUse(Body body, ulong target) => body.Instructions.Any(i => i.Direct == target &&
        (i.Mnemonic == "CALL" || i.Mnemonic == "JMP" && (target < body.Start || target >= body.End)) && i.Size == 5 &&
        i.Bytes.StartsWith(i.Mnemonic == "CALL" ? "e8" : "e9", StringComparison.OrdinalIgnoreCase) &&
        checked((ulong)((long)i.Next + BinaryPrimitives.ReadInt32LittleEndian(Convert.FromHexString(i.Bytes).AsSpan(1)))) == target);

    sealed record DispatchInfo(Edge Method, Edge Caller, Body CallBody, Op CallSite, ClassRecord[] Path, ulong Table, int Slot, ulong Target);
    static DispatchInfo ResolveDispatch(DispatchQuery q, string material, Findings f, byte[] bytes, string hash)
    {
        if (q.Game != f.Id) throw new InvalidDataException("Mismatched receiver.");
        var route = Load<Dictionary<string, Route>>(Under(material, "links.json"))[f.Id];
        var entries = Load<FlowBatch>(Under(material, $"wrappers/{f.Id}.json"));
        var results = Load<FlowBatch>(Under(material, $"targets/{f.Id}/bodies.json"));
        if (route.Sha256 != f.Sha256 || new[] { entries, results }.Any(x => x.Game != f.Id || x.Sha256 != f.Sha256 || x.ProviderHash != hash) || q.Helpers.Length > 8)
            throw new InvalidDataException("Mismatched dispatch inputs.");
        var decl = q.Registration.Split("exec")[0];
        if (decl.StartsWith("int", StringComparison.Ordinal)) decl = decl[3..];
        var parent = route.Owners[decl]; var derived = route.Owners[q.Receiver];
        var method = Link(f, bytes, entries.Bodies.Single(b => b.Name == q.Registration), route);
        var caller = Link(f, bytes, entries.Bodies.Single(b => b.Name == q.Via), route);
        if (method.Slot is not int slot || caller.Method != "direct" || !q.Via.StartsWith(q.Registration.Split("exec")[0] + "exec", StringComparison.Ordinal)
            || !Regex.IsMatch(q.Receiver, @"\A[UA][A-Za-z0-9_]{2,100}\z")) throw new InvalidDataException("Invalid route.");
        var callBody = results.Bodies.Single(b => b.Start == caller.Target);
        VerifyBody(callBody, f, bytes);
        var callSite = SlotUse(callBody, slot);
        var table = OwnerTable(f, bytes, q.Receiver, derived);
        var path = RegistrationPath(f, bytes, checked(Va(derived.ClassRef) - 25), checked(Va(parent.ClassRef) - 25));
        if (path[0].Factory != Va(derived.Builder) || path[^1].Factory != Va(parent.Builder)) throw new InvalidDataException("Wrong owner factory.");
        var target = Pointer(f, bytes, checked(table + (uint)slot));
        Offset(f, target, 1, true);
        if (target == method.Target) throw new InvalidDataException("The receiver does not change this method.");
        return new(method, caller, callBody, callSite, path, table, slot, target);
    }
    static object DispatchEvidence(DispatchQuery q, Findings f, byte[] bytes, string hash, DispatchInfo info, Body[] bodies)
    {
        var (method, caller, callBody, callSite, path, table, slot, target) = info;
        var requested = new[] { target }.Concat(q.Helpers.Select(Va)).ToArray();
        if (!bodies.Select(b => b.Start).SequenceEqual(requested) || requested.Distinct().Count() != requested.Length)
            throw new InvalidDataException("Incomplete dispatch coverage.");
        var literals = new List<Literal>();
        var steps = new List<object>();
        for (int n = 0; n < bodies.Length; n++)
        {
            var body = bodies[n]; var at = body.Start;
            VerifyBody(body, f, bytes);
            if (n > 0)
            {
                var callers = bodies.Take(n).Append(callBody).Where(b => DirectUse(b, at)).Select(b => b.Start).ToArray();
                if (callers.Length == 0) throw new InvalidDataException("Helper outside the selected path.");
                steps.Add(new { callers, at });
            }
            foreach (var op in body.Instructions.Where(i => i.Size == 5 && i.Mnemonic == "PUSH" && i.Bytes.StartsWith("68", StringComparison.Ordinal)))
            {
                var addr = RefOperand(f, bytes, op.Address, "push");
                var s = ReadLabel(f, bytes, addr, 120);
                if (s != null) literals.Add(new(op.Address, addr, s));
            }
        }
        return new { f.Sha256, providerHash = hash, query = q, method, caller, callSite, path, table, slot, target, steps, literals };
    }
    static int Dispatch(string kuna, string material, string queryFile, string output)
    {
        string hash = RequireKuna(kuna);
        var q = Load<DispatchQuery>(queryFile);
        var f = Verified(Under(material, "catalog"), q.Game);
        var bytes = File.ReadAllBytes(f.Path);
        var info = ResolveDispatch(q, material, f, bytes, hash);
        var (_, _, callBody, _, path, _, slot, target) = info;
        NewFolder(output);
        var root = Under(output, f.Id); NewFolder(root);
        var bodies = new List<Body>();
        foreach (var at in new[] { target }.Concat(q.Helpers.Select(Va)))
        {
            if (bodies.Any(b => b.Start == at) || at != target && !bodies.Append(callBody).Any(b => DirectUse(b, at)))
                throw new InvalidDataException("Duplicate or unlinked dispatch target.");
            string name = at == target ? "dispatch_" + q.Receiver + "_" + q.Registration.Split("exec").Last() : $"menu_helper_{at:x}";
            bodies.Add(MeasureTarget(kuna, root, f, bytes, at, name));
        }
        var evidence = DispatchEvidence(q, f, bytes, hash, info, bodies.ToArray());
        if (Hash(f.Path) != f.Sha256 || Hash(kuna) != hash) throw new InvalidDataException("Changed input.");
        Save(Under(root, "dispatch.json"), evidence);
        Save(Under(root, "bodies.json"), new FlowBatch(f.Id, f.Sha256, hash, bodies.ToArray(), new()));
        Console.WriteLine($"DISPATCH_OK path={string.Join(" -> ", path.Select(c => c.Name))} slot=0x{slot:x} target=0x{target:x} bodies={bodies.Count} cases={bodies.Sum(b => b.Switches?.Sum(s => s.Cases.Length) ?? 0)}");
        return 0;
    }
}
