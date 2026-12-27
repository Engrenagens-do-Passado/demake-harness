# Inspecting a cooked 536/43 UE3 scene

This offline workflow converts static geometry from a supplied little-endian package into HELE assets and renders a camera survey with Helengine Core. It supports several streaming packages that already share one coordinate system. Keep packages, camera tracks, generated assets, captures and reports in private storage.

## Build and test

Use the workspace launcher and a dedicated scratch directory. Set `TEMP` and `TMP` to that directory and retain stderr and the process exit code. Build `StaticMeshConversionTests.csproj` in Release with the following MSBuild properties.

```text
-p:HelengineSceneCook=true
-p:HelengineCharacterPhysics=true
-p:HelengineFloat3=true
-p:HelengineRealStorageBits=32
-p:HelengineRealArithmeticBits=32
```

The executable without arguments checks synthetic geometry, material graphs and scene composition. The `Ue3Tests` executable takes a new absolute scratch directory and covers actor transforms, prefab inheritance, invalid references and material overrides.

## Convert and compose

The following examples show argument lists for `StaticMeshConversionTests.dll`. Replace placeholders with absolute local paths. Each new output directory must be unused. Inspect the package first and include only packages whose placements belong in the same world.

```text
ue3-model <primary.me1> list
ue3-model <primary.me1> scene <primary-output>
ue3-model <art.me1> scene <art-output>
ue3-model <background.me1> scene <background-output>
ue3-model combine <combined-output> <primary-output> <art-output> <background-output>
scene-footage <combined-output> <camera.json> <survey-output> 0.01
```

The `combine` operation requires at least two single-package scene folders. It verifies the source identities, revision, axes, material links, section order, asset paths, SHA-256 digests and placement counts before writing. A changed asset, duplicate source or conflicting material key fails the operation. Source filenames scope the native actor, component and mesh numbers. Repeated numbers in distinct packages are valid. The tool keeps the source matrices unchanged. It never discovers or loads additional packages.

A camera track in `source` space stores UE3 coordinates in XYZ order. For worlds with `yRight` enabled, the renderer maps them to XZY and applies the same scale to the instance transforms. The example uses 0.01 when one source unit denotes one centimetre. Each point specifies the number of seconds to the next point. The final point can have a zero duration.

```json
{
  "space": "source",
  "points": [
    { "position": [0, 0, 160], "target": [400, 0, 140], "seconds": 2 },
    { "position": [200, 0, 180], "target": [600, 0, 140], "seconds": 0 }
  ]
}
```

## Read the evidence

- `assets.json` records HELE identities, file digests and source exports. Models report the selected UV set and `uvConflict` when their active sections do not agree or the requested channel is unavailable. Conflicting meshes keep UV0 for inspection.
- `world.json` retains placements, the mesh sections, component overrides, skipped actors and a `diffuse` dictionary keyed by complete material paths. Component overrides take priority over the mesh binding. A zero entry inherits the mesh binding.
- `StaticMeshInstances.ReadActor` reads a level-owned `StaticMeshActor` with an empty 32-byte state prefix and its owned component. A single matching local prefab can supply missing fields. Explicit zero, false and null values take priority. Unsupported actor stacks, foreign components, bad references and degenerate matrices fail validation. Placement uses the component transform, actor pivot, draw scale, rotation and location in source units.
- `Ue3Diffuse536` follows the typed `DiffuseColor` expression to a local texture sample. It recognizes diffuse names ending in `_D`, `_DA` or `_Diffuse` and prefers an explicitly named `DiffuseMap` when a dirt overlay is also sampled. It follows default static switch values. Instance texture parameters and static permutations that could change the result remain unresolved.
- The inspection uses inline levels up to 512 pixels per dimension. A matching opacity sample can supply a single channel when the dimensions and UV transform agree. The capture approximates transparency with a cutout and uses the first branch for near-field texture tiling. Lighting, tints, reflections, additional layers and distance-dependent blending remain outside this preview. Unresolved slots use inspection colors.
- `scene-footage` loads the packaged HELE data, checks each asset identity and captures `scene.mp4` at 25 frames per second. The camera track is the only animation source. This workflow provides no proof of player control, collision, scripted events or gameplay.
