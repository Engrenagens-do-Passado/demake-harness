namespace DoomScriptTests;

internal static class Samples
{
    public const string Source = """
        #define COUNT 2
        #define LIMIT COUNT
        namespace test {
            void main() {
                // Braces, comments and semicolons in strings are data.
                sys.note("start;/*not a comment*/{}");
                thread bell(0.1009);
                noteEach();
                sys.wait(0.0129);
                $lamp.show();
                sys.wait(0.087);
                sys.note("parent");
            }
            void bell(float seconds) {
                sys.note("child");
                sys.wait(seconds);
                sys.note("ring");
            }
            void noteEach() {
                float i;
                entity thing;
                for (i = 1; i <= LIMIT; i++) {
                    thing = sys.getEntity("station" + i);
                    thing.show();
                }
            }
            void unused() { unknown(); }
        }
        """;

    public const string Host = """
        using System;
        using System.Collections.Generic;
        namespace Fixture;
        internal sealed partial class Logic
        {
            readonly PriorityQueue<Action,(int,long)> queue = new();
            readonly List<string> messages = new();
            int time;
            long id;
            private partial void ScriptSystem_note(string arg0) => messages.Add(time + "/" + arg0);
            private partial string ScriptSystem_getEntity(string arg0) => arg0;
            private partial void ScriptEntity_show(string target) => ScriptSystem_note(target);
            private partial void ScriptFork(IEnumerable<int> child)
            {
                var iterator = child.GetEnumerator();
                void Advance()
                {
                    if (iterator.MoveNext()) queue.Enqueue(Advance, (time + iterator.Current, id++));
                    else iterator.Dispose();
                }
                Advance();
            }
            public static string Test()
            {
                var run = new Logic();
                run.ScriptFork(run.Script_main());
                while (run.queue.TryDequeue(out var resume, out var key))
                {
                    run.time = key.Item1;
                    resume();
                }
                return string.Join("|", run.messages);
            }
        }
        """;

    public const string States = """
        object unit : base {
            float counter;
            void active();
        };
        void unit::active() {
            counter += 1;
            if (false && readInput()) log("discard");
            if (true || readInput()) log("live");
            waitUntil(ready);
            setNextState("listen");
            log("after next");
            finish();
            log("unreachable after nested state");
        }
        void unit::finish() {
            setState("listen");
            log("unreachable");
        }
        void unit::listen() {
            log("heard " + counter);
            waitFrame();
            counter++;
            if (ready) setState("listen");
            log("unexpected");
        }
        """;

    public const string StateHost = """
        using System;
        using System.Collections.Generic;
        namespace Fixture;
        internal sealed partial class Logic
        {
            readonly List<string> events = new();
            private partial int ScriptFrameMilliseconds() => 0;
            private partial bool ScriptSelf_readInput() { events.Add("read"); return true; }
            private partial void ScriptSelf_setNextState(string arg0) => events.Add("pending " + arg0);
            string target = "";
            private partial void ScriptSelf_setState(string arg0) { target = arg0; events.Add("change " + arg0); }
            private partial void ScriptSelf_log(string arg0) => events.Add(arg0);
            public static string Test()
            {
                var run = new Logic();
                foreach (string bad in new[]{"finish","unknown","aCtiVe","unit::active"})
                {
                    try { run.ScriptEnterState(bad); throw new Exception("Unbound state was accepted"); }
                    catch (ArgumentException) {}
                }
                using var active = run.ScriptEnterState("active").GetEnumerator();
                if (!active.MoveNext() || active.Current != 0) throw new Exception("Expected manual suspension");
                run.ScriptField_ready = true;
                if (active.MoveNext()) throw new Exception("State did not end");
                using var listen = run.ScriptEnterState(run.target).GetEnumerator();
                if (!listen.MoveNext() || listen.Current != 0 || listen.MoveNext()) throw new Exception("Frame boundary");
                using var again = run.ScriptEnterState(run.target).GetEnumerator();
                if (!again.MoveNext()) throw new Exception("State re-entry");
                return string.Join("|",run.events);
            }
        }
        """;
}
