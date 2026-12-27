# DoomScript to C#

`doomscript` converts a selected set of DoomScript routines into C# iterators. It reads a local script offline. It never executes the script or loads its game. The generated partial class needs a matching, trusted game adapter. An unresolved event fails conversion and an unimplemented typed handler fails compilation.

## Try a small conversion

Build with a .NET 9 or newer SDK. Keep the output outside the repository. In a Sweet Storage workspace, use a leased directory for `$work`. Set TEMP and TMP to that directory first. Run the following from the repository root using the workspace's quiet .NET launcher where required.

```powershell
dotnet build src/DoomScript/DoomScript.csproj -c Release -m:1 --artifacts-path "$work/sdk"
$tool = "$work/sdk/bin/DoomScript/release/doomscript.dll"
dotnet $tool inspect "$work/sample.script" "$work/index.json"
dotnet $tool contracts "$work/events.script" "$work/profile.json" "$work/event-report.json"
dotnet $tool convert "$work/sample.script" "$work/profile.json" "$work/Sequence.g.cs" "$work/conversion.json"
dotnet $tool verify "$work/sample.script" "$work/profile.json" "$work/Sequence.g.cs" "$work/conversion.json"
dotnet build tests/DoomScriptTests/DoomScriptTests.csproj -c Release -m:1 --artifacts-path "$work/sdk"
dotnet "$work/sdk/bin/DoomScriptTests/release/DoomScriptTests.dll"
```

Use a new output path for each conversion. Verification reads existing outputs and compares both byte for byte. Exit 0 means that the command succeeded within its scope. Exit 1 reports the error on stderr. Inspection separates routine bodies from file-level `scriptEvent` declarations. Repeated declarations with identical signatures share the first source line. Conflicting declarations fail. In the same source file, the converter checks the profile against declared parameter types, order and return types. The conversion report includes source, profile and output SHA-256 hashes, selected entries, reachable routines, skipped definitions, event sites, source lines and required bindings.

A synthetic `sample.script` can contain the following.

```text
namespace demo {
    void begin() {
        thread chime();
        sys.wait(0.25);
        $gate.open();
    }
    void chime() { sys.note("ready"); }
}
```

A matching `profile.json` selects the entry and declares the event signatures. For production data, supply `sourceSha256` with the expected digest of the source bytes.

```json
{
  "version": 1,
  "namespace": "Example",
  "className": "Sequence",
  "entries": ["demo::begin"],
  "events": {
    "sys.note": { "parameters": ["string"] },
    "entity.open": {}
  }
}
```

For the optional `contracts` check, a synthetic `events.script` matching this profile contains `scriptEvent void note(string text);` and `scriptEvent void open();`. For a real selection use its own event header. The command compares each binding with the declaration after removing a leading `sys.` or `entity.` qualifier. It writes both input hashes, the source line, expected types, supplied types and a status per binding. Exit 2 flags a difference or undeclared binding. A function implemented by another script will also appear as undeclared. Verify that script separately. An exact signature alone cannot prove receiver availability, timing, or event effects.

Implement the generated `ScriptSystem_note`, `ScriptEntity_open` and `ScriptFork` partial methods in the game. Bind the first two to its sound and door systems. Drive `Script_begin()` from the existing simulation scheduler. A child starts immediately. The host runs each enumerator to its next suspension, queues a positive delay on the simulation timeline and disposes completed or cancelled enumerators. Keep ordering stable at equal times. A child has an independent continuation. An ordinary nested call shares its parent's turn.

## Verify several profiles together

Run `dotnet $tool verify-set "$work/plan.json" "$work/coverage.json"` with a trusted local manifest. Resolve relative paths from the directory containing the manifest. For example, use the following plan after the small conversion.

```json
{
  "version": 1,
  "items": [
    { "source": "sample.script", "profile": "profile.json", "code": "Sequence.g.cs", "report": "conversion.json" }
  ]
}
```

Each item regenerates the C# and its receipt in memory, then compares both byte for byte with the supplied files. A mismatch or missing input fails the command before writing a summary. Use the original game files and pinned profiles if provenance matters. The summary includes hashes for the plan, source, profile, C# and report. Identical source bytes share a list of converted and unselected qualified names across profiles. Two different sources can define the same name and both count. The command measures reproducibility and conversion coverage. It does not compile or execute the generated code.

## What the adapter controls

