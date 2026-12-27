# Studio v10 animation conversion

The C# Studio converter reads the supplied model and its sibling sequence groups. It writes one Helengine hierarchy clip per sequence and blend. The game selects when to play a clip. Bone evaluation, skinning and vertex upload are handled by Helengine.

## Conversion and verification

Use the existing [Windows conversion](Windows.md) CLI. Set `$model` to an absolute local MDL path, `$output` to a fresh absolute package root, `$work` to the active temporary storage lease and `$cli` to the conversion CLI. Keep all packages and reports outside Git.

~~~powershell
$env:TEMP = $env:TMP = $work
& .\Invoke-QuietTask.ps1 {
    dotnet $cli gold-clips-test "$work\clip-fixture" 2> "$work\clips.err"
    if ($LASTEXITCODE) { throw 'Studio clip fixtures failed' }
    dotnet $cli gold-studio $model $output 2> "$work\studio.err"
    if ($LASTEXITCODE) { throw 'Studio conversion failed' }
    $stem = [IO.Path]::GetFileNameWithoutExtension($model).ToLowerInvariant()
    dotnet $cli gold-clips-check "$output\studio\$stem\studio.json" 2> "$work\verify.err"
    if ($LASTEXITCODE) { throw 'Studio pose verification failed' }
}
~~~

The verifier opens every nonempty body variant with `SkinnedModel.Open`, checks clip hashes, samples each original frame through the Helengine hierarchy evaluator, checks joint transforms and deformed positions and normals, then seeks back to frame zero. A single exported frame is a valid constant pose. A stationary mesh can be correct for some sequences.

With the conversion tool built using `-p:HelengineSceneCook=true`, run `gold-skin-test <fresh-absolute-directory>` under the same launcher on Windows. This test initializes the actual DirectX 11 renderer without a window. It opens two independent synthetic meshes through `SkinnedMeshInstance` and checks the interpolated bounds, material references, buffer identity and disposal. The engine's `DirectX11SkinnedModelTests` separately checks the uploaded vertex bytes through a D3D11 WARP staging buffer.

The scene-enabled CLI can also check a real packaged actor without a game executable or a window. Put the exported Studio assets in the package that contains the scene's compiled `cooked/shaders/meshunlit.dx11.hasset`. Point `$package` at that root, with the runtime's numeric profile matching the conversion. The checker reads the metadata through the Helengine content manager, uses the default body variants, opens the actual unlit materials and samples each clip at the beginning, 37.5% and end. It compares every GPU position, normal and UV to an independently loaded CPU skin. A zero-duration pose is sampled once.

For a complete set, pass the root `studio-set.htext` to the same command. It checks every nonempty mesh variant, including mutually exclusive choices, and reuses one engine core across actors. Both modes verify clip hashes, reuse of repeated material slots and stable vertex and index buffers across poses. After each actor is disposed, the checker verifies that the GPU buffers and all its imported textures have been released, and that the drawable and entity counts have returned to their previous values. These tests check mesh data in GPU memory. They do not render a frame or exercise gameplay.

~~~powershell
& .\Invoke-QuietTask.ps1 {
    dotnet $cli gold-skin-check "$package\studio\$stem\studio.htext" 2> "$work\actor.err"
    if ($LASTEXITCODE) { throw 'Animated mesh verification failed' }
    # For a package containing a complete set
    dotnet $cli gold-skin-check "$package\studio-set.htext" 2> "$work\set.err"
    if ($LASTEXITCODE) { throw 'Animated set verification failed' }
}
~~~

## Runtime contract

Use the model's `studio.htext` metadata through the Helengine content manager. Its JSON structure matches the offline `studio.json` report. The `clips` object holds these records.

