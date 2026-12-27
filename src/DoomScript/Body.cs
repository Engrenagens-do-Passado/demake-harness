using System.Text;
using static helengine.demake.doomscript.Conversion;

namespace helengine.demake.doomscript;

internal sealed partial class Body
{
    const string Sequence = "global::System.Collections.Generic.IEnumerable<int>";
    readonly Conversion conversion;
    readonly Function fn;
    readonly StringBuilder output;
    readonly Dictionary<string, string> locals = new(StringComparer.Ordinal);
    readonly Token[] tokens;
    int pos, indent = 2, depth, loops, serial;
    int? time = 0;
    bool Bounded => conversion.Profile.MaxCallDepth > 0;
    string NextDepth => Bounded ? ", callDepth + 1" : "";
    bool ReturnsValue => fn.Info.ReturnType != "void";
    Token Current => tokens[pos];
    Token Take()
    {
        if (pos >= fn.End) throw Current.Error("Unexpected end of routine.");
        return tokens[pos++];
    }

    public Body(Conversion conversion, Function fn, StringBuilder output)
    {
        this.conversion = conversion;
        this.fn = fn;
        this.output = output;
        tokens = conversion.Source.Tokens;
        pos = fn.Body + 1;
    }

    bool Accept(string value)
    {
        if (!Current.Is(value)) return false;
        Take();
        return true;
    }

    void Expect(string value)
    {
        if (!Accept(value)) throw Current.Error($"Expected '{value}' in {fn.Info.Name}.");
    }

    Token Name()
    {
        var t = Take();
        return t.Kind == Kind.Name ? t : throw t.Error("Expected an identifier.");
    }

    void Line(string statement) => output.Append(' ', 4 * indent).AppendLine(statement);

    void Site(Token key, string kind, string name, string? literal = null) =>
        conversion.Sites.Add(new(fn.Info.Name, key.Line, kind, name, literal, time));

    void Local(Token name, string type)
    {
        if (Component(name.Value, out var vector, out _) && locals.GetValueOrDefault(vector) == "vector"
            || type == "vector" && new[] { "_x", "_y", "_z" }.Any(s => locals.ContainsKey(name.Value + s)))
            throw name.Error("Duplicate vector component " + name.Value);
        if (!locals.TryAdd(name.Value, type) || conversion.TryConstant(name, out _))
            throw name.Error("Duplicate or shadowed local " + name.Value);
    }

    public void Write()
    {
        var parameters = conversion.Parameters(fn);
        foreach (var p in parameters) Local(fn.Name with { Value = p.Name }, p.Type);
        string args = string.Join(", ", parameters.Select(p => CSharp(p.Type) + " local_" + p.Name));
        string values = string.Concat(parameters.Select(p => ", local_" + p.Name));
        string tail = args.Length > 0 ? ", " + args : "";
        output.AppendLine().AppendLine($"    // {fn.Info.Name}, source line {fn.Name.Line}");
        string depth = Bounded ? ", int callDepth" : "";
        string startDepth = Bounded ? ", 1" : "";
        if (ReturnsValue)
        {
            if (conversion.Profile.ValueEntries.ContainsKey(fn.Info.Name))
                output.AppendLine($"    internal {CSharp(fn.Info.ReturnType)} Script_{fn.Name.Value}({args}) =>")
                    .AppendLine($"        Value_{fn.Name.Value}(new ScriptTurn(){startDepth}{values});");
            output.AppendLine($"    {CSharp(fn.Info.ReturnType)} Value_{fn.Name.Value}(ScriptTurn turn{depth}{tail})");
        }
        else
            output.AppendLine($"    internal {Sequence} Script_{fn.Name.Value}({args}) =>")
                .AppendLine($"        Run_{fn.Name.Value}(new ScriptTurn(){startDepth}{values});")
                .AppendLine($"    {Sequence} Run_{fn.Name.Value}(ScriptTurn turn{depth}{tail})");
        output.AppendLine("    {");
        if (Bounded)
            Line($"if (callDepth > {conversion.Profile.MaxCallDepth}) throw new global::System.InvalidOperationException(\"Script call depth exceeded.\");");
        Line("turn.Step();");
        bool terminates = false;
        while (pos < fn.End)
        {
            if (terminates) throw Current.Error("Statement after unconditional return.");
            terminates = Statement();
        }
        if (ReturnsValue && !terminates) throw fn.Name.Error("Every path must return a value.");
        if (!terminates) Line("yield break;");
        output.AppendLine("    }");
    }

