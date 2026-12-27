# Static BSP scenes

Set the optional `Independent` field of a brush pose to true to preserve separate model batches for that brush. The surface's `brush` field then carries the original model number. Static batches use zero. Materials still share identical textures. Runtime movement and attachment rules belong to the caller.

The shared converter accepts little-endian BSP 30 or VBSP 20 (face section version 1). Use a local map in the game's maps folder. For Source, also retain the sibling hl2 data folder. Keep each revision and all converted files outside Git.

Build the CLI as described in [Windows conversion](Windows.md). Use the existing Sweet Storage lease and invoke it from the projects root. Set $map to an absolute path, $project to the project directory and $level to a fresh absolute output path.

~~~powershell
& .\Invoke-QuietTask.ps1 {
    dotnet $cli bsp-test "$work\bsp-fixtures" 2> "$work\bsp-tests.err"
    if ($LASTEXITCODE) { throw 'BSP regression failed' }
    dotnet $cli bsp-level $map $level "$project\brushes.json" 2> "$work\bsp.err"
    if ($LASTEXITCODE) { throw 'BSP conversion failed' }
}
~~~

The input array selects additional brush models by Model and world translation X, Y, Z in map units. Use [] to inspect the world alone. The caller decides which poses represent the initial state. Model zero is always included. Translation is applied after local texture projection. Negative surface edge indices reverse an edge. Each polygon must close before its triangles can be emitted. Displacement surfaces, sky and no-draw Source faces are outside this pass.

BSP 30 reads embedded or WAD3 indexed mip textures, using palette entry 255 for transparency on masked materials. VBSP reads the first high-resolution frame of supported VTF base textures through loose files, map archives or VPK. Patches and base-texture overrides are supported within a bounded include depth. Materials with identical decoded dimensions and pixels share a texture ID. Missing textures are listed with a null texture. The desktop host can hide these while keeping their collision geometry.

The HELE writer checks each model and texture by reading it back. Only a completed level.json identifies a finished conversion. It records the map digest, model poses, counts, material bindings and output hashes. Preserve external WAD and VPK revisions separately. The entities.json sidecar stores ordered pairs, including repeated output keys. No events are executed. The triangle proxy and brush volumes remain available separately from the BSP 30 hulls. The caller owns motion, rendering and entity simulation.

For the viewer, publish the game's Windows project using .NET 9, HelengineFloat3=true, HelengineRealStorageBits=32 and HelengineRealArithmeticBits=32. Keep build intermediates in the lease, copy the published runtime to private/app and the verified conversion to private/level. The runtime deserializes HELE using the converter's 64/64 storage profile. The portable character tests use HelengineCharacterPhysics=true and accept the project directories after --samples.

## BSP 30 collision hulls

[GoldCollisionHulls.cs](GoldCollisionHulls.cs) reads the three collision head nodes at offsets 40, 44 and 48 of each 64-byte model in lump 14. The head at 36 belongs to the render tree. Each 8-byte clipnode in lump 9 holds a 32-bit plane index into lump 1 and two signed 16-bit links. The reader follows all models, including brushes omitted from the render selection. It compacts reachable nodes in front-first order. A shared subtree retains a single index. A back edge on the active path, an out-of-range index or an invalid plane fails conversion.

The optional `collisionHulls` object in `gameplay.htext` is absent for VBSP and empty clipnode lumps. All arrays are flat. The intermediate export uses Helengine axes in map units. [Scene conversion](BspScene.cs) applies metres per map unit once, leaving normals, links and indices unchanged.

| Field | Meaning |
| --- | --- |
| `version` | 1 |
| `planes` | Four floats per node. The cooked equation is (nx, nz, −ny, −distance × scale) in model-local space. |
| `children` | For node i, use entry 2i when normal · point + d ≥ 0 and 2i + 1 otherwise. Nonnegative values including 0 are node indices. −2 is solid and −1 is free. Negative source contents other than solid, including liquids, map to free. |
| `roots` | Three entries per model in BSP order, starting with the world. For model m and hull h in 1–3 use 3m + h − 1. A root can itself be a terminal contents code. |
| `bounds` | Three six-float boxes in hull order, each [minX, minY, minZ, maxX, maxY, maxZ]. These reference extents are common to all models. |

The Steam 70 build 15961492 brush loader in `hw.dll` (`MOD_LoadBmodel`, 0x1023f861–0x1023fa59) sets the three Y-up half-extents to (16, 36, 16), (32, 32, 32) and (16, 18, 16) before scaling. `SV_HullPointContents` at 0x10236b00 selects the front child on equality and sign-extends the link. In `valve/dlls/hl.so`, `GetHullBounds` at 0x82670 checks its index without writing either vector. `PM_Init` at 0x1449e0 leaves those dimensions intact.

In the same build, `func_water` at 0x912e0 binds `CBaseDoor`. Its `Spawn` at 0x8f890 clears solidity for nonzero skin at 0x8fa18. Some non-solid water brushes have three identical head offsets at the next model's first collision node or the end of the table. The converter interprets this empty range as three free roots only for a submodel exclusively referenced by `func_water` with skin −3. Other invalid indices still fail, including any child pointing past the table.

