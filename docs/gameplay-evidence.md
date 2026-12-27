# Tracing a source decision through a Helengine replay

[Demake Harness](../README.md) · [Reference review](../src/ReferenceWindow/README.md) · [HelenUI profiles](../src/ReferenceWindow/HelenUI/README.md)

This guide follows the integration workspace. Some linked converters and replay tools are still local changes. Record the revisions used by the run, including any changes outside Git.

Start with one question that can be answered in both runs. For a door that opens too early, check **which condition first allowed the transition**. Record the package and revision, the function that decides, the input it received and the state immediately before and after the decision. A video can locate the moment. Establish the rule from the source.

## Follow the data

| Question | Where to look | Evidence to retain locally |
|---|---|---|
| Which revision is this? | [Package inspection](../README.md#identifying-a-variant) and [MenuCode](../src/MenuCode/README.md) | Build identity, content hash, byte order, package and licensee versions, exported object or symbol |
| Which function decides? | [Sequence connections](../README.md#follow-sequence-connections), [decompiler comparison](../src/MenuCode/README.md#decompiler-comparison) or [DoomScript](../src/DoomScript/README.md) | Call chain, class, function, offset or script event, defaults and per-instance overrides |
| What was converted? | [Static mesh conversion](../src/StaticMeshConversion/README.md), [Windows levels](../src/StaticMeshConversion/Windows.md), [BSP solids](../src/StaticMeshConversion/BspSolids.md), [GoldSrc models](../src/StaticMeshConversion/GoldStudio.md) and [Xenon maps](../src/XenonMaps/README.md) | Source object, coordinate basis, units, HELE resource ID, omitted data and conversion checks |
| What did the player do? | [Input recorder](../README.md#record-game-controls-on-windows), [video analysis](../src/ReferenceWindow/README.md) and [Controls](../src/HelenginePlay/Controls.cs) | Input provenance, capture clock, clip offset, mode, uncertainty and gaps |
| What ran? | [Desktop targets](../src/WindowsScene/HelengineDesktop.targets) or the [playback adapter](../src/HelenginePlay/HelenginePlay.props) | Actual consumer, build properties, runtime, loaded scene, script bindings and fixed frequency |
| Where did it diverge? | State trace, contact log, event order and the [local comparison view](../src/ReferenceWindow/Web/locadora.js) | Last matching tick, first differing tick, actor and support state, measured error and corresponding video times |

Keep each game in its own project. The importer reads a variant and converts data. The game interprets its objects, rules and bindings. General collision, scheduling, simulation and animation belong in Helengine or its shared plugins. When a missing capability is implemented in an adapter for investigation, describe its limits and keep that run classified as diagnostic.

## Distinguish the execution paths

* [HelengineDesktop.targets](../src/WindowsScene/HelengineDesktop.targets) references the Windows desktop, AI, character, skinning, spatial and event projects. It enables character physics and spatial rendering on the corresponding project references.
* [HelenginePlay.props](../src/HelenginePlay/HelenginePlay.props) imports shared playback sources into a consumer and links frame readback and video sources. Its `CheckPlayBuild` target checks both `HelengineSceneCook` and `HelengineCharacterPhysics`. The message also describes the numeric configuration. Inspect the importing project's conditions to see which branch was selected.
* [Desktop.targets](../src/WindowsScene/Desktop.targets) and [XenonRuntime/Windows.props](../src/XenonRuntime/Windows.props) are distinct entry points. A successful scene inspection establishes only what that executable actually ran.

An import establishes availability. Follow construction and update calls in the consumer to identify the clock owner and which systems are used. When native output is the target, identify the generated build and capture from that build before attributing results to it.

### Example boundary between world data and collision

[PlayWorld](../src/HelenginePlay/PlayWorld.cs) expects exactly one of `world.json` and `level.json` on its load path. For WindowsLibrary level surfaces, [TransformLevelMesh](../src/HelenginePlay/HelengineLevel.cs) converts source positions to `(x, z, -y) × scale` and normals to `(x, z, -y)`. [WorldCollision](../src/HelenginePlay/WorldCollision.cs) receives metres with Y up. Applying the transform a second time changes the collision geometry.

Preserve the component identity on `PlayTriangle`. The caller supplies the solid-surface predicate. Record accepted, rejected and degenerate triangle counts separately. Where the package supplies collision shapes, check the corresponding [body reader](../src/Unreal3/BodyGeometry.cs), [variant reader](../src/Unreal3/BodyGeometry887.cs) and [synthetic checks](../tests/Ue3Tests/BodyGeometryTests.cs). If the run used visible triangles as a proxy, record that choice and the affected contacts.

## Keep the clocks separate

For a clip without cuts, its local time is the longplay time minus the clip start. Use the presentation timestamp if available. With a constant rational frame rate, the start of frame `i` is `i × denominator / numerator` seconds. For an input tape, elapsed time from its first tick is `(tick − firstTick) / frequency`. A pause, load, cut or skipped introduction needs its own correspondence on the two timelines.

[Controls.Sample](../src/HelenginePlay/Controls.cs) reads the HelenUI guide, motion measurements and visible actions. It validates the guide and flow identities, frame counts and game identity. A measurement compares adjacent images. The sampler apportions motion over the time shared with a simulation tick and skips differences spanning a mode change.

Keep four kinds of evidence distinguishable in reports.

| Origin | What can be established |
|---|---|
| Physical recording | The recorded device state and timestamps, subject to focus and capture gaps |
| Resolved game command | The action delivered to the simulation at a tick, given the mapping and initial state |
| Video estimate | A visible action or motion hypothesis with a time interval and confidence |
| Test extension | A deliberately authored command or fixture used to exercise a condition |

An unknown interval stays unknown. A camera track has its own origin, orientation and scale. Check field of view, cuts, moving actors and depth before converting image motion to a turn. A reconstructed pose cannot identify a particular key press. Keep the estimate and the original recording separately identifiable.

## Report the first difference

For the door example, compare the trigger contact, the rule that accepted it, the scheduled tick, event delivery and the resulting door pose, in that order. If contact already differs, investigate the collider and transform before changing the event delay. If contact agrees, compare the gate conditions and the order of callbacks at that tick.

Record the time range actually observed, including the first unresolved difference. A repeatable replay demonstrates repeatability. A continuous fidelity claim additionally needs agreement with the reference over the stated range, covering control, contacts, events and relevant game state. Overlapping clips count once. Keep the private evidence beside the run and publish only source, documentation and synthetic checks.
