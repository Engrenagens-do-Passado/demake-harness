using helengine.demake.doomscript;

namespace DoomScriptTests;

internal static partial class Program
{
    static void Language()
    {
        var cfg=Profile("tool::start");
        cfg.Events["clock"] = new(){Result="float"};
        cfg.Events["step"] = new(){Parameters=["vector"]};
        cfg.Events["switchTo"] = new(){Effect="state", Parameters=["string"]};
        var source=Bytes("""
            object tool { boolean left; };
            string tool::pose(boolean flip) {
                if (flip) { return "left"; } else { return "right"; }
            }
            void tool::start(){
                float i;
                do {
                    i++;
                    if(i==1) continue;
                    sys.note(pose(left));
                    sys.wait(0.1);
                    left=!left;
                } while(clock()>i);
                switchTo("done");
            }
            void tool::done() {}
            """);
        var converted=DoomScriptCompiler.Compile(source,cfg);
        Check(converted.Report.Converted.Single(f=>f.Name=="tool::pose").ReturnType=="string",
            "value routine in reachable graph");
        Check(Execution.Run(converted,"""
            using System;
            namespace Fixture;
            internal sealed partial class Logic {
                string log="";
                private partial float ScriptSelf_clock(){ log+="?"; return 3f; }
                private partial void ScriptSelf_switchTo(string arg0){ log+=arg0; }
                private partial void ScriptSystem_note(string arg0){ log+=arg0; }
                public static string Test() {
                    var run=new Logic();
                    foreach (int pause in run.ScriptEnterState("start")) run.log+=pause.ToString();
                    return run.log;
                }
            }
            """)=="right100?left100?done", "do loop continue, conditional string return and waits");
        void Bad(string inner,string diagnostic) => Reject(()=>DoomScriptCompiler.Compile(
            Bytes("float tool::f(){"+inner+"} void tool::start(){float v=f();}"),cfg),diagnostic);
        Bad("sys.wait(0.5); return 0;","suspend");
        Bad("if(clock()) return 1;","return a value");
        Bad("return;","return a value");
        Bad("return f();","Recursive");
        Bad("switchTo(\"start\"); return 1;","yield");
        Bad("return $unit;","Expected float");
        var math=DoomScriptCompiler.Compile(Bytes("""
            #define COUNT 2
            #define W ((60 / COUNT) * 2)
            #define A (W / 4)
            object tool { vector axis; };
            void tool::start(){
                vector rot;
                rot_x=1;
                rot_z=A;
                axis=rot*2+'0 2 0';
                step(axis);
                sys.note("dot="+(axis*'1 2 3'));
                axis_y=-axis_y;
                step(axis);
            }
            """),cfg);
        Check(Execution.Run(math,"""
            namespace Fixture;
            internal sealed partial class Logic {
                string log="";
                private partial void ScriptSelf_step(System.Numerics.Vector3 v){log+=$"{v.X}/{v.Y}/{v.Z} ";}
                private partial void ScriptSystem_note(string arg0){log+=arg0+" ";}
                public static string Test(){var x=new Logic();foreach(var _ in x.Script_start()){}return x.log;}
            }
            """)=="2/2/30 dot=96 2/-2/30 ","numeric defines, vector fields, components, sum, scale and dot");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("void tool::start(){step('0 1');}"),cfg),"three");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("void tool::start(){vector x;float x_z;}"),cfg),"component");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("void tool::start(){vector x; x='1 2 3'; float y=x*'1 2 3'; x=x/2;}"),cfg),"vector");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("#define A (B + 1)\n#define B (A + 1)\nvoid tool::start(){sys.wait(A);}"),cfg),"cyclic");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("#define A (1 / 0)\nvoid tool::start(){sys.wait(A);}"),cfg),"zero");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("#define A (missing + 1)\nvoid tool::start(){sys.wait(A);}"),cfg),"numeric");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("#define A 2 + 3\nvoid tool::start(){sys.wait(A);}"),cfg),"define");
        cfg.Globals.Add("gain","float");
        var shared=DoomScriptCompiler.Compile(Bytes("float gain = 0.25; void tool::start(){gain+=0.5;}"),cfg);
        Check(shared.Report.RequiredBindings.SequenceEqual(["global.gain"]), "shared property contract");
        Check(Execution.Run(shared,"""
            namespace Fixture;
            internal sealed partial class Logic {
                sealed class Context { public float Value=ScriptInitial_gain; }
                readonly Context context;
                Logic(Context world) => context=world;
                private partial float ScriptGlobal_gain {get => context.Value; set => context.Value=value;}
                public static string Test(){
                    var world=new Context(); var other=new Context();
                    foreach(var t in new Logic(world).Script_start()) {}
                    var second = new Logic(world);
                    if (second.ScriptGlobal_gain!=0.75f) return "reset";
                    foreach(var t in second.Script_start()) {}
                    return world.Value==1.25f && other.Value==0.25f ? "ok":"leak";
                }
            }
            """)=="ok","one global per simulation, independent of actor lifetimes");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("float gain = 2+8; void tool::start(){gain+=1;}"),cfg),"single scalar");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("string gain; void tool::start(){}"),cfg),"global");
        Reject(()=>DoomScriptCompiler.Compile(Bytes("void tool::start(){}"),cfg),"global");
    }
}
