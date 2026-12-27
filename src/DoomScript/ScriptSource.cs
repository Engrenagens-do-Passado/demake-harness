using System.Security.Cryptography;

namespace helengine.demake.doomscript;

internal sealed record Function(Definition Info, string Scope, Token Name, int Arguments, int Body, int End);
internal sealed record Slot(Token Name, string Type, bool Initialized, int TopLevelPosition);

/// <summary>Indexes declarations first so forward calls and namespace-local calls can be resolved.
/// Only selected bodies become executable. Unknown preprocessing cannot be skipped safely.</summary>
internal sealed class ScriptSource
{
    readonly Dictionary<int, int> end = [];
    public readonly Dictionary<string, Function> Functions = new(StringComparer.Ordinal);
    public readonly Dictionary<string, EventDeclaration> Events = new(StringComparer.Ordinal);
    public readonly Dictionary<string, Slot> Fields = new(StringComparer.Ordinal);
    public readonly Dictionary<string, float> Defines = new(StringComparer.Ordinal);
    public readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal);
    public readonly Dictionary<string, Token[]> Computed = new(StringComparer.Ordinal);
    public readonly Dictionary<string, int> DefineLines = new(StringComparer.Ordinal);
    public readonly Token[] Tokens;
    public readonly string Hash;
    public readonly int Length;

    internal ScriptSource(ReadOnlySpan<byte> source)
    {
        Hash = Convert.ToHexStringLower(SHA256.HashData(source));
        Length = source.Length;
        Tokens = Lexer.Read(source);
        var stack = new Stack<int>();
        for (int i = 0; i < Tokens.Length; i++)
        {
            var t = Tokens[i];
            if (t.Is("{") || t.Is("(") || t.Is("["))
            {
                if (stack.Count >= 128) throw t.Error("Delimiter depth exceeded.");
                stack.Push(i);
            }
            else if (t.Is("}") || t.Is(")") || t.Is("]"))
            {
                if (!stack.TryPop(out int opening) || Tokens[opening].Value + t.Value is not ("{}" or "()" or "[]"))
                    throw t.Error("Mismatched delimiter.");
                end.Add(opening, i);
            }
        }
        if (stack.Count != 0) throw Tokens[stack.Peek()].Error("Unclosed delimiter.");
        Index(0, Tokens.Length - 1, "", false);
    }

    public ScriptInventory Inventory() => new(Hash, Length, Functions.Values.Select(f => f.Info).ToArray(), [.. Defines.Keys], Aliases)
    {
        ExpressionDefines = [.. Computed.Keys],
        EventDeclarations = [.. Events.Values]
    };
    internal static string Inside(string scope, string name) => scope == "" ? name : scope + "::" + name;

    int Macro(int pos)
    {
        var marker = Tokens[pos];
        int last = pos + 1;
        while (last < Tokens.Length - 1 && Tokens[last].Line == marker.Line) last++;
        bool expression = last - pos >= 6 && Tokens[pos+3].Is("(") && end[pos+3] == last - 1;
        if (last - pos < 4 || !Tokens[pos+1].Is("define") || Tokens[pos+2].Kind != Kind.Name ||
            (!expression && (last - pos > 5 || last - pos == 5 && !Tokens[pos+3].Is("-"))))
            throw marker.Error("Only numeric or identifier #define declarations are available. Resolve includes and conditional directives first.");
        string name = Tokens[pos+2].Value;
        if (!DefineLines.TryAdd(name, marker.Line)) throw marker.Error("Duplicate define " + name);
        if (expression)
        {
            var body = Tokens[(pos+3)..last];
            if (body.Length > 256 || body.Any(t => t.Kind is not (Kind.Name or Kind.Number) &&
                (t.Kind != Kind.Marker || t.Value is not ("(" or ")" or "+" or "-" or "*" or "/" or "%"))))
                throw marker.Error("Expected bounded numeric #define expression.");
            Computed.Add(name, body);
        }
        else if (last - pos == 4 && Tokens[last-1].Kind == Kind.Name) Aliases.Add(name, Tokens[last-1].Value);
        else Defines.Add(name, Tokens[last-1].Number() * (last - pos == 5 ? -1 : 1));
        return last;
    }

    // A scriptEvent prototype describes a host call, never a field named
    // after its return type. Duplicate compatible declarations are harmless.
    int Event(Token result, int pos, int last)
    {
        if (pos >= last || Tokens[pos].Kind != Kind.Name) throw result.Error("Missing scriptEvent name.");
        var name = Tokens[pos++];
        if (pos >= last || !Tokens[pos].Is("(")) throw name.Error("Expected scriptEvent parameters.");
        int close = end[pos++];
        var parameters = new List<string>();
        while (pos < close)
        {
            if (Tokens[pos].Kind != Kind.Name) throw name.Error("Expected event parameter type.");
            parameters.Add(Tokens[pos++].Value);
            if (pos < close && Tokens[pos].Kind == Kind.Name) pos++;
            if (pos == close) break;
            if (!Tokens[pos++].Is(",") || pos == close) throw name.Error("Invalid scriptEvent parameters.");
        }
        if (close + 1 >= last || !Tokens[close+1].Is(";")) throw name.Error("Unterminated scriptEvent.");
        if (Events.TryGetValue(name.Value, out var existing) &&
            (existing.Result != result.Value || !existing.Parameters.SequenceEqual(parameters)))
            throw name.Error("Conflicting scriptEvent declaration.");
        Events.TryAdd(name.Value, new EventDeclaration(name.Value, name.Line, result.Value, parameters.ToArray()));
        return close + 2;
    }

    void Index(int pos, int last, string scope, bool inObject)
    {
        while (pos < last)
        {
            var type = Tokens[pos++];
            if (type.Is(";")) continue;
            if (type.Is("#")) { pos = Macro(pos - 1); continue; }
            if (type.Kind != Kind.Name || Tokens[pos].Kind != Kind.Name) throw type.Error("Expected declaration.");
            var name = Tokens[pos++];
            if (type.Is("scriptEvent"))
            {
                if (scope != "") throw type.Error("A scriptEvent must be at file scope.");
                pos = Event(name, pos, last);
                continue;
            }
            if (type.Is("namespace") || type.Is("object"))
            {
                if (Tokens[pos].Is(":"))
                {
                    pos++;
                    if (Tokens[pos++].Kind != Kind.Name) throw name.Error("Missing base name.");
                }
                if (Tokens[pos].Is(";")) { pos++; continue; }
                if (!Tokens[pos].Is("{")) throw name.Error("Missing scope body.");
                Index(pos + 1, end[pos], Inside(scope, name.Value), type.Is("object"));
                pos = end[pos] + 1;
                continue;
            }
            string owner = scope;
            while (Tokens[pos].Is("::"))
            {
                owner = Inside(owner, name.Value);
                pos++;
                name = Tokens[pos++];
                if (name.Kind != Kind.Name) throw name.Error("Missing scoped name.");
            }
            string full = Inside(owner, name.Value);
            if (Tokens[pos].Is("("))
            {
                int args = pos;
                pos = end[args] + 1;
                if (Tokens[pos].Is(";")) { pos++; continue; }
                if (!Tokens[pos].Is("{")) throw name.Error("Missing function body.");
                int close = end[pos];
                var info = new Definition(full, name.Line, Tokens[close].Line, type.Value);
                if (!Functions.TryAdd(full, new Function(info, owner, name, args, pos, close)))
                    throw name.Error("Ambiguous definition " + full);
                for (int i = pos + 1; i < close; i++)
                    if (Tokens[i].Is("#")) throw Tokens[i].Error("Preprocessor directive in function body.");
                pos = close + 1;
                continue;
            }
            bool complex = !Tokens[pos].Is(";");
            if (!Fields.TryAdd(full, new Slot(name, type.Value, complex || !inObject, scope == "" && !inObject ? pos : -1)))
                throw name.Error("Duplicate variable " + full);
            while (pos < last && !Tokens[pos].Is(";"))
            {
                if (Tokens[pos].Is("{") || Tokens[pos].Is("#")) throw name.Error("Invalid field declaration.");
                pos++;
            }
            if (pos >= last) throw name.Error("Missing declaration terminator.");
            pos++;
        }
    }
}