    bool Nested()
    {
        if (++depth > 64) throw Current.Error("Statement nesting limit reached.");
        Line("{");
        indent++;
        var previous = locals.Keys.ToArray();
        bool terminated = false;
        if (Accept("{"))
        {
            while (!Accept("}"))
            {
                if (terminated) throw Current.Error("Statement after unconditional return.");
                terminated = Statement();
            }
        }
        else terminated = Statement();
        foreach (var name in locals.Keys.Except(previous).ToArray()) locals.Remove(name);
        indent--;
        Line("}");
        depth--;
        return terminated;
    }

    bool Statement()
    {
        var head = Current;
        if (Accept(";")) return false;
        if (head.Is("{")) return Nested();
        if (head.Kind == Kind.Name && Type(head.Value))
        {
            Take();
            var name = Name();
            bool hasValue = Accept("=");
            string initial = hasValue ? As(Expression(), head.Value, name) : Initial(head.Value);
            Expect(";");
            Local(name, head.Value);
            // Some declarations in the source have no uses. Keep initializer
            // effects and omit only the unused storage from the compiled code.
            if (Array.FindIndex(tokens, pos, fn.End - pos, t => t.Is(name.Value) ||
                head.Value == "vector" && t.Kind == Kind.Name && Component(t.Value, out var owner, out _) && owner == name.Value) >= 0)
                Line($"{CSharp(head.Value)} local_{name.Value} = {initial};");
            else if (hasValue) Line($"_ = {initial};");
            return false;
        }
        if (Accept("if"))
        {
            Expect("(");
            string condition = Truth(Expression(), head);
            Expect(")");
            time = null;
            Line(condition is "true" or "false" ? $"if (ScriptTest({condition}))" : $"if ({condition})");
            bool yes = Nested();
            if (!Accept("else")) return false;
            Line("else");
            bool no = Nested();
            return yes && no;
        }
        if (Accept("do"))
        {
            // idCompiler::ParseDoWhileStatement patches continue to the body,
            // skipping the condition for this iteration. C# do/while would test it.
            time = null;
            Line("while (ScriptTest(true))");
            Line("{");
            indent++;
            Line("turn.Step();");
            loops++;
            Nested();
            loops--;
            Expect("while");
            Expect("(");
            var condition = Truth(Expression(), head);
            Expect(")");
            Expect(";");
            Line($"if (!ScriptTest({condition})) break;");
            indent--;
            Line("}");
            return false;
        }
        if (head.Is("eachFrame") && tokens[pos + 1].Is("{"))
        {
            if (ReturnsValue) throw head.Error("A value routine cannot suspend.");
            if (conversion.Source.DefineLines.ContainsKey("eachFrame")) throw head.Error("Ambiguous eachFrame macro.");
            Take();
            conversion.Require("waitFrame", "int ScriptFrameMilliseconds()");
            time = null;
            Site(head, "frame", "eachFrame");
            // The native for-loop runs its first body immediately and its
            // waitFrame increment on both ordinary completion and continue.
            string flag = "entered" + ++serial;
            Line($"bool {flag} = false;");
            Line("while (ScriptTest(true))");
            Line("{");
            indent++;
            Line($"if ({flag}) yield return turn.Pause(ScriptFrameMilliseconds());");
            Line($"{flag} = true;");
            Line("turn.Step();");
            loops++;
            Nested();
            loops--;
            indent--;
            Line("}");
            return false;
        }
        if (head.Is("while") || head.Is("for"))
        {
            Take();
            Expect("(");
            time = null;
            string before = "", after = "";
            if (head.Is("for")) { if (!Current.Is(";")) before = Assignment(); Expect(";"); }
            var condition = Truth(Expression(), head);
            if (head.Is("for")) { Expect(";"); if (!Current.Is(")")) after = Assignment(); }
            Expect(")");
            Line(head.Is("for") ? $"for ({before}; ScriptTest({condition}); {after})" : $"while (ScriptTest({condition}))");
            loops++;
            LoopBody();
            loops--;
            return false;
        }
        if (Accept("break") || Accept("continue"))
        {
            if (loops == 0) throw head.Error("Loop control outside loop.");
            Expect(";");
            Line(head.Value + ";");
            return false;
        }
        if (Accept("return"))
        {
            if (ReturnsValue)
            {
                if (Current.Is(";")) throw head.Error("This routine must return a value.");
                var value = As(Expression(), fn.Info.ReturnType, head);
                Line($"return {value};");
            }
            else Line("yield break;");
            Expect(";");
            time = null;
            return true;
        }
        if (Accept("thread"))
        {
            var name = Name();
            Invoke(name, true);
            Expect(";");
            return false;
        }
        if (head.Kind == Kind.Name && tokens[pos+1].Is("(") && conversion.Source.Functions.ContainsKey(conversion.Resolve(head.Value)))
        {
            Invoke(Take(), false);
            Expect(";");
            return false;
        }
        if ((head.Is("sys") && tokens[pos+1].Is(".") && (tokens[pos+2].Is("wait") || tokens[pos+2].Is("waitFrame")))
            || (head.Is("waitFrame") || head.Is("waitUntil")) && tokens[pos+1].Is("("))
        {
            Wait();
            Expect(";");
            return false;
        }
        if (head.Kind == Kind.Name && !tokens[pos+1].Is(".") && !tokens[pos+1].Is("("))
        {
            string change = Assignment();
            Expect(";");
            Line(change + ";");
            return false;
        }
        var action = Primary(true);
        Expect(";");
        if (action.Type != "statement") throw head.Error("Expected a bound action.");
        Line(action.Code);
        return false;
    }

