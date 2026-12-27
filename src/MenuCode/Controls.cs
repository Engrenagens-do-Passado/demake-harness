using System.Text;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

/// <summary>Extra menu names to locate in a specific edition without changing default catalogs.</summary>
internal sealed record MenuQuery(string Sha256, string[] Terms)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InitSite[]? Initializers { get; init; }
    public Regex AdditionalNames(string actualHash)
    {
        if (Sha256 != actualHash || !Regex.IsMatch(actualHash, @"\A[0-9a-f]{64}\z"))
            throw new InvalidDataException("Extra identifier terms belong to a different build.");
        if (Terms is not { Length: > 0 and <= 32 } ||
            Terms.Any(t => t is null || !Regex.IsMatch(t, @"\A[A-Za-z_][A-Za-z0-9_]{2,55}\z")) ||
            Terms.Distinct(StringComparer.OrdinalIgnoreCase).Count() != Terms.Length)
            throw new InvalidDataException("Use 1 to 32 distinct identifier fragments of 3 to 56 characters.");
        return new Regex(string.Join("|", Terms.Select(Regex.Escape)),
            RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}

internal static partial class Program
{
    static int Controls(string previous, string queryPath, string destination)
    {
        var input = Load<Findings>(previous);
        var plan = Load<MenuQuery>(queryPath);
        if (!IdOk(input.Id) || input.Sha256 != plan.Sha256 ||
            !input.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Incorrect UI query or input identity.");
        var report = MenuIndex.Read(input.Id, input.Path, plan);
        NewFolder(destination);
        Save(Path.Combine(destination, input.Id + ".json"), report);
        Console.WriteLine($"CONTROL_CATALOG game={report.Id} names={report.Names.Length} pairs={report.Pairs.Length} initialized={report.Initialized?.Length ?? 0}");
        return 0;
    }

    static void ControlTests(Action<bool> check)
    {
        var settings = new MenuQuery(new string('a', 64), ["LampValue", "ControlDrag"]);
        var names = settings.AdditionalNames(settings.Sha256);
        check(names.IsMatch("execSetLampValue") && names.IsMatch("controlDrag"));
        check(!names.IsMatch("Control"));
        foreach (string[] terms in new string[][] { [], ["abc","ABC"], [".*."], ["xy"], ["a/b"], [new string('a', 57)] })
        {
            try { (settings with { Terms = terms }).AdditionalNames(settings.Sha256); check(false); }
            catch (InvalidDataException) { check(true); }
        }
        try { settings.AdditionalNames(new string('b', 64)); check(false); }
        catch (InvalidDataException) { check(true); }
        try { (settings with { Sha256 = "xyz" }).AdditionalNames("xyz"); check(false); }
        catch (InvalidDataException) { check(true); }
        byte[] buffer = new byte[300];
        Segment[] sections = [new("data", 0x200, 0, buffer.Length, false, true)];
        Encoding.ASCII.GetBytes("execSetLampValue").CopyTo(buffer, 0);
        Encoding.Unicode.GetBytes("execControlDrag").CopyTo(buffer, 50);
        Encoding.ASCII.GetBytes("NeverIncluded").CopyTo(buffer, 100);
        Encoding.ASCII.GetBytes("ControlDrag\\data").CopyTo(buffer, 140);
        check(MenuIndex.Analyze(buffer, 0x400000, 4, sections).Item1.Length == 0);
        check(MenuIndex.Analyze(buffer, 0x400000, 4, [sections[0] with { Code = true }], names).Item1.Length == 0);
        check(MenuIndex.Analyze(buffer, 0x400000, 4, [sections[0] with { Data = false }], names).Item1.Length == 0);
        check(MenuIndex.Analyze(buffer, 0x400000, 4, sections, names).Item1.Select(n => n.Name)
            .SequenceEqual(["execSetLampValue", "execControlDrag"]));
    }
}
