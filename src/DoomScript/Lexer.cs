using System.Globalization;
using System.Text;

namespace helengine.demake.doomscript;

internal enum Kind { Name, Number, Text, Vector, Marker, End }

internal readonly record struct Token(Kind Kind, string Value, int Line, int Column)
{
    public bool Is(string value) => Kind is Kind.Name or Kind.Marker && Value == value;
    public InvalidDataException Error(string message) => new($"DoomScript ({Line},{Column}): {message}");
    public float Number() => Kind == Kind.Number &&
        float.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && float.IsFinite(parsed)
        ? parsed : throw Error("Expected a finite decimal.");
}

/// <summary>Lexes the single-byte script source. Comments are recognized only outside strings.</summary>
internal static class Lexer
{
    public static bool Identifier(string value) => !string.IsNullOrEmpty(value) && value.Length <= 128 &&
        (char.IsAsciiLetter(value[0]) || value[0] == '_') && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    public static Token[] Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > 8_388_608) throw new InvalidDataException("Expected a script of 1 to 8388608 bytes.");
        if (bytes.Contains((byte)0)) throw new InvalidDataException("NUL in script.");
        var text = Encoding.Latin1.GetString(bytes).ReplaceLineEndings("\n");
        var tokens = new List<Token>();
        int at = 0, line = 1, start = 0;
        char Peek(int delta = 0) => at + delta < text.Length ? text[at + delta] : '\0';
        void Step()
        {
            if (text[at++] == '\n') { line++; start = at; }
        }
        while (at < text.Length)
        {
            char c = Peek();
            if (char.IsWhiteSpace(c)) { Step(); continue; }
            var here = new Token(Kind.Marker, "", line, at - start + 1);
            if (tokens.Count >= 1_000_000) throw here.Error("Token limit reached.");
            if (c == '/' && Peek(1) == '/')
            {
                while (Peek() is not ('\n' or '\0')) Step();
                continue;
            }
            if (c == '/' && Peek(1) == '*')
            {
                Step(); Step();
                while (Peek() != '\0' && !(Peek() == '*' && Peek(1) == '/')) Step();
                if (Peek() == '\0') throw here.Error("Unclosed comment.");
                Step(); Step();
                continue;
            }
            int from = at;
            if (c == '"' || c == '\'')
            {
                var value = new StringBuilder();
                Step();
                while (Peek() != c)
                {
                    if (Peek() is '\n' or '\0') throw here.Error("Unclosed literal.");
                    if (Peek() == '\\')
                    {
                        Step();
                        value.Append(Peek() switch
                        {
                            '\\' => '\\', '"' => '"', '\'' => '\'', 't' => '\t', 'r' => '\r', 'n' => '\n',
                            _ => throw here.Error("Unsupported escape in literal.")
                        });
                    }
                    else value.Append(Peek());
                    Step();
                }
                Step();
                tokens.Add(here with { Kind = c == '"' ? Kind.Text : Kind.Vector, Value = value.ToString() });
            }
            else if (char.IsAsciiLetter(c) || c == '_')
            {
                while (char.IsAsciiLetterOrDigit(Peek()) || Peek() == '_') Step();
                if (at - from > 128) throw here.Error("Identifier too long.");
                tokens.Add(here with { Kind = Kind.Name, Value = text[from..at] });
            }
            else if (char.IsAsciiDigit(c) || c == '.' && char.IsAsciiDigit(Peek(1)))
            {
                while (char.IsAsciiDigit(Peek())) Step();
                if (Peek() == '.') { Step(); while (char.IsAsciiDigit(Peek())) Step(); }
                if (Peek() is 'e' or 'E')
                {
                    Step();
                    if (Peek() is '+' or '-') Step();
                    if (!char.IsAsciiDigit(Peek())) throw here.Error("Missing exponent.");
                    while (char.IsAsciiDigit(Peek())) Step();
                }
                tokens.Add(here with { Kind = Kind.Number, Value = text[from..at] });
            }
            else
            {
                if (!"{}()[],;:.=$#!+-*/%&|<>~^?".Contains(c)) throw here.Error("Unsupported character.");
                Step();
                if (Peek() != '\0' && text[from..(at + 1)] is "::" or "==" or "!=" or "&&" or "||"
                    or "++" or "--" or "<=" or ">=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=") Step();
                tokens.Add(here with { Value = text[from..at] });
            }
        }
        tokens.Add(new Token(Kind.End, "", line, at - start + 1));
        return [.. tokens];
    }
}
