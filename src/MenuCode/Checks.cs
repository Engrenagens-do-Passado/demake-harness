
namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record Reproduction(string Game, string Stage, string Name, ulong Start, bool SameInput, bool SameCode);
    // Reko can follow calls automatically. Use only an isolated private copy of the bounded routine.
    // Unavailable memory and external calls are deliberate limitations of the comparison.
    static int SliceCheck(string tool, string catalog, string proof, string location, string[] addrs)
    {
        if (!Path.IsPathFullyQualified(tool) || Path.GetFileName(tool) is not ("reko.exe" or "reko"))
            throw new InvalidDataException("Supply the verified local Reko executable.");
        var batch = Load<FlowBatch>(proof);
        var image = Verified(catalog, batch.Game);
        var bytes = File.ReadAllBytes(image.Path);
        if (batch.Sha256 != image.Sha256 || addrs.Length == 0) throw new InvalidDataException("Unverified build or empty request.");
        NewFolder(location);
        foreach (var addr in addrs.Select(Va).Distinct())
        {
            var b = batch.Bodies.Single(x => x.Start == addr); VerifyBody(b, image, bytes);
            if (b.Switches?.Length > 0) throw new InvalidDataException("Refusing a slice without its switch tables.");
            var work = Path.Combine(location, addr.ToString("x")); NewFolder(work);
            string fragment = Under(work, "body.bin");
            File.WriteAllBytes(fragment, bytes.AsSpan(Offset(image, addr, b.Size, true), b.Size).ToArray());
            if (Hash(fragment) != b.ByteHash) throw new InvalidDataException("Incorrect span.");
            string bits = image.PointerSize == 4 ? "32" : "64";
            string[] argv = ["decompile", "--arch", "x86-protected-" + bits, "--env", "win" + bits, "--base", addr.ToString("X"), "--entry", addr.ToString("X"), fragment];
            Save(Under(work, "input.json"), new { image.Sha256, b.Name, b.Start, b.End, b.ByteHash, toolHash = Hash(tool), argv });
            Tool(tool, argv, Under(work, "reko.log"), 45);
            Console.WriteLine($"{b.Name} {work}");
        }
        return 0;
    }
}