* The supported values are single-precision `float`, `boolean`, `string`, named `entity` handles and `vector` values backed by `System.Numerics.Vector3`. An entity argument carries the name that the adapter resolves. Empty string denotes an absent handle. Use `fields` for typed inherited values, `constants` for verified numeric, boolean or string values and `symbols` for opaque names delivered to parameters of type `symbol`. An object field persists between calls on one instance. A new instance starts with the declared defaults.
* By default, `$gate` passes the literal name to the adapter. Set `"resolveEntities": true` when a named entity may be absent or replaced. The generated class then calls `ScriptResolveEntity("gate")` each time that expression runs. The adapter returns a nonempty handle or the empty string. Copying a handle into a local across a wait does not look the name up again. The game owns lifetime checks on previously copied handles.
* Use `globals` to bind a declared top-level scalar by name and type. A single declaration can have a literal default. The adapter provides a partial property named `ScriptGlobal_name`. Initialize the shared storage once per simulation using the generated `ScriptInitial_name`. Constructing an actor leaves shared values untouched. A vector supports `_x`, `_y` and `_z` components, three-component single-quoted literals, sums, differences, scalar multiplication and dot products.
* Each event specifies `parameters`, `result` and `effect`. Their defaults are `[]`, `void` and `call`. A `state` request ends its current call chain. A `nextState` request leaves it running. Their first argument must be the literal name of a parameterless routine. The owner applies the transition, including re-entry and discarding obsolete continuations, using its own per-update limit. The converter never schedules a transition by inventing a frame delay. When the selected scripts request a state, the generated `ScriptEnterState(name)` resolves a fresh continuation for a parameterless entry or a checked target. Matching is ordinal. It rejects unknown names and private helpers.
* For a `multiFrame` event the adapter returns a completion boolean and receives `firstCall` after its normal parameters. Arguments are evaluated once. A pending event yields to the host, which must supply the next opportunity to poll. Only the first call should arm the action.
* `sys.wait` converts single-precision seconds to integer milliseconds by truncation. A nonpositive delay needs an explicit external wakeup and is rejected. `waitFrame` and the standard `waitUntil` macro use `ScriptFrameMilliseconds`. A positive value is the host's real interval. Zero means return to a manual controller until its next evaluation. Never drain a zero-frame suspension in a tight loop. Simulation time, animation completion and client time are separate host inputs.
* `entries` selects void routines. Add `"valueEntries": {"demo::choice":"float"}` to expose a synchronous decision as `Script_choice(...)`. Use `"entries":[]` for a profile containing only value entries. The converter checks the declared return types. Value entries are excluded from state dispatch.
* `channelState` takes a channel argument followed by a literal name for a local state and any remaining arguments. The typed handler returns true if the request replaced the currently executing channel. This stops its nested calls. Returning false lets the calling controller keep running while another channel changes. The game must apply that request and own the new continuation.
* The standard `eachFrame { ... }` loop starts immediately. Both a normal iteration and `continue` wait one frame before the next pass. `break` exits immediately. Bit masks use signed integer operands truncated from script floats. The result of `&`, `|`, `~`, `&=` and `|=` is stored as a float. Unary expressions follow the original precedence, which differs from C#.
* A local call returning a value is allowed inside expressions. Its body must return on every path and may use ordinary synchronous event handlers. A wait, thread, transition or yielding call in such a helper fails conversion. Conditional returns are tested against compiled output.
* Conditions preserve eager logical evaluation. An event can change values even if its boolean result is unnecessary. The emitter limits nesting and bounds work without a suspension. Recursion is rejected by default. An explicit `maxCallDepth` from 1 to 64 permits bounded nested calls, counting the entry as the first call. Suspensions preserve call depth. A recursive graph combined with a thread spawn is rejected because a new stack has its own budget. Static times are relative to each routine. A null time indicates dynamic control flow, a host wait or an unknown call duration.

## Limits

This is a checked subset for single-byte DoomScript files. Select routines from one namespace or object per profile. The reader indexes other functions without claiming to convert their bodies. It accepts simple numeric definitions, aliases, fully parenthesized numeric macro expressions, typed locals, `if`, `while`, `do` loops, `for` loops, ordinary calls, threads and the explicit bindings above. The `continue` target in a post-test loop is the start of its body, following the original compiler. Supply the actual inherited fields and constants from the selected game's version. The converter does not expand includes, preprocessor conditionals, arbitrary macros, class inheritance, virtual dispatch or computed global initializers. Value helpers that suspend, dynamic state names and cross-file calls need further support or explicit game bindings. It does not simulate an entire VM. The game owns entity lifetimes, native event effects, resource mapping and any runtime warnings. Keep strings within the original buffer limits. Do not use the output as a sandbox for untrusted code.

Use the public C# API `helengine.demake.doomscript.DoomScriptCompiler` for `Inspect`, `ParseProfile` and `Compile`. Use `EventContracts.Compare` for an event header and `DoomScriptVerification.VerifySet` for a set of in-memory inputs. The converter targets .NET 9 and uses C# 13 partial properties for shared scalar storage. The tests compile only synthetic fixtures in memory using the compiler bundled with the SDK. Keep source game scripts, source-derived C#, packages, profiles containing game data and reports private.
