using helengine.demake.doomscript;

namespace DoomScriptTests;

internal static partial class Program
{
    static void Decisions()
    {
        var decision = DoomScriptCompiler.ParseProfile(Bytes("""
            {"version":1,"namespace":"Fixture","className":"Logic","entries":[],
             "valueEntries":{"select":"float","negate":"float","complement":"float","nested":"float"}}
            """));
        var bits = DoomScriptCompiler.Compile(Bytes("""
            float select(float a,float b) {
                a |= b;
                a &= ~2;
                return a;
            }
            float negate(float a) { return -a + 1; }
            float complement(float a) { return ~a + 1; }
            float nested(float a) { return select(a, 2); }
            """), decision);
        Check(bits.Report.Entries.Length == 4 && bits.Report.Converted.Length == 4, "typed entry inventory");
        Check(Execution.Run(bits, """
            namespace Fixture;
            internal sealed partial class Logic {
                public static string Test(){
                    var x=new Logic();
                    return $"{x.Script_select(2.9f,9.5f)} {x.Script_select(-2.9f,1.1f)} {x.Script_negate(3)} {x.Script_complement(2)} {x.Script_nested(34)}";
                }
            }
            """) == "9 -3 -4 -4 32", "integer conversion, update, complement and original unary precedence");
        var clock = new ScriptProfile {
            Version=1, Namespace="Fixture", ClassName="Logic", Entries=["start"],
            ValueEntries = new(){["flag"]="float"}, MaxCallDepth=3,
            Events=new(){ ["swap"]=new(){Effect="channelState",Parameters=["float","string"]} }
        };
        var stream = DoomScriptCompiler.Compile(Bytes("""
            float flag(){return 1;}
            void start(){
                float n;
                eachFrame {
                    n++;
                    if(n==1) continue;
                    if(n==2) { step(1); continue; }
                    break;
                }
            }
            void step(float n){
                if(n){step(0); return;}
                swap(2,"end");
                waitFrame();
                swap(1,"end");
                waitFrame();
            }
            void end(){sys.wait(0.1);}
            """),clock);
        Check(stream.Report.Sites.Count(x=>x.Kind=="channelState" && x.Literal=="end")==2,
            "the second argument names the new channel state");
        Check(Execution.Run(stream, """
            using System;
            namespace Fixture;
            internal sealed partial class Logic {
                string events="";
                private partial int ScriptFrameMilliseconds()=>17;
                private partial bool ScriptSelf_swap(float arg0,string arg1){events += $"{arg0}{arg1} ";return arg0==1;}
                public static string Test(){
                    var x=new Logic();
                    foreach(int pause in x.ScriptEnterState("start")) x.events+=pause+" ";
                    foreach(int pause in x.ScriptEnterState("end")) x.events+=pause+" ";
                    try { _=x.ScriptEnterState("flag"); }
                    catch(ArgumentException){return x.events+"ok";}
                    return "bad state";
                }
            }
            """) == "17 2end 17 1end 100 ok", "eachFrame continue, channel ownership and nested stop");
        var bounded = new ScriptProfile {Version=1, Namespace="Fixture", ClassName="Logic", Entries=["start"], MaxCallDepth=3};
        var result=DoomScriptCompiler.Compile(Bytes("""
            void start(){ sub(); }
            void sub(){ sys.wait(.01); start(); }
            """),bounded);
        Check(Execution.Run(result, """
            namespace Fixture;
            internal sealed partial class Logic {
                public static string Test(){
                    string s="";
                    try { foreach(var pause in new Logic().Script_start())s+=pause.ToString(); }
                    catch(System.InvalidOperationException e){return s+e.Message;}
                    return "bad";
                }
            }
            """)=="10Script call depth exceeded.", "call depth persists across real waits");
        void Bad(string source,ScriptProfile settings,string message) =>
            Reject(()=>DoomScriptCompiler.Compile(Bytes(source),settings),message);
        Bad("void start(){thread start();}",bounded,"Recursive");
        Bad("void start(){other();} void other(){thread start();}",bounded,"Recursive");
        Bad("void start(){}",new(){Version=1,Namespace="Fixture",ClassName="Logic",Entries=["start"],MaxCallDepth=65},"Invalid profile");
        Bad("void start(){}",new(){Version=1,Namespace="Fixture",ClassName="Logic",Entries=["start"],MaxCallDepth=-1},"Invalid profile");
        Bad("string flag(){return \"value\";} void start(){}",clock,"return type");
        Bad("float flag(){waitFrame();return 3;} void start(){}",clock,"suspend");
        Bad("float flag(){eachFrame {} return 3;} void start(){}",clock,"suspend");
        Bad("float flag(){return 3;} void start(){string label=\"end\";swap(1,label);}",clock,"Dynamic state");
        Bad("float flag(){return 3;} void start(){swap(1,\"end\");} void end(float value){}",clock,"parameterless");
        Bad("void start(){boolean v; v|=1;}",bounded,"Bit assignment");
        Bad("void start(){float v; v&=\"x\";}",bounded,"Bit assignment");
        Bad("void start(){float v=~\"x\";}",bounded,"Bit complement");
        Bad("void start(){float v=2;v|=true;}",bounded,"Bit assignment");
        Bad("void start(){ }",new(){Version=1,Namespace="Fixture",ClassName="Logic",Entries=["start"],ValueEntries=new(){["start"]="float"}},"Invalid profile");
        Bad("void start(){ }",new(){Version=1,Namespace="Fixture",ClassName="Logic",Entries=["start"],Events=new(){["swap"]=new(){Effect="channelState",Parameters=["float"]}}},"Invalid event");
    }
}
