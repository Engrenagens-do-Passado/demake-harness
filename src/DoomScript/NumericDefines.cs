namespace helengine.demake.doomscript;

internal sealed partial class Conversion
{
    readonly HashSet<string> expanding = new(StringComparer.Ordinal);
    readonly Dictionary<string, float> resolved = new(StringComparer.Ordinal);

    // Only a parenthesized, numeric, single-line macro may be folded here.
    // The values of external identifiers have to be supplied by the profile.
    float Evaluate(string name, Token[] body, Token caller)
    {
        if (resolved.TryGetValue(name, out var cached)) return cached;
        if (expanding.Count >= 32 || !expanding.Add(name))
            throw caller.Error("Excessively deep or cyclic numeric macro " + name);
        int i=0, depth=0;
        Token Peek() => i<body.Length ? body[i] : throw caller.Error("Incomplete expression for " + name);

        float Parse(int priority)
        {
            if (++depth > 32) throw caller.Error("Macro expression depth exceeded.");
            var token = Peek();
            i++;
            float result;
            if (token.Kind == Kind.Number) result=token.Number();
            else if (token.Kind == Kind.Name && TryConstant(token with { Line=caller.Line },out var value) &&
                     value.Number is float number) result=number;
            else if (token.Is("-")) result=-Parse(3);
            else if (token.Is("("))
            {
                result=Parse(1);
                if (!Peek().Is(")")) throw Peek().Error("Expected ')' in numeric macro.");
                i++;
            }
            else throw token.Error("Expected numeric constant in " + name);

            while (i < body.Length)
            {
                var op=Peek();
                int precedence=op.Value switch { "+" or "-" => 1, "*" or "/" or "%" => 2, _ => 0 };
                if (precedence<priority) break;
                i++;
                float right=Parse(precedence+1);
                if ((op.Is("/") && right==0f) || (op.Is("%") && (int)right==0))
                    throw op.Error("Divide by zero in numeric macro.");
                result=op.Value switch {
                    "+"=>result+right, "-"=>result-right, "*"=>result*right, "/"=>result/right,
                    "%"=>checked((int)result)%checked((int)right), _=>throw op.Error("Unsupported macro operator.")
                };
                if (!float.IsFinite(result)) throw op.Error("Non-finite macro result.");
            }
            depth--;
            return result;
        }

        try
        {
            var result=Parse(1);
            if (i != body.Length) throw Peek().Error("Unexpected token in macro.");
            resolved.Add(name,result);
            return result;
        }
        finally { expanding.Remove(name); }
    }
}
