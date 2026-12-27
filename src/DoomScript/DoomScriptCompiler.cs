using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace helengine.demake.doomscript;

/// <summary>Offline, explicit entry-point conversion. Neither game data nor an evaluator
/// is required in the target process. External calls are typed partial methods.</summary>
public static class DoomScriptCompiler
{
    public static ScriptInventory Inspect(ReadOnlySpan<byte> source) => new ScriptSource(source).Inventory();
    public static ScriptProfile ParseProfile(byte[] json) => Contract.ReadProfile(json);
    public static Translation Compile(ReadOnlySpan<byte> source, ScriptProfile profile)
        => new Conversion(new ScriptSource(source), profile).Run();
}

internal readonly record struct Value(string Type, string Code, string? Literal = null, float? Number = null);
internal readonly record struct Parameter(string Name, string Type);

internal sealed partial class Conversion
{
    internal readonly ScriptSource Source;
    internal readonly ScriptProfile Profile;
    internal readonly List<CallSite> Sites = [];
    internal readonly Dictionary<string, string> Fields = new(StringComparer.Ordinal);
    internal readonly SortedDictionary<string, string> Bindings = new(StringComparer.Ordinal);
    readonly Dictionary<string, Value> constants = new(StringComparer.Ordinal);
    readonly Dictionary<string, Parameter[]> signatures = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<string>> edges = new(StringComparer.Ordinal);
    readonly Dictionary<string, Function> selected = new(StringComparer.Ordinal);
    readonly Queue<Function> queue = new();
    readonly string scope;
    readonly StringBuilder methods = new();