Run `bsp-test` with `HelengineSceneCook=true` for the [synthetic hull checks](../../tests/StaticMeshConversionTests/GoldCollisionHullChecks.cs) and the final metric HELE round trip. The fixtures cover shared and unused nodes, a 32,768-node chain, submodels, water, malformed links, cycles, invalid planes and inputs without clipnodes.

## BSP 30 world visibility

[GoldVisibility.cs](GoldVisibility.cs) reads the world model in lump 14, using its first head node at byte 36 and its visible leaf count at byte 52. It follows signed 16-bit front and back links in lump 5, reads planes from lump 1 and takes each row offset from byte 4 of the corresponding leaf in lump 10. Other models may have their own nodes and leaves in those tables. Only nodes reachable from the world root enter the HELE tree.

The `visibility` object in `gameplay.htext` has five fields.

| Field | Meaning |
| --- | --- |
| `version` | 1 |
| `areaCount` | World leaf count excluding solid leaf 0. Physical leaf L maps to area L − 1. |
| `planes` | Four floats per node. The intermediate array stores (nx, nz, −ny, −distance). Scene conversion multiplies only the fourth component by metres per map unit. |
| `children` | Two integers per node starting at root 0. Use the first for normal · point + d > 0, otherwise the second. Positive values identify nodes, zero means solid and a negative value is the bitwise complement of the area. |
| `bits` | Base64 of the expanded bytes from lump 4. Each observer row occupies (areaCount + 7) / 8 bytes using integer division. Target j uses bit j % 8 in byte j / 8, least significant bit first. Rows retain their original direction. |

The field is null for VBSP, empty test partitions and world trees with no visibility lump and a −1 offset in every area. With visibility present, every world area needs a valid row. Each nonzero byte is literal. Zero introduces a positive count of zero bytes bounded by the remaining row width. The reader rejects invalid indices, malformed runs, repeated nodes, depths above 256, and missing or repeated non-solid world leaves.

Read-only inspection of the 22 local first-hour BSP files from c1a0 through c1a3d found 203 to 2,014 areas per world and a complete set of rows in each. These checks concern static partition data. They establish no gameplay rule for moving objects or line of sight. The synthetic `bsp-test` covers a nonzero world root, out-of-order leaves, a separate submodel, asymmetric rows and corrupt input. Build with `HelengineSceneCook=true` to include the final metric HELE round trip.

## Source props

The C# command reads the model and its matching vertex and index files from the local Source content library. Use `HelengineSceneCook=true`. The game root is the directory that contains the VPK index. Supply the model names relative to `models/` without extensions. Output is a new HELE overlay. The Portal converter in `portao/Converter.ps1` assembles the final content tree.

~~~powershell
& .\Invoke-QuietTask.ps1 {
    dotnet $cli source-prop-test "$work\prop-check" 1> "$work\prop-check.out" 2> "$work\prop-check.err"
    if ($LASTEXITCODE) { throw 'Source prop regression failed' }
    dotnet $cli source-props $gameRoot $newContentOverlay 0.0254 props/metal_box 1> "$work\props.out" 2> "$work\props.err"
    if ($LASTEXITCODE) { throw 'Source prop conversion failed' }
}
~~~

[SourceProps.cs](SourceProps.cs) checks the MDL revision (44, 46 or 48), VVD version 4 and DX90 VTX version 7, matching checksums and valid ranges before resolving vertex remaps. The supported subset uses one body part and model, the first skin, LOD zero and the reference pose. `prop-set.htext` records the source hashes, dimensions, vertex and triangle counts and material resolutions for each prop. These static models need explicit instance transforms in the scene. Animation, item behaviour and collision cannot be inferred from this conversion.

## Silent scene inspection

The [scene capture command](../../tests/StaticMeshConversionTests/SceneFootage.cs) loads converted content into Helengine Core. Build the test CLI with `HelengineSceneCook=true`, `HelengineCharacterPhysics=true` and `HelengineFloat3=true`. Keep `HelengineRealStorageBits` and `HelengineRealArithmeticBits` consistent with the converted project. The tested Windows packages use 64 for both. The selected console and Unreal packages use 32.

~~~powershell
& .\Invoke-QuietTask.ps1 {
    dotnet $cli scene-footage $sceneDirectory $cameraFile $newOutputDirectory $scale 1> "$work\scene.out" 2> "$work\scene.err"
    if ($LASTEXITCODE) { throw 'Scene inspection failed' }
}
~~~

The scene directory must contain exactly one of `level.json` or `world.json`. The camera JSON uses positions and targets with three finite components. Each duration is the time to move to the next point. A positive final duration holds the camera in place.

~~~json
{
  "space": "hele",
  "points": [
    { "position": [0, 1.6, 2], "target": [0, 1.6, 0], "seconds": 3 },
    { "position": [0, 1.6, 1], "target": [0, 1.6, 0], "seconds": 1 }
  ]
}
~~~

Use `hele` for Y-up coordinates in metres and `source` for coordinates in source units. The latter maps (x, y, z) to (x, z, −y) times the supplied scale, or (x, z, y) for a world with `YRight` enabled. Inspect the converted surfaces and material coverage in the 960 × 540 unlit output at 25 fps. Label it as scene inspection. A camera track only proves what was visible on its path.
