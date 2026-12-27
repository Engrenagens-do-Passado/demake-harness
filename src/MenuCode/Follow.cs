namespace helengine.demake.unreal3;

internal static partial class Program
{
    static Body MeasureTarget(string kuna, string root, Findings f, byte[] bytes, ulong at, string name)
    {
        string file = Under(root, $"{at:x}.json");
        int pos = Offset(f, at, 1, true);
        var section = f.Sections.Single(s => s.Code && pos >= s.Offset && pos - s.Offset < s.Size);
        int len = Math.Min(3072, section.Size - (pos - section.Offset));
        var last = checked(at + (uint)len);
        Tool(kuna, ["disassemble", f.Path, $"0x{at:x}-0x{last:x}", "--as", "code", "--mode", "fast", "--json"], file);
        return Measure(f, bytes, file, new(name, 0, at), len);
    }

    static void CheckDirectTarget(Body parent, ulong target)
    {
        if (target >= parent.Start && target < parent.End || !DirectUse(parent, target))
            throw new InvalidDataException("Expected a decoded, external direct call or tail transfer from this menu routine.");
    }

    // One edge per request. Only continue from a measured menu method and a direct
    // transfer whose signed displacement matches the original instruction bytes.
    static int Follow(string kuna, string catalog, string batch, string source, string target, string destination)
    {
        var flow = Load<FlowBatch>(batch);
        var f = Verified(catalog, flow.Game);
        string provider = RequireKuna(kuna);
        var bytes = File.ReadAllBytes(f.Path);
        if (flow.Sha256 != f.Sha256 || flow.ProviderHash != provider || flow.Unresolved.Count > 0)
            throw new InvalidDataException("Wrong build or tool, or incomplete source stage.");
        ulong from = Va(source), to = Va(target);
        var parent = flow.Bodies.Single(b => b.Start == from);
        VerifyBody(parent, f, bytes);
        CheckDirectTarget(parent, to);
        if (flow.Bodies.Any(b => b.Start <= to && to < b.End)) throw new InvalidDataException("Already measured.");
        NewFolder(destination);
        string root = Under(destination, f.Id);
        NewFolder(root);
        var body = MeasureTarget(kuna, root, f, bytes, to, $"menu_helper_{to:x}");
        if (flow.Bodies.Any(b => b.Start < body.End && body.Start < b.End))
            throw new InvalidDataException("Overlapping menu helper.");
        if (Hash(f.Path) != f.Sha256 || Hash(kuna) != provider) throw new InvalidDataException("Changed input.");
        Save(Under(root, "direct.json"), new { f.Sha256, parent = parent.Name, from, parent.ByteHash, to,
            helper = body.Name, helperHash = body.ByteHash });
        Save(Under(root, "bodies.json"), new FlowBatch(f.Id, f.Sha256, provider, [body], new()));
        Console.WriteLine($"DIRECT_OK {f.Id} from=0x{from:x} target=0x{to:x} bytes={body.Size}");
        return 0;
    }
}
