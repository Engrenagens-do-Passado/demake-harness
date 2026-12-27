using helengine.demake.doomscript;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Reflection;

namespace DoomScriptTests;

// Only synthetic, trusted fixtures from this test assembly reach the C# compiler.
// The CLI never loads, evaluates or runs an input program.
internal static class Execution
{
    static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    public static string Run(Translation result, string implementation)
    {
        var compilation = CSharpCompilation.Create("Fixture_" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(result.Code), CSharpSyntaxTree.ParseText(implementation)], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release,
                generalDiagnosticOption: ReportDiagnostic.Error));
        using var memory = new MemoryStream();
        var build = compilation.Emit(memory);
        if (!build.Success) throw new InvalidDataException(string.Join("\n", build.Diagnostics));
        var type = Assembly.Load(memory.ToArray()).GetType("Fixture.Logic", true)!;
        var main = type.GetMethod("Test", BindingFlags.Static | BindingFlags.Public)!;
        return (string)main.Invoke(null, null)!;
    }
}