- `Groups` records the input filenames, authored names and SHA-256 hashes. Group zero is embedded in the main IDST file. External groups use IDSQ files. Their directory is always the supplied model's directory. A path stored inside a model cannot select another file.
- `Controllers` records the original controller ranges separately. The exported keys describe authored local poses before live controller input.
- `Clips` contains one entry per `Sequence` and `Blend`. Use that pair as the identifier. Sequence labels may repeat, and a blended sequence occupies multiple entries. The `BlendAxes` ranges are preserved for the caller.
- The existing `Activity` and `Weight` fields in `studio.htext` map to `ModelSequence.Activity` and `ActivityWeight`. The runtime's `TrySelectActivity(activity, random, out take)` considers blend zero once per sequence in ascending sequence order. Only the caller assigns meanings to group IDs. A package omitting both fields still supports label and sequence lookup and contributes no activity candidates.
- `Clips[i].Events` stores the sequence markers in source order, including coincident entries and client event codes. Every blend carries the same list. Read the markers of the active sequence once per playback, even when mixing several blends.
- `Asset.Id` is the canonical path of the packaged `.hanimclip`. Use `HierarchyAnimationClipReader.Deserialize` with the numeric policy in `Asset.StorageBits` and `Asset.ArithmeticBits`. The converter registers the engine serializer, writes the actual HELE binary, then reopens and compares every target path, timestamp and pose key using the engine reader.
- `LinearMovementMetres` uses the same world-space axis convention and scale as the skin. A locomotion controller can read the displacement and `Duration` to choose speed. The clip plays in place. Apply any external locomotion once. `Loop` records the original flag. The caller manages playback time and repeated cycles.

## Sequence events

The converter reads the event count and absolute table offset at bytes 48 and 52 of each 176-byte sequence descriptor. Even an animation sourced from an external IDSQ group stores its event table in the main IDST file. The supported v10 layout puts event and pivot records between the descriptors and the sequence group directory. The reader checks the table bounds, alignment, overlap and a budget of 65,536 markers per model before reading any event.

Each `GoldClips.SequenceEvent` exposes five fields in the model's HELE `studio.htext`. The separate `.hanimclip` keeps its existing hierarchy and pose data. Reconvert earlier libraries to populate the new metadata.

| Field | Meaning |
| --- | --- |
| `Frame` | Zero-based signed integer at record offset 0. Valid values run from 0 through `Frames - 1`, inclusive. |
| `Code` | Authored signed integer at offset 4. No server or client filtering is applied during import. |
| `Type` | Authored signed integer at offset 8. |
| `Options` | Latin-1 text from the 64-byte field at offset 12, up to the first zero byte. Spaces are retained. |
| `Seconds` | `Frame / (double)Fps` at the nominal playback rate. A static, zero-rate pose can only have events at zero. |

Entries can repeat or appear out of time order. When scheduling with the Helengine event timeline, enqueue each marker using its own time. Retain source order within a tick. Game logic owns event dispatch, loop boundaries, cancellation and any playback-rate adjustment.

In the local reference build, `valve/dlls/hl.so` calls `GetAnimationEvent` (0x6b180) from `CBaseAnimating::DispatchAnimEvents` (0x6a100). The server reads records at a stride of 76 bytes, skips codes above 4999 and returns the code and option pointer. `CBarney::HandleAnimEvent` (0x71050) delegates unhandled codes to `CTalkMonster::HandleAnimEvent` (0x115220), then `CBaseMonster::HandleAnimEvent` (0xc8af0). Its 1003 branch at 0xc8d10 calls `FireTargets` with the options string, use type 3 and value zero. Both supplied guard variants have two such `introchair` events in `sit1` at frames 50 and 102. At 20 fps these map to 2.5 and 5.1 seconds in a 12.5-second cycle.

The `gold-clips-test` fixture covers first and last frames, duplicates, non-monotonic records, a full 64-byte field, null termination, an external group, multiple blends and a zero-rate pose. It rejects out-of-range frames and corrupt table extents. The package checker validates marker times and agreement across blends after loading the HELE metadata.

## Animated actors

