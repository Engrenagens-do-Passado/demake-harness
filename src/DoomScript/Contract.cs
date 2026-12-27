using System.Text.Json;
using System.Text.Json.Serialization;

namespace helengine.demake.doomscript;

/// <summary>The profile describes the game boundary. It never contains C# fragments.</summary>
public sealed class ScriptProfile
{
    public required int Version { get; init; }
    public required string Namespace { get; init; }
    public required string ClassName { get; init; }
    public required string[] Entries { get; init; }
    /// <summary>Explicit synchronous entry points and expected DoomScript return types.</summary>
    public Dictionary<string, string> ValueEntries { get; init; } = new(StringComparer.Ordinal);
    /// <summary>Zero rejects recursion. A positive limit bounds nested calls including the initial entry.</summary>
    public int MaxCallDepth { get; init; }
    /// <summary>Ask the host for the live handle behind a named entity each time its expression executes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ResolveEntities { get; init; }
    public Dictionary<string, EventSignature> Events { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Fields { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Globals { get; init; } = new(StringComparer.Ordinal);
    public string[] Symbols { get; init; } = [];
    public Dictionary<string, JsonElement> Constants { get; init; } = new(StringComparer.Ordinal);
    public string? SourceSha256 { get; init; }
}

/// <summary>Keys distinguish sys.name, entity.name and implicit receiver calls.
/// State requests name a local target in argument zero. Immediate transitions
/// end the current script turn. Deferred transitions let the call finish.</summary>
public sealed class EventSignature
{
    public string[] Parameters { get; init; } = [];
    public string Result { get; init; } = "void";
    public string Effect { get; init; } = "call";
}

public sealed record Definition(string Name, int Line, int EndLine, string ReturnType);
public sealed record EventDeclaration(string Name, int Line, string Result, string[] Parameters);
public sealed record ScriptInventory(string SourceSha256, int SourceBytes, Definition[] Definitions, string[] NumericDefines, Dictionary<string, string> Aliases)
{
    public string[] ExpressionDefines { get; init; } = [];
    public EventDeclaration[] EventDeclarations { get; init; } = [];
}
public sealed record CallSite(string Function, int Line, string Kind, string Target, string? Literal, int? TimeMs);
public sealed record TranslationReport(int Version, string SourceSha256, int SourceBytes, string CodeSha256,
    string[] Entries, Definition[] Converted, int DefinitionsInSource, string[] RequiredBindings,
    string[] UsedFields, CallSite[] Sites, string[] Unselected, string Clock);
public sealed record Translation(string Code, TranslationReport Report);

internal static class Contract
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static ScriptProfile ReadProfile(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes);
        RejectDuplicates(document.RootElement);
        return JsonSerializer.Deserialize<ScriptProfile>(bytes, Json) ?? throw new InvalidDataException("Missing profile.");
    }

    internal static void RejectDuplicates(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in item.EnumerateObject())
            {
                if (!names.Add(pair.Name)) throw new InvalidDataException("Duplicate profile key " + pair.Name);
                RejectDuplicates(pair.Value);
            }
        }
        else if (item.ValueKind == JsonValueKind.Array)
            foreach (var part in item.EnumerateArray()) RejectDuplicates(part);
    }
}
