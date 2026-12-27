# Studio v10 to Helengine

The C# converter reads local little-endian IDST v10 models. It imports every visible body variant, the selectable blank variants, texture families, rigid skin weights, bind transforms and [animation clips](GoldClips.md). Rendering and deformation use Helengine runtime assets. Conversion does not start the source game.

## Commands

Build the [Windows conversion CLI](Windows.md) against the Helengine 64/64 tool profile. Set `$cli` to its absolute DLL path and `$work` to the active Sweet Storage lease. Use absolute paths for `$models`, `$selection` and the fresh package destination `$package`. Run these commands from the projects root.

~~~powershell
$env:TEMP = $env:TMP = $work
& .\Invoke-QuietTask.ps1 {
    dotnet $cli gold-studio-test "$work\studio-tests" 2> "$work\studio-tests.err"
    if ($LASTEXITCODE) { throw 'Studio regression failed' }
    dotnet $cli gold-studio-set $models $package $selection 2> "$work\studio-set.err"
    if ($LASTEXITCODE) { throw 'Inspect studio-set.json for rejected or missing files' }
    dotnet $cli gold-studio-check $package 2> "$work\studio-check.err"
    if ($LASTEXITCODE) { throw 'Studio runtime verification failed' }
}
~~~

The selection file is a UTF-8 JSON array of unique MDL filenames such as `["guard.mdl","crane.mdl"]`. Extension and filename matching are case insensitive. The converter accepts simple stems with ASCII letters, digits, underscores, hyphens and parentheses. All output asset IDs use canonical lowercase paths.

| Invocation | Scope |
| --- | --- |
| gold-studio file.mdl package | One model, all variants, all sequences and blends |
| gold-studio-mesh file.mdl package | Only the rigged geometry, textures and materials |
| gold-studio-set directory package selection.json [secondary-directory] | Selected models and their animations |
| gold-studio-set directory package --all | Every primary candidate in this directory, excluding companion records |
| gold-studio-check package | Verify the packaged set through Helengine without reading MDL files or JSON sidecars |
| gold-studio-test scratch | Exercise synthetic geometry, skins, external textures, package loading and invalid data |

A secondary directory is optional for an explicit selection. Only a missing primary model permits this lookup. Each model uses companions from its own directory, even when a partner file exists in the other directory. A rejected primary stays rejected. A complete set writes studio-set.htext and studio-set.json. An incomplete set writes an offline report and exits with an error. An I/O failure can leave partial files. Use a new output path on every run.

## Asset layout

Use `Core.ContentManager.Load<TextAsset>(id, RuntimeContentProcessorIds.TextAsset)` to read `studio-set.htext` and the `details.metadata` ID in each converted row. Each `studio/{name}/studio.htext` contains the same text as the corresponding `studio.json` conversion report. Distribution only needs the engine assets. The player can omit all JSON files and the original Studio directories.

| Asset | Consumer and contract |
| --- | --- |
| hmodel/*.hmodel | ModelAsset with model-space positions, normals, signed texture coordinates normalized by texture size, and named submesh ranges |
| hmodel/*.hskin | Helengine SkinBinding paired to the exact ModelAsset ID. One unit-weight influence for each expanded corner |
| hmat/*.hasset | ShaderMaterialAsset linked to one diffuse texture and the shared unlit shader. The scene package provides the compiled shader |
| htex/*.htex | TextureAsset containing RGBA32 pixels decoded from the embedded 256-entry RGB palette. Use ShaderRuntimeMaterialLoader.ResolveImportedTexturePackagePath to find the cooked texture |
| hanimclip/*.hanimclip | One HierarchyAnimationClipAsset per sequence and blend |

The `models` array records zero-based `bodyPartIndex` and `index`, plus the source selector `base`. For each part, choose `index = (body / base) % numberOfVariants` with integer division and a nonnegative body value. A blank selection has null model and skin IDs. Preserve it in the variant count. Each `materials` entry binds one submesh in order. Resolve another skin with `textures[families[family][skinRef]]`. Skin variants share normalized UVs and must use matching dimensions. Flat shading, chrome and fullbright flags remain metadata in the unlit pass. Masked textures treat palette index 255 as transparent. Unsupported blend modes are rejected.

Coordinates map from (x,y,z) to (x,z,−y) and use 0.0254 metres per input unit. Apply that conversion once to the actor placement in map coordinates. The converted model, bind transforms and animation keys already use this basis. Joint rotations compose in source order Rz Ry Rx before changing basis. The bind transform stored in HSKN is model space. Each vertex retains its bone-local position. Bone names become escaped path segments. An unnamed joint uses its index so independently authored empty names cannot collide. A small number of props contain zero normals, which remain in the asset and are counted in the skin record. Helengine decides how to deform these vectors.

## Verification and scope

The converter reopens each binary with its engine reader, compares the payload and reconstructs every bind vertex through SkinBinding. The package test checks asset IDs, hashes, texture and material associations, and all available frames through SkinnedModel. The fixture additionally exercises a runtime-only copy without JSON, corruption detection, UV seams, strip parity, fans, alternate skins, hidden body variants and untrusted table offsets.

The local reference build uses valve/cl_dlls/client.so, CStudioModelRenderer::StudioCalcBoneQuaterion (0x60c30), AngleQuaternion (0x5fbe0), StudioSetupBones (0x61c90), QuaternionMatrix (0x5ffc0) and ConcatTransforms (0x5faa0). The body selector follows valve/dlls/hl.so, CBaseAnimating::GetBodygroup (0x6a470) to GetBodygroup (0x6b7d0). These are static references. The original game was not run. This importer does not implement controllers at runtime, hitbox behavior, audio, rendering of chrome reflections, or legacy IDST v9.
