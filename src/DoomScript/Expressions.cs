using static helengine.demake.doomscript.Conversion;

namespace helengine.demake.doomscript;

internal sealed partial class Body
{
    int nesting;

    // idCompiler gives equality and relational operators the same precedence.
    // Logical operations also share one level. Both operands run before the opcode.
    static int Precedence(Token token) => token.Kind == Kind.Marker ? token.Value switch
    {
        "&&" or "||" => 1, "==" or "!=" or "<" or ">" or "<=" or ">=" => 2,
        "+" or "-" => 3, "*" or "/" or "%" or "&" or "|" => 4, _ => 0
    } : 0;

    Value Expression(int minimum = 1)
    {
        if (++nesting > 64) throw Current.Error("Expression depth limit reached.");
        Value value = Primary(false);
        int count = 0;
        while (Precedence(Current) >= minimum)
        {
            if (++count > 128) throw Current.Error("Expression length limit reached.");
            var op = Take();
            var right = Expression(Precedence(op) + 1);
            value = Binary(value, op, right);
        }
        nesting--;
        return value;
    }

    static bool Component(string name, out string owner, out string member)
    {
        owner = member = "";
        if (name.Length < 3 || name[^2] != '_' || name[^1] is not ('x' or 'y' or 'z')) return false;
        owner = name[..^2];
        member = char.ToUpperInvariant(name[^1]).ToString();
        return true;
    }

    Value Variable(Token token)
    {
        if (locals.TryGetValue(token.Value, out string? type)) return new(type, "local_" + token.Value);
        if (Component(token.Value, out var name, out var member))
        {
            if (locals.TryGetValue(name, out string? owner))
            {
                if (owner == "vector") return new("float", "local_" + name + "." + member);
            }
            else if (conversion.VectorField(name))
            {
                var vec = conversion.Field(token with { Value = name });
                return new("float", vec.Code + "." + member);
            }
        }
        return conversion.Field(token);
    }

    static string Truth(Value value, Token source) => value.Type switch
    {
        "float" => $"({value.Code} != 0f)",
        "entity" or "string" => $"({value.Code}.Length != 0)",
        "boolean" => value.Code,
        "vector" => $"({value.Code} != global::System.Numerics.Vector3.Zero)",
        _ => throw source.Error("Expected a condition.")
    };

    static string As(Value value, string type, Token site)
    {
        if (type == value.Type) return value.Code;
        if (type == "boolean" && value.Type == "float") return Truth(value, site);
        if (type == "float" && value.Type == "boolean") return $"({value.Code} ? 1f : 0f)";
        if (type == "string" && value.Type == "float") return $"ScriptNumber({value.Code})";
        throw site.Error($"Expected {type}, found {value.Type}.");
    }

    static Value Binary(Value a, Token op, Value b)
    {
        string name = op.Value;
        if (name is "&&" or "||")
            return new("boolean", $"({Truth(a, op)} {name[0]} {Truth(b, op)})");
        if (name == "+" && (a.Type == "string" || b.Type == "string"))
            return new("string", $"({As(a, "string", op)} + {As(b, "string", op)})");
        if (name is "==" or "!=" && a.Type == b.Type)
            return new("boolean", $"({a.Code} {name} {b.Code})");
        if (a.Type == "vector" || b.Type == "vector")
        {
            if (a.Type == b.Type)
            {
                if (name is "+" or "-") return new("vector", $"({a.Code} {name} {b.Code})");
                if (name == "*") return new("float", $"global::System.Numerics.Vector3.Dot({a.Code}, {b.Code})");
            }
            if (name == "*" && (a.Type == "float" || b.Type == "float"))
                return new("vector", $"({a.Code} * {b.Code})");
            throw op.Error("Unsupported vector operator " + name);
        }
        string left = As(a, "float", op), right = As(b, "float", op);
        if (name is "/" or "%")
        {
            if (a.Number.HasValue && b.Number == 0f) throw op.Error("Divide by zero in constant expression.");
            string method = name == "/" ? "ScriptDivide" : "ScriptModulo";
            return new("float", $"{method}({left}, {right})");
        }
        if (name is "&" or "|") return new("float", $"((float)((int){left} {name} (int){right}))");
        return new(name is "==" or "!=" or "<" or ">" or "<=" or ">=" ? "boolean" : "float", $"({left} {name} {right})");
    }

