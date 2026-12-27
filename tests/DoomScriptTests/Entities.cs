using helengine.demake.doomscript;

namespace DoomScriptTests;

internal static partial class Program
{
    static void Entities()
    {
        var cfg = new ScriptProfile {
            Version = 1, Namespace = "Fixture", ClassName = "Logic", Entries = ["start"],
            ResolveEntities = true,
            Events = new() {
                ["entity.choose"] = new() { Parameters = ["float","string"], Result = "string" },
                ["sys.note"] = new() { Parameters = ["string"] }
            }
        };
        const string declaration = "scriptEvent string choose(float n,string s);";
        var declared = DoomScriptCompiler.Inspect(Bytes(declaration+"\n"+declaration+"\nscriptEvent void clear();"));
        Check(declared.Definitions.Length==0&&declared.EventDeclarations.Length==2&&
            declared.EventDeclarations[0] is {Name:"choose",Line:1,Result:"string",Parameters:["float","string"]}&&
            declared.EventDeclarations[1] is {Name:"clear",Line:3,Result:"void",Parameters:[]},
            "inspect keeps the first line and signature without counting prototypes as bodies");
        var comparisons = EventContracts.Compare(declared, cfg);
        Check(comparisons.Length == 2 && comparisons[0] is { Key:"entity.choose", Status:"match", Declaration.Line:1 } &&
            comparisons[1] is { Key:"sys.note", Status:"undeclared", Declaration:null }, "separate declared and unlisted calls");
        var changed = new ScriptProfile {
            Version=1, Namespace="Fixture", ClassName="Logic", Entries=["start"],
            Events=new() {
                ["sys.choose"]=new() { Parameters=["string","float"], Result="string" },
                ["entity.choose"]=new() { Parameters=["float","string"], Result="float" },
                ["clear"]=new(), ["Clear"]=new()
            }
        };
        var types=EventContracts.Compare(declared, changed);
        Check(types.Select(r=>r.Status).SequenceEqual(["undeclared","match","different","different"]),
            "receiver, order, result and case are retained");
        changed.Events["invalid.name"] = new();
        Reject(()=>EventContracts.Compare(declared, changed),"Invalid event signature");
        var module = DoomScriptCompiler.Compile(Bytes(declaration + declaration + """
            void start(){
                entity saved=$target;
                if(saved) sys.note(saved.choose(1,"first"));
                waitFrame();
                if(!$target) sys.note("gone");
                if(saved) sys.note("captured");
            }
            """),cfg);
        Check(module.Report.Converted.Length==1 && module.Report.Sites.Count(s=>s.Kind=="entity"&&s.Literal=="target")==2,
            "scriptEvent is not an entry and entity lookups retain their source name");
        Check(Execution.Run(module,"""
            namespace Fixture;
            internal sealed partial class Logic {
                string log="";
                string live="one";
                private partial string ScriptResolveEntity(string name) => name=="target" ? live : throw new System.Exception();
                private partial int ScriptFrameMilliseconds()=>0;
                private partial string ScriptEntity_choose(string target,float arg0,string arg1)=>target+" "+arg0+" "+arg1;
                private partial void ScriptSystem_note(string arg0){log+=arg0+" ";}
                public static string Test(){
                    var x=new Logic();
                    foreach(var _ in x.Script_start()) x.live="";
                    return x.log;
                }
            }
            """)=="one 1 first gone captured ","resolve names at runtime and preserve copied handles");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("scriptEvent float choose(float n, string label); void start(){$door.choose(1,\"x\");}"),cfg),"declaration mismatch");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("scriptEvent string choose(float n); void start(){$door.choose(1,\"x\");}"),cfg),"declaration mismatch");
        Reject(()=>DoomScriptCompiler.Inspect(Bytes(declaration+"scriptEvent float choose(float n, string label);")),"Conflicting");
        Reject(()=>DoomScriptCompiler.Inspect(Bytes("scriptEvent float choose(string,);")),"parameters");
        Reject(()=>DoomScriptCompiler.Inspect(Bytes("scriptEvent float choose()")),"Unterminated");
    }
}