Use the engine plugin [AnimatedModel](../../../helengine.plugins/helengine.skinning.runtime/AnimatedModel.cs) to combine visible body parts with a common pose. Pass each canonical model stem without an extension to Add along with its ordered material paths. Pass the manifest's SHA-256 when posing the actor. The hierarchy payload stores the tracks and their paths. Its file identity comes from the package manifest.

~~~csharp
using var actor = new AnimatedModel(core);
actor.Add(modelStem, materialPaths);
actor.Pose(clipPath, seconds, location, orientation, expectedSha256: digest);
~~~

For caller-supplied materials, [SkinnedMeshInstance](../../../helengine.plugins/helengine.skinning.runtime/SkinnedMeshInstance.cs) operates on one piece. It consumes the matching `.hmodel` and `.hskin`, creates one private runtime mesh and exposes the root entity for placement. Pass one existing runtime material per submesh. The instance borrows those materials, the renderer and each clip. Dispose the instance before releasing its materials or the core.

~~~csharp
using var actor = SkinnedMeshInstance.Open(core, content, modelStem, materials);
using var stream = content.OpenRead(clipPath);
using var clip = HierarchyAnimationClipReader.Deserialize(stream);
actor.Entity.LocalPosition = location;
actor.Pose(clip, seconds);
~~~

## Reference and limits

In the supplied Steam app 70 x86 `valve/dlls/hl.so`, `CBaseAnimating::LookupActivity(int)` at `0x69f80` calls `LookupActivity(void*, entvars_s*, int)` at `0x6ad20`. It compares the activity at byte 40 of each 176-byte descriptor and adds the weight at byte 44 to a running sum. Each match replaces the current choice if the sum is zero or an integer drawn from zero through sum minus one is below the new weight. The last match wins an all-zero group. No match yields `-1`, represented by `false` in the runtime. The runtime uses caller-provided randomness, so identical original random streams are not assumed. Negative weights are invalid.

The existing gameplay decompilation for Steam app 70 build 15961492 covers movement. For model decoding the local x86 `valve/cl_dlls/client.so` instructions and Studio records provide the following additional references. Addresses are virtual addresses before relocation.

- `CStudioModelRenderer::StudioSetupBones` at `0x61c90` dispatches `StudioGetAnim` at `0x605b0` and `StudioCalcRotations` at `0x61940`. The group number and animation offset select the data. The client addresses channels in blocks of six relative offsets per bone. Its sequence cases handle one, two and four blends.
- `StudioCalcBonePosition` at `0x60470` and `StudioCalcBoneQuaterion` at `0x60c30` decode signed samples using the bone's base value and scale. Each run stores a literal count and a total frame count. Frames beyond the literal count repeat the final literal. An absent channel uses the bone's base value.
- `AngleQuaternion` at `0x5fbe0` supplies the rotation convention. The converter shares the skeleton's XYZ-to-XZ−Y basis, ZYX rotation composition and 0.0254 metres per unit. Translation keys are local to the parent. Consecutive rotation keys use Helengine's spherical interpolation.
- `StudioEstimateFrame` at `0x60780` checks the number of frames before evaluating the frame span. Duration is `(frames − 1) / fps` for moving tracks and zero for a single pose. Zero fps is accepted only for one frame. The `StudioCalcRotations` branches at `0x61b25` clear flagged motion-bone axes. The linear term at `0x61bb9` has a zero factor in this revision.

External sequence groups are matched by the supplied stem and two-digit group number. Renamed releases may retain the original stem inside both the IDST and IDSQ headers. The reader checks both declarations and the suffix and records both names. It rejects malformed tables, mismatched bones, indirect or ambiguous companions and runs that borrow values from another channel. Empty joint names use the same indexed path segment as the skin importer.

These checks cover file decoding, pose evaluation and GPU resource updates. Runtime controller adjustments, blend selection, animation event dispatch and timing against original gameplay recordings require separate validation. No audio is imported by this converter.