    Value Primary(bool statement)
    {
        var start = Take();
        if (!statement && start.Is("("))
        {
            var v = Expression();
            Expect(")");
            return v;
        }
        // NOT_PRIORITY and TILDE_PRIORITY in idCompiler cover comparisons
        // through arithmetic, stopping before its logical operators.
        if (!statement && start.Is("!")) return new("boolean", $"(!{Truth(Expression(2), start)})");
        if (!statement && start.Is("~"))
        {
            var bits = Expression(2);
            if (bits.Type != "float") throw start.Error("Bit complement needs a float.");
            return new("float", $"((float)~(int){bits.Code})");
        }
        if (!statement && start.Is("-"))
        {
            var number = Expression(Current.Kind is Kind.Number or Kind.Vector ? 5 : 2);
            if (number.Type == "vector") return new("vector", $"(-{number.Code})");
            return number.Number is float f ? Numeric(-f) : new("float", $"(-{As(number, "float", start)})");
        }
        if (!statement && start.Kind == Kind.Number) return Numeric(start.Number());
        if (!statement && start.Kind == Kind.Vector)
        {
            var xyz = start.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (xyz.Length != 3) throw start.Error("Expected three float components in vector literal.");
            string components = string.Join(", ", xyz.Select(x => Numeric((start with { Value=x, Kind=Kind.Number }).Number()).Code));
            return new("vector", $"new global::System.Numerics.Vector3({components})");
        }
        if (!statement && start.Kind == Kind.Text)
        {
            if (start.Value.Length > 127) throw start.Error("String exceeds the supported script buffer.");
            return new("string", Quote(start.Value), start.Value);
        }
        Value receiver;
        if (start.Is("$"))
        {
            var named = Name();
            if (conversion.Profile.ResolveEntities)
            {
                conversion.Require("entityLookup", "string ScriptResolveEntity(string name)");
                Site(named, "entity", "entityLookup", named.Value);
                receiver = new("entity", $"ScriptResolveEntity({Quote(named.Value)})");
            }
            else receiver = new("entity", Quote(named.Value), named.Value);
        }
        else
        {
            if (start.Kind != Kind.Name) throw start.Error("Expected identifier or supported scalar.");
            if (start.Is("sys") && Accept(".")) return External(Name(), "sys.", null, statement);
            if (!statement && Current.Is("(") && conversion.Source.Functions.ContainsKey(conversion.Resolve(start.Value)))
            {
                var callee = conversion.Call(fn, start, valueCall: true);
                var parameters = conversion.Parameters(callee);
                var args = Arguments();
                if (args.Count != parameters.Length) throw start.Error("Wrong argument count for " + start.Value);
                string actual = string.Concat(args.Select((arg, i) => ", " + As(arg, parameters[i].Type, start)));
                Site(start, "valueCall", callee.Info.Name);
                return new(callee.Info.ReturnType, $"Value_{start.Value}(turn{NextDepth}{actual})");
            }
            if (Current.Is("(")) return External(start, "", null, statement);
            if (!statement && conversion.TryConstant(start, out var value)) return value;
            receiver = Variable(start);
        }
        if (!Accept("."))
        {
            if (statement) throw start.Error("Expected an action.");
            return receiver;
        }
        if (receiver.Type != "entity") throw start.Error("Member access requires an entity.");
        return External(Name(), "entity.", receiver, statement);
    }

    List<Value> Arguments()
    {
        Expect("(");
        var args = new List<Value>();
        if (!Accept(")"))
        {
            do
            {
                if (args.Count >= 64) throw Current.Error("Too many arguments.");
                args.Add(Expression());
            } while (Accept(","));
            Expect(")");
        }
        return args;
    }

    Value External(Token name, string prefix, Value? receiver, bool statement)
    {
        string key = prefix + name.Value;
        if (!conversion.Profile.Events.TryGetValue(key, out var spec)) throw name.Error("Unbound event " + key);
        if (conversion.Source.Events.TryGetValue(name.Value, out var declared) &&
            (spec.Result != declared.Result || !spec.Parameters.SequenceEqual(declared.Parameters)))
            throw name.Error("Event declaration mismatch for " + key);
        var args = Arguments();
        if (args.Count != spec.Parameters.Length) throw name.Error("Wrong argument count for " + key);
        if (ReturnsValue && spec.Effect != "call") throw name.Error("A value routine cannot yield or change state.");
        if (!statement && spec.Result == "void") throw name.Error("Void action in expression.");
        var types = new List<string>();
        var actual = new List<string>();
        if (receiver is Value owner)
        {
            types.Add("string target");
            actual.Add(owner.Code);
        }
        for (int i = 0; i < args.Count; i++)
        {
            types.Add(CSharp(spec.Parameters[i]) + " arg" + i);
            actual.Add(As(args[i], spec.Parameters[i], name));
        }
        string category = prefix switch { "sys." => "System", "entity." => "Entity", _ => "Self" };
        string handler = "Script" + category + "_" + name.Value;
        if (spec.Effect == "multiFrame")
        {
            // The interpreter repeats the event with its original argument
            // values. Only the first dispatch enters the multi-frame event.
            conversion.Require("waitFrame", "int ScriptFrameMilliseconds()");
            types.Add("bool firstCall");
            conversion.Require(key, $"bool {handler}({string.Join(", ", types)})");
            Site(name, spec.Effect, key, args.FirstOrDefault().Literal);
            int id = ++serial;
            for (int i = 0; i < actual.Count; i++)
            {
                string saved = $"event{id}_{i}";
                Line($"var {saved} = {actual[i]};");
                actual[i] = saved;
            }
            Line($"bool first{id} = true;");
            actual.Add($"first{id}");
            Line($"while (!{handler}({string.Join(", ", actual)}))");
            Line("{");
            Line($"    first{id} = false;");
            Line("    yield return turn.Pause(ScriptFrameMilliseconds());");
            time = null;
            return new("statement", "}");
        }
        bool channel = spec.Effect == "channelState";
        string result = channel ? "bool" : CSharp(spec.Result);
        conversion.Require(key, $"{result} {handler}({string.Join(", ", types)})");
        string call = $"{handler}({string.Join(", ", actual)})";
        string? target = channel ? args[1].Literal : args.FirstOrDefault().Literal;
        if (channel || spec.Effect is "state" or "nextState")
        {
            if (target == null || !Lexer.Identifier(target)) throw name.Error("Dynamic state target requires a resolver.");
            var state = conversion.Select(conversion.Resolve(target));
            if (conversion.Parameters(state).Length != 0) throw name.Error("State target must be parameterless.");
        }
        Site(name, spec.Effect == "call" ? "event" : spec.Effect, key, target);
        if (!statement) return new(spec.Result, call);
        // A request made by another channel leaves the current stack alive.
        if (channel) return new("statement", $"if ({call}) {{ turn.Stopped = true; yield break; }}");
        string stop = spec.Effect == "state" ? " turn.Stopped = true; if (turn.Stopped) yield break;" : "";
        return new("statement", call + ";" + stop);
    }
}