    internal Conversion(ScriptSource source, ScriptProfile profile)
    {
        Source = source;
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        if (profile.Version != 1 || !Lexer.Identifier(profile.ClassName) || string.IsNullOrEmpty(profile.Namespace)
            || !profile.Namespace.Split('.').All(Lexer.Identifier) || profile.Entries == null || profile.ValueEntries == null
            || (profile.Entries.Length == 0 && profile.ValueEntries.Count == 0) || profile.MaxCallDepth is < 0 or > 64
            || profile.ValueEntries.Any(e => string.IsNullOrEmpty(e.Key) || !Type(e.Value) || profile.Entries.Contains(e.Key))
            || profile.Entries.Any(string.IsNullOrEmpty) || profile.Entries.Distinct().Count() != profile.Entries.Length ||
            profile.Symbols == null || profile.Constants == null || profile.Fields == null || profile.Globals == null || profile.Events == null)
            throw new InvalidDataException("Invalid profile version, class, namespace or entries.");
        if (profile.SourceSha256 != null && !source.Hash.Equals(profile.SourceSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Source SHA-256 mismatch.");
        string firstEntry = profile.Entries.FirstOrDefault() ?? profile.ValueEntries.Keys.First();
        if (!source.Functions.TryGetValue(firstEntry, out var first))
            throw new InvalidDataException("Entry not found: " + firstEntry);
        scope = first.Scope;
        foreach (var name in profile.Symbols) Constant(name, new("symbol", Quote(name), name));
        foreach (var (name, value) in profile.Constants)
        {
            Constant(name, value.ValueKind switch
            {
                JsonValueKind.Number when value.TryGetSingle(out var f) && float.IsFinite(f) => Numeric(f),
                JsonValueKind.String => new("string", Quote(value.GetString()!), value.GetString()),
                JsonValueKind.True or JsonValueKind.False => new("boolean", value.GetBoolean() ? "true" : "false"),
                _ => throw new InvalidDataException("Invalid constant " + name)
            });
        }
        foreach (var (name, type) in profile.Fields)
        {
            if (!Lexer.Identifier(name) || !Type(type) || constants.ContainsKey(name) || source.DefineLines.ContainsKey(name)
                || source.Fields.ContainsKey(Resolve(name)) || source.Fields.ContainsKey(name)) throw new InvalidDataException("Ambiguous external field " + name);
        }
        foreach (var (name, type) in profile.Globals)
        {
            if (!Lexer.Identifier(name) || constants.ContainsKey(name) || source.DefineLines.ContainsKey(name) ||
                type is not ("float" or "string" or "boolean") || !source.Fields.TryGetValue(name, out var slot) ||
                slot.TopLevelPosition < 0 || slot.Type != type || (scope != "" && source.Fields.ContainsKey(Resolve(name))))
                throw new InvalidDataException("Missing or ambiguous global " + name);
        }
        ValidateEvents(profile);
        foreach (var name in profile.Entries) Select(name);
        foreach (var (name, type) in profile.ValueEntries)
        {
            var entry = Select(name, valueCall: true);
            if (entry.Info.ReturnType != type) throw entry.Name.Error("Incorrect return type for " + name);
        }
    }

    internal static void ValidateEvents(ScriptProfile profile)
    {
        if (profile.Version != 1 || profile.Events == null)
            throw new InvalidDataException("Invalid event profile.");
        foreach (var (name, binding) in profile.Events)
        {
            string[] pieces = name.Split('.');
            if (!pieces.All(Lexer.Identifier) || pieces.Length > 2 ||
                pieces.Length == 2 && pieces[0] is not ("sys" or "entity") ||
                binding?.Parameters == null || !binding.Parameters.All(t => Type(t) || t == "symbol") ||
                !(Type(binding.Result) || binding.Result == "void") ||
                binding.Effect is not ("call" or "state" or "nextState" or "multiFrame" or "channelState") ||
                binding.Effect != "call" && binding.Result != "void" ||
                binding.Effect is "state" or "nextState" && binding.Parameters.FirstOrDefault() != "string" ||
                binding.Effect == "channelState" && (binding.Parameters.Length < 2 || binding.Parameters[1] != "string") ||
                name is "sys.wait" or "sys.waitFrame" or "waitFrame" or "waitUntil")
                throw new InvalidDataException("Invalid event signature " + name);
        }
    }

    void Constant(string name, Value value)
    {
        if (!Lexer.Identifier(name) || name is "true" or "false" || Source.DefineLines.ContainsKey(name) ||
            Source.Fields.ContainsKey(Resolve(name)) || !constants.TryAdd(name, value))
            throw new InvalidDataException("Duplicate or invalid constant " + name);
    }

    internal static bool Type(string type) => type is "string" or "float" or "boolean" or "entity" or "vector";
    internal static string CSharp(string type) => type switch
    {
        "entity" or "symbol" or "string" => "string", "boolean" => "bool", "void" => "void", "float" => "float",
        "vector" => "global::System.Numerics.Vector3",
        _ => throw new InvalidDataException("Unknown type " + type)
    };
    internal static string Initial(string type) => type switch { "vector" => "default(global::System.Numerics.Vector3)", "float" => "0f", "boolean" => "false", _ => "\"\"" };
    internal static string Quote(string text) => JsonSerializer.Serialize(text);
    internal static Value Numeric(float n) => new("float", n.ToString("R", CultureInfo.InvariantCulture) + "f", null, n);
    internal string Resolve(string name) => ScriptSource.Inside(scope, name);

    internal bool TryConstant(Token token, out Value value)
    {
        string name = token.Value;
        int limit = 64;
        while (Source.DefineLines.TryGetValue(name, out int line))
        {
            if (token.Line <= line || --limit == 0) throw token.Error("Forward or cyclic macro " + name);
            if (Source.Defines.TryGetValue(name, out float number)) { value = Numeric(number); return true; }
            if (Source.Computed.TryGetValue(name, out var body)) { value = Numeric(Evaluate(name, body, token)); return true; }
            name = Source.Aliases[name];
        }
        if (constants.TryGetValue(name, out value)) return true;
        if (name is "true" or "false") { value = new("boolean", name); return true; }
        if (name != token.Value) throw token.Error("Unresolved macro " + name);
        return false;
    }

    internal bool VectorField(string name) =>
        Source.Fields.TryGetValue(Resolve(name), out var slot) ? slot.Type == "vector" :
        Profile.Fields.TryGetValue(name, out var type) && type == "vector";

    readonly SortedDictionary<string, string> globalInitials = new(StringComparer.Ordinal);

    // The adapter binds one live property per world. The generated initializer
    // supplies the source default but never resets a shared value on construction.
    Value Global(Token token, string type)
    {
        string name = token.Value;
        if (!globalInitials.ContainsKey(name))
        {
            int i = Source.Fields[name].TopLevelPosition;
            var tokens = Source.Tokens;
            string initial = Initial(type);
            if (tokens[i].Is("="))
            {
                i++;
                bool negative = tokens[i].Is("-");
                if (negative) i++;
                var value = tokens[i++];
                initial = type switch
                {
                    "float" => Numeric(value.Number() * (negative ? -1f : 1f)).Code,
                    "boolean" when !negative && (value.Is("true") || value.Is("false")) => value.Value,
                    "string" when !negative && value.Kind == Kind.Text && value.Value.Length <= 127 => Quote(value.Value),
                    _ => throw value.Error("Expected a scalar literal for global " + name)
                };
            }
            if (!tokens[i].Is(";")) throw tokens[i].Error("Expected a single scalar global " + name);
            globalInitials.Add(name, $"    internal static {CSharp(type)} ScriptInitial_{name} => {initial};");
            Require("global." + name, $"{CSharp(type)} ScriptGlobal_{name} {{ get; set; }}");
        }
        return new(type, "ScriptGlobal_" + name);
    }

    internal Value Field(Token token)
    {
        string name = token.Value;
        if (Profile.Globals.TryGetValue(name, out string? global)) return Global(token, global);
        string? type;
        if (Source.Fields.TryGetValue(Resolve(name), out var slot))
        {
            if (slot.Initialized || !Type(slot.Type)) throw token.Error("Unsupported global or initialized field " + name);
            type = slot.Type;
        }
        else if (!Profile.Fields.TryGetValue(name, out type)) throw token.Error("Unbound variable " + name);
        Fields[name] = type;
        return new(type, "ScriptField_" + name);
    }

    internal Function Select(string name, bool valueCall = false)
    {
        if (!Source.Functions.TryGetValue(name, out var fn)) throw new InvalidDataException("Missing function " + name);
        if (fn.Scope != scope || (valueCall ? !Type(fn.Info.ReturnType) : fn.Info.ReturnType != "void"))
            throw fn.Name.Error(valueCall ? "Expected a local value routine: " + name : "Select void routines from one scope per class: " + name);
        if (selected.TryAdd(name, fn))
        {
            if (selected.Count > 512) throw fn.Name.Error("Routine limit exceeded.");
            queue.Enqueue(fn);
            edges.Add(name, []);
        }
        return fn;
    }

    internal Function Call(Function caller, Token target, bool valueCall = false)
    {
        var callee = Select(Resolve(target.Value), valueCall);
        edges[caller.Info.Name].Add(callee.Info.Name);
        return callee;
    }

    internal Parameter[] Parameters(Function fn)
    {
        if (signatures.TryGetValue(fn.Info.Name, out var known)) return known;
        var result = new List<Parameter>();
        int i = fn.Arguments + 1;
        var tokens = Source.Tokens;
        while (!tokens[i].Is(")"))
        {
            var type = tokens[i++];
            var name = tokens[i++];
            if (type.Kind != Kind.Name || !Type(type.Value) || name.Kind != Kind.Name || result.Any(p => p.Name == name.Value))
                throw type.Error("Unsupported or duplicate parameter.");
            result.Add(new(name.Value, type.Value));
            if (tokens[i].Is(")")) break;
            if (!tokens[i++].Is(",") || tokens[i].Is(")")) throw type.Error("Invalid parameter list.");
        }
        return signatures[fn.Info.Name] = [.. result];
    }

    internal void Require(string key, string declaration)
    {
        if (Bindings.Any(pair => pair.Key != key && pair.Value == declaration))
            throw new InvalidDataException("Ambiguous handler " + key);
        Bindings[key] = declaration;
    }

    void ValidateRecursion()
    {
        var done = new HashSet<string>();
        var active = new HashSet<string>();
        void Visit(string name)
        {
            if (done.Contains(name)) return;
            if (!active.Add(name))
            {
                // A spawned child has its own stack. It would escape a local depth budget.
                if (Profile.MaxCallDepth == 0 || Sites.Any(s => s.Kind == "thread"))
                    throw new InvalidDataException("Recursive call or recursive thread spawn " + name);
                return;
            }
            foreach (string child in edges[name]) Visit(child);
            active.Remove(name);
            done.Add(name);
        }
        foreach (var key in edges.Keys) Visit(key);
    }

    // The owning game keeps the scheduler and decides when to discard an old
    // continuation. Only declared entries and statically validated transitions
    // are public to that scheduler. Internal helpers are not state names.
    void EmitStateDispatcher(StringBuilder text)
    {
        var transitions = Sites.Where(s => s.Kind is "state" or "nextState" or "channelState").ToArray();
        if (transitions.Length == 0) return;
        var exposed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string entry in Profile.Entries)
        {
            var fn = selected[entry];
            if (Parameters(fn).Length == 0) exposed.Add(fn.Name.Value);
        }
        foreach (var site in transitions) exposed.Add(site.Literal!);
        text.AppendLine()
            .AppendLine("    internal global::System.Collections.Generic.IEnumerable<int> ScriptEnterState(string name) => name switch")
            .AppendLine("    {");
        foreach (string state in exposed)
            text.AppendLine($"        {Quote(state)} => Script_{state}(),");
        text.AppendLine("        _ => throw new global::System.ArgumentException(\"Unknown script state: \" + name, nameof(name))")
            .AppendLine("    };");
    }

    internal Translation Run()
    {
        while (queue.TryDequeue(out var fn)) new Body(this, fn, methods).Write();
        ValidateRecursion();
        var text = new StringBuilder();
        text.AppendLine("// <auto-generated />").AppendLine("// DoomScript SHA-256 " + Source.Hash);
        text.AppendLine("#nullable enable");
        text.AppendLine("namespace " + string.Join(".", Profile.Namespace.Split('.').Select(n => "@" + n)) + ";");
        text.AppendLine().AppendLine("internal sealed partial class @" + Profile.ClassName).AppendLine("{");
        foreach (var pair in Fields.OrderBy(e => e.Key, StringComparer.Ordinal))
            text.AppendLine($"    internal {CSharp(pair.Value)} ScriptField_{pair.Key} = {Initial(pair.Value)};");
        foreach (var declaration in globalInitials.Values) text.AppendLine(declaration);
        foreach (var declaration in Bindings.Values)
            text.AppendLine("    private partial " + declaration + (declaration.EndsWith('}') ? "" : ";"));
        text.AppendLine(Helpers);
        EmitStateDispatcher(text);
        text.Append(methods).AppendLine("}");
        string code = text.ToString().ReplaceLineEndings("\n");
        var report = new TranslationReport(1, Source.Hash, Source.Length, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code))),
            [.. Profile.Entries, .. Profile.ValueEntries.Keys], selected.Values.Select(f => f.Info).ToArray(), Source.Functions.Count, [.. Bindings.Keys],
            [.. Fields.Keys.Order(StringComparer.Ordinal)], [.. Sites], Source.Functions.Keys.Except(selected.Keys).ToArray(),
            "Relative to each invocation in integer simulation milliseconds. Branches, loops, dynamic waits and frame boundaries have unknown static times.");
        return new(code, report);
    }

    const string Helpers = """

    // A synchronous call shares its caller's turn. Independent threads have their own budget.
    sealed class ScriptTurn
    {
        public bool Stopped = false;
        int remaining = 100000;
        public void Step()
        {
            if (--remaining < 0) throw new global::System.InvalidOperationException("Script has not yielded.");
        }
        public int Pause(int milliseconds)
        {
            if (milliseconds < 0) throw new global::System.InvalidOperationException("Invalid frame interval.");
            remaining = 100000;
            return milliseconds;
        }
    }

    static bool ScriptTest(bool value) => value;

    static float ScriptDivide(float a, float b) => b == 0f ? 1e30f : a / b;

    static float ScriptModulo(float a, float b) => b == 0f ? a : (int)a % (int)b;

    static int ScriptMilliseconds(float seconds)
    {
        int delay = checked((int)(seconds * 1000f));
        if (delay <= 0) throw new global::System.InvalidOperationException("Nonpositive wait requires an external wakeup.");
        return delay;
    }

    static string ScriptNumber(float value) =>
        value == (int)value ? ((int)value).ToString(global::System.Globalization.CultureInfo.InvariantCulture)
            : value.ToString("F6", global::System.Globalization.CultureInfo.InvariantCulture);
""";
}
