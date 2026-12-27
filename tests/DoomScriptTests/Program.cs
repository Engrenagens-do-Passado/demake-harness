using System.Globalization;
using System.Text;
using helengine.demake.doomscript;

namespace DoomScriptTests;

internal static partial class Program
{
    static int checks;
    static byte[] Bytes(string s) => Encoding.Latin1.GetBytes(s);

    static void Check(bool passed, string name)
    {
        if (!passed) throw new InvalidDataException("Failed: " + name);
        checks++;
    }

    static void Reject(Action work, string diagnostic)
    {
        try { work(); }
        catch (InvalidDataException e) when (e.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase))
        { checks++; return; }
        throw new InvalidDataException("Missing diagnostic: " + diagnostic);
    }

    static ScriptProfile Profile(string entry = "test::main") => new()
    {
        Version = 1, Namespace = "Fixture", ClassName = "Logic", Entries = [entry],
        Events = new() {
            ["sys.note"] = new() { Parameters = ["string"] },
            ["sys.getEntity"] = new() { Parameters = ["string"], Result = "entity" },
            ["entity.show"] = new()
        }
    };

    static void Positive()
    {
        byte[] source = Bytes(Samples.Source);
        var profile = Profile();
        var index = DoomScriptCompiler.Inspect(source);
        Check(index.Definitions.Length == 4 && index.Aliases["LIMIT"] == "COUNT", "declarations");
        var t = DoomScriptCompiler.Compile(source, profile);
        Check(t.Report.Converted.Length == 3 && t.Report.Unselected.SequenceEqual(["test::unused"]), "reachability");
        Check(t.Report.Sites.Single(x => x.Kind == "thread").Target == "test::bell", "thread reference");
        Check(t.Report.Sites.Any(x => x.Kind == "wait" && x.Literal == "12"), "seconds to ms truncation");
        Check(t.Report.Sites.Single(x => x.Literal == "ring").TimeMs == null, "dynamic times");
        Check(t.Report.SourceSha256 == index.SourceSha256 && t.Report.SourceBytes == source.Length, "provenance");
        Check(Execution.Run(t, Samples.Host) ==
            "0/start;/*not a comment*/{}|0/child|0/station1|0/station2|12/lamp|99/parent|100/ring", "schedule and entities");

        var state = new ScriptProfile
        {
            Version = 1, Namespace = "Fixture", ClassName = "Logic", Entries = ["unit::active"],
            Fields = new() { ["ready"] = "boolean" },
            Events = new() {
                ["readInput"] = new() { Result = "boolean" },
                ["log"] = new() { Parameters = ["string"] },
                ["setState"] = new() { Parameters = ["string"], Effect = "state" },
                ["setNextState"] = new() { Parameters = ["string"], Effect = "nextState" }
            }
        };
        var machine = DoomScriptCompiler.Compile(Bytes(Samples.States), state);
        Check(machine.Report.Converted.Length == 3 && machine.Report.Sites.Count(c => c.Kind == "state") == 2 &&
            machine.Report.Sites.Count(c => c.Kind == "nextState") == 1, "state graph");
        Check(Execution.Run(machine, Samples.StateHost) ==
            "read|read|live|pending listen|after next|change listen|heard 1|change listen|heard 2",
            "eager evaluation, transition, suspension and re-entry");
        Reject(() => DoomScriptCompiler.Compile(Bytes(Samples.States.Replace("void unit::listen", "void unit::missing")), state),
            "Missing function");
        Reject(() => DoomScriptCompiler.Compile(Bytes(Samples.States.Replace("setState(\"listen\")", "setState(\"a\" + counter)")), state),
            "Dynamic state");
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
            var again = DoomScriptCompiler.Compile(source, profile);
            Check(t.Code == again.Code && t.Report.CodeSha256 == again.Report.CodeSha256, "locale independence");
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    static void MultiFrame()
    {
        var config = Profile("main");
        config.Events["external"] = new() { Result = "string" };
        config.Events["waitSignal"] = new() { Parameters = ["string"], Effect = "multiFrame" };
        var tx = DoomScriptCompiler.Compile(Bytes("""
            void main() {
                waitSignal(external());
                sys.note("resumed");
            }
            """), config);
        Check(tx.Report.Sites.Last().TimeMs == null, "unknown host delay");
        string value = Execution.Run(tx, """
            namespace Fixture;
            internal sealed partial class Logic {
                int reads, polls, arms;
                string note = "";
                private partial void ScriptSystem_note(string arg0) => note = arg0;
                private partial string ScriptSelf_external() => (++reads).ToString();
                private partial int ScriptFrameMilliseconds() => 16;
                private partial bool ScriptSelf_waitSignal(string arg0, bool firstCall) {
                    if (arg0 != "1") throw new System.Exception("Argument re-evaluated");
                    if (firstCall) arms++;
                    return ++polls == 3;
                }
                public static string Test() {
                    var sample = new Logic();
                    using var fiber = sample.Script_main().GetEnumerator();
                    int elapsed = 0;
                    while(fiber.MoveNext()) elapsed += fiber.Current;
                    return $"{elapsed} {sample.note} {sample.arms} {sample.polls} {sample.reads}";
                }
            }
            """);
        Check(value == "32 resumed 1 3 1", "preserved arguments and single event arm");
        var arithmetic = DoomScriptCompiler.Compile(Bytes("""
            void main() {
                float f;
                f = 7;
                sys.note("test " + (f / 2) + ":" + (f % 3) + ":" + (f & 2) + ":" + (f | 8));
            }
            """), Profile("main"));
        Check(Execution.Run(arithmetic, """
            namespace Fixture;
            internal sealed partial class Logic {
                string result = "";
                private partial void ScriptSystem_note(string arg0) => result = arg0;
                public static string Test(){
                    var run = new Logic();
                    using var f = run.Script_main().GetEnumerator();
                    if(f.MoveNext()) throw new System.Exception("Unexpected pause");
                    return run.result;
                }
            }
            """) == "test 3.500000:1:2:15", "script arithmetic and invariant float formatting");
        var hostile = DoomScriptCompiler.Compile(Bytes("""
            void main() {
                sys.note("\"}; System.Console.WriteLine(\"test\"); //");
            }
            """), Profile("main"));
        Check(!hostile.Code.Contains("\"}; System.Console.WriteLine(\"test\")"), "literal quoting");
    }

    static void Negative()
    {
        void Bad(string body, string msg) => Reject(() => DoomScriptCompiler.Compile(Bytes("void f() { " + body + " }"), Profile("f")), msg);
        Bad("sys.missing();", "Unbound event");
        Bad("thread ghost();", "Missing function");
        Bad("thread f();", "Recursive");
        Bad("float v; v=1/0;", "Divide by zero");
        Bad("f();", "Recursive");
        Bad("sys.wait(0);", "nonpositive");
        Bad("sys.wait(-1);", "nonpositive");
        Bad("sys.wait(1e999);", "finite decimal");
        Bad("sys.note();", "argument count");
        Bad("sys.note($unit);", "Expected string");
        Bad("float a; float a;", "Duplicate");
        Bad("float a; a = sys.note(\"x\");", "Void action");
        Bad("float a; a = missing;", "Unbound variable");
        Bad("break;", "outside loop");
        Bad("sys.wait(1)", "Expected ';'");
        Bad("/*", "Unclosed comment");
        Bad("sys.note(\"", "Unclosed literal");
        Bad("if (1] {}", "Mismatched delimiter");
        Bad("sys.note(\"" + new string('x', 128) + "\");", "buffer");
        Bad("sys.wait(" + new string('!', 76) + "false);", "depth");
        Reject(() => DoomScriptCompiler.Compile(Bytes("void f(){} void f(){}"), Profile("f")), "Ambiguous");
        Reject(() => DoomScriptCompiler.Compile(Bytes("float f(){return 2;}"), Profile("f")), "void routines");
        Reject(() => DoomScriptCompiler.Compile(Bytes("#include \"x\"\nvoid f(){}"), Profile("f")), "Resolve includes");
        Reject(() => DoomScriptCompiler.Compile(Bytes("#define A B\n#define B A\nvoid f(){sys.wait(A);}"), Profile("f")), "cyclic");
        Reject(() => DoomScriptCompiler.Compile(Bytes("#define A B\nvoid f(){sys.wait(A);}"), Profile("f")), "Unresolved macro");
        Reject(() => DoomScriptCompiler.Inspect([0]), "NUL");
        Reject(() => DoomScriptCompiler.ParseProfile(Bytes("{\"version\":1,\"version\":2}")), "Duplicate profile key");
        Reject(() => DoomScriptCompiler.Compile(Bytes("void f(){}"),
            new() { Version=1, Namespace="Foo; public", ClassName="X", Entries=["f"] }), "Invalid profile");
        Reject(() => DoomScriptCompiler.Compile(Bytes("void f(){}"),
            new() { Version=1, Namespace="Fixture", ClassName="Logic", Entries=["f"], SourceSha256=new string('0',64) }), "SHA-256");
        Reject(() => DoomScriptCompiler.Compile(Bytes("void f(){}"),
            new() { Version=1, Namespace="Fixture", ClassName="Logic", Entries=["f"], Events=new() { ["x;"] = new() } }), "Invalid event");
        var stuck = DoomScriptCompiler.Compile(Bytes("void f(){ while(1) {} }"), Profile("f"));
        Check(Execution.Run(stuck, """
            namespace Fixture;
            internal sealed partial class Logic {
                public static string Test() {
                    try { new Logic().Script_f().GetEnumerator().MoveNext(); }
                    catch (System.InvalidOperationException e) { return e.Message; }
                    return "";
                }
            }
            """) == "Script has not yielded.", "execution budget");
    }

    public static int Main()
    {
        try
        {
            Positive();
            MultiFrame();
            Negative();
            Language();
            Decisions();
            Entities();
            Verification();
            Console.WriteLine($"PASS {checks} DoomScript checks including compiled synthetic routines.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