    void LoopBody()
    {
        Line("{");
        indent++;
        Line("turn.Step();");
        Nested();
        indent--;
        Line("}");
    }

    void Wait()
    {
        if (ReturnsValue) throw Current.Error("A value routine cannot suspend.");
        bool system = Accept("sys");
        if (system) Expect(".");
        var name = Name();
        Expect("(");
        if (name.Is("wait"))
        {
            Value arg = Expression();
            string delay = As(arg, "float", name);
            Expect(")");
            if (arg.Number is float seconds)
            {
                if (seconds * 1000f is < 1f or >= 2147483648f)
                    throw name.Error("A nonpositive or out-of-range wait cannot be scheduled.");
                int ms = (int)(seconds * 1000f);
                Site(name, "wait", "sys.wait", ms.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Line($"yield return turn.Pause({ms});");
                time = checked(time + ms);
            }
            else
            {
                Site(name, "wait", "sys.wait");
                Line($"yield return turn.Pause(ScriptMilliseconds({delay}));");
                time = null;
            }
            return;
        }
        conversion.Require("waitFrame", "int ScriptFrameMilliseconds()");
        if (name.Is("waitUntil"))
        {
            Site(name, "waitUntil", "waitUntil");
            time = null;
            string test = Truth(Expression(), name);
            Line($"while (!ScriptTest({test}))");
            Line("    yield return turn.Pause(ScriptFrameMilliseconds());");
        }
        else
        {
            Site(name, "frame", "waitFrame");
            Line("yield return turn.Pause(ScriptFrameMilliseconds());");
            time = null;
        }
        Expect(")");
    }

    void Invoke(Token name, bool fork)
    {
        if (ReturnsValue) throw name.Error("A value routine cannot start or yield to another coroutine.");
        var callee = conversion.Call(fn, name);
        var parameters = conversion.Parameters(callee);
        var args = Arguments();
        if (args.Count != parameters.Length) throw name.Error("Wrong number of arguments for " + name.Value);
        var names = args.Select((a, i) => As(a, parameters[i].Type, name)).ToArray();
        Site(name, fork ? "thread" : "call", callee.Info.Name);
        if (fork)
        {
            conversion.Require("thread", $"void ScriptFork({Sequence} child)");
            Line($"ScriptFork(Script_{name.Value}({string.Join(", ", names)}));");
        }
        else
        {
            string actual = string.Concat(names.Select(n => ", " + n));
            Line($"foreach (int pause{++serial} in Run_{name.Value}(turn{NextDepth}{actual})) yield return pause{serial};");
            Line("if (turn.Stopped) yield break;");
            time = null;
        }
    }

    string Assignment()
    {
        var name = Name();
        var left = Variable(name);
        var op = Take();
        if (op.Is("++") || op.Is("--"))
        {
            if (left.Type != "float") throw name.Error("Increment needs a float.");
            return left.Code + op.Value;
        }
        if (op.Is("|=") || op.Is("&="))
        {
            var right = Expression();
            if (left.Type != "float" || right.Type != "float") throw op.Error("Bit assignment needs two floats.");
            return $"{left.Code} = (float)((int){left.Code} {op.Value[0]} (int){right.Code})";
        }
        if (!op.Is("=") && !(left.Type == "float" && (op.Is("+=") || op.Is("-=") || op.Is("*="))))
            throw op.Error("Unsupported assignment.");
        return $"{left.Code} {op.Value} {As(Expression(), left.Type, name)}";
    }
}
