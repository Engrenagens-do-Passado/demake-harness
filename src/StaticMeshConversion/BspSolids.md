# GoldSrc brush collision at spawn

The offline BSP 30 converter stores a contact flag for each surface in
`gameplay.htext` under `geometry.surfaces[].solid`. A visible surface can be
passable. Material opacity, additive rendering, interaction volumes and the
ordered entity fields keep their existing meaning. Keep a non-solid brush
independent when preparing a selection, since merging into the world loses
its owner. Liquid detection and subsequent changes to an entity's state
belong to the caller.

## Evidence

The local Steam 70 Linux x86 library `valve/dlls/hl.so` had SHA-256
`4FD7DF215B46B12D68D532691C59F75446388CDD0AAD44380A4B807E45165191`.
Addresses below are ELF virtual addresses in this revision. In
`gEntvarsDescription`, entries 0x19ef30, 0x19ef50 and 0x19f140 identify
`solid` at +0x10c, `skin` at +0x110 and `spawnflags` at +0x1a0. Absent
integer fields default to zero. The classification below concerns initial
collision only.

| Binding | Decision in the native class |
| --- | --- |
| `func_rotating` assigns vtable address 0x14b2a8 at 0x76a9a | `CFuncRotating::Spawn` at 0x74bf0 tests the 0x40 bit at 0x74c98. A set bit stores 0 at 0x74ca8. A clear bit stores 4 at 0x74dd2. |
| `func_door` and `func_water` assign 0x14ecf0 at 0x912aa and 0x9131a | `CBaseDoor::Spawn` at 0x8f890 reads skin at 0x8f8ae. Any nonzero value stores 0 at 0x8fa1a. With zero skin, bit 8 at 0x8f8c2 selects 0 when set and 4 otherwise. |
| `func_train` assigns 0x15fecc at 0xea84a | `CFuncTrain::Spawn` at 0xe71a0 uses bit 8 at 0xe7217 to select 0 or 4. The observed water train combines skin −3 with flag 8. Its collision decision comes from the flag. |
| `func_door_rotating` | `CRotDoor::Spawn` at 0x90830 uses bit 8 at 0x908ca. Its mask differs from that of a rotating fan. |

The `FirstHour` selection of 28 maps contained 2,255 selected brush
entities. Fifteen of the 55 rotating brushes had bit 0x40, including
`c1a1f` model 60 with flags 81. Model 61 with flags 17 stays solid. The
three water brushes used skin −1 or −3. All affected brushes were already
independent. This audit did not measure collision in a recorded game.
The Linux addresses have not been matched against the Windows DLL here.

## Collision without a render entity

An `AAATRIGGER` material alone cannot determine the owner's collision mode.
The same ELF revision stores 4 (`SOLID_BSP`) at `entvars.solid` in the
following spawn functions, even for brushes made entirely from this material.

| Class and function | Decision |
| --- | --- |
| `CFuncWall::Spawn` at 0x747b0 | Loads 4 at 0x747b1 and writes it at 0x747ec. |
| `CBaseButton::Spawn` at 0x79e30 | Loads 4 at 0x79ead and writes it at 0x79ec9. |
| `CBreakable::Spawn` at 0x9d800 | Loads 4 at 0x9d813 and writes it at 0x9d833. Bit 1 affects a different field at +0x16c. |
| `CBaseDoor::Spawn` at 0x8f890 | Uses the skin and flag checks above. The selected hidden door has zero skin and zero flags. |

`CBaseTrigger::InitTrigger` at 0x121ff0 writes 1 at 0x122020 for a touch
volume. The cooker excludes these volumes from the list of blocking meshes.

Run both `bsp-set` and `bsp-scenes` to regenerate the collision data.
The first pass triangulates the original signed edges of independent
hidden brushes. The intermediate manifest lists their model candidates.
The second pass checks the owner class and solidity, converts the eligible
models to local Y-up metres, and writes each as a separate HELE model.
Only the four verified owner classes above qualify. The world and merged
groups still skip tool faces. No material, texture, draw binding or scene
entity is allocated for these models.

Each optional `geometry.colliders` entry in `gameplay.htext` version 2 has
a `group`, a canonical `model` path and a `triangles` count. The character
runtime attaches it to the existing group, so rotations, translation,
collision toggles and restoration work independently of visible meshes.
Older version 2 packages without the field keep their prior behavior.

Across the eight affected maps of the local campaign profile, all 30
independent hidden solids were present in the converted metadata. The
19 buttons, eight breakables, two walls and one door contributed 360
triangles. The 720 local vertex records matched the original BSP edge
positions after axis and scale conversion. This verifies geometry and
packaging. Command replay is still needed to validate gameplay timing.

## Regression

Run the existing `bsp-scene-test` command in a fresh test directory with
`HelengineSceneCook=true`. The test converts synthetic brushes, reads back
the packaged flags, checks the solid world and verifies that all test
surfaces still have opacity 40 and ordinary alpha blending. The second
fixture mixes a textured world triangle with invisible solid and trigger
brushes. With `HelengineCharacterPhysics=true`, the test also raycasts on
both sides of the triangle's diagonal, toggles collision, restores the
group and reads a version 2 layout with the optional field removed.

## Rebuilding input bindings

With `HelengineSceneCook=true`, use the scene test CLI to compile an
updated input profile separately from the meshes and collision data.

```text
StaticMeshConversionTests bsp-controls <project>/input.json <fresh-directory>/input.hinput
```

This calls the same `WindowsLibrary.BuildActionMap` as the full scene
package. Create the parent directory first. The command validates the
bindings, creates a new file and reports its byte count. An existing
destination is rejected. The scene test compares the standalone bytes
to the action map in the synthetic package. When updating private content,
compare the previous bindings and keep the original packaging inputs.
