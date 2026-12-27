# Windows geometry and texture inspection

For GoldSrc BSP 30 and Source VBSP 20, see [Static BSP scenes](Bsp.md).

The existing conversion test executable has a private batch command. It reads a directory of unpacked assets and emits an offline library. Use a separate input and output for each game and revision. No game or installer is started. For the local build, set TEMP and TMP to a fresh Sweet Storage lease. From the projects root, set $work to its absolute path and $inputDir and $library to absolute paths. Use a new output directory.

~~~powershell
$env:TEMP = $env:TMP = $env:TMPDIR = $env:DOTNET_CLI_HOME = $work
$engine = (Resolve-Path 'doom3-harness\artifacts\native\tools').Path
$proj = 'demake-harness\tests\StaticMeshConversionTests\StaticMeshConversionTests.csproj'
$sdk = Join-Path $work 'sdk'
$cli = Join-Path $sdk 'bin\StaticMeshConversionTests\release\StaticMeshConversionTests.dll'
& .\Invoke-QuietTask.ps1 {
    dotnet build $proj -c Release --artifacts-path $sdk --disable-build-servers -m:1 "-p:EngineBinaryRoot=$engine" -p:NuGetAudit=false -p:UseSharedCompilation=false 2> "$work\build.err"
    if ($LASTEXITCODE) { throw 'Build failed' }
    dotnet $cli 2> "$work\test.err"
    if ($LASTEXITCODE) { throw 'Regression failed' }
    dotnet $cli windows-test "$work\synthetic" 2> "$work\synthetic.err"
    if ($LASTEXITCODE) { throw 'Fixture failed' }
    dotnet $cli windows $inputDir $library 2> "$work\convert.err"
    if ($LASTEXITCODE) { throw 'Conversion failed' }
}
~~~

Only direct children of the input directory are read. Keep unrelated archives elsewhere. A failed run may leave partial files. Only use libraries with a completed library.json manifest. It lists input SHA-256 hashes, source names, output IDs, exact serialized hashes, counts, and omissions. Filenames use opaque IDs to avoid interpreting archive entries as host paths. The converter uses the same EditorAssetBinarySerializer and PackagedAssetBinarySerializer as Doom3.Import. It compares RGBA pixels, dimensions, format, alpha precision, positions, normals, primary UVs, indices, and draw ranges after serialization. This proves payload preservation after decoding. It does not establish the original rendering convention.

* PC caches 7 and 609 require a matching bitmaps.map next to the level. The reader follows 32-byte tag entries, local or indexed bitmap records, and the model vertex and strip buffers. It emits one static geometry per geometry record. Alternate levels of detail and permutations may share a model. Texture support covers external 2D formats 10, 11, 14, 15 and 16.
* IWD readers use ZIP members. IWi 5 and 6 currently support the highest-resolution 2D mip of formats 1, 11, 12 and 13. TexturePixels supplies the original shared DXT decoding path. Version 20 xmodelsurfs support covers complete rigid records with 60-byte vertices and local triangle lists. Bone IDs are retained in slot labels. Bone transforms and skinned surfaces are outside this conversion.
* IWffu100 version 5 reads the compressed zone header, string references and asset type table. A conservative scan for single-root models uses a 220-byte header, inline pointers, 56-byte surface descriptors, 32-byte vertices and repeated rigid group counts. The scan is experimental. Its matches do not cover all models in the type table. Names include decompressed offsets. Normals use normalized centered bytes and UVs use two half-floats in storage order. Verify axis conventions, UV order, normals and LOD choice against the original before scene use.
* Geometry is in source coordinates. Surface slots identify records only. No final material graph, skin, skeleton, clip, BSP, sound, full scene, or renderer is generated. The batch records unsupported members independently of converted output.

## CoD2 model library

The separate rig command resolves version 20 XModel declarations across the base IWD set. It requires xmodel, xmodelsurfs and xmodelparts. It joins each LOD to the hierarchy of the first LOD, retains the material list for that specific model and writes a companion HSKN file alongside the HELE geometry. This library overlaps the raw surface pass. Do not add their mesh counts. Use the published Doom 3 tool directory with helengine.skinning.runtime.dll when building the tests. The generated model IDs use the hmodel subdirectory. Keep each pair together.

Use absolute paths. Set $base to the folder of base IWDs and $english to a separate folder containing localized_english_iw10.iwd. The commands below assume the previous batch has written its base texture library to $library/hele. All other output paths must be new. Run them after the build above.

~~~powershell
& .\Invoke-QuietTask.ps1 {
    dotnet $cli windows-rigs $base "$library/rigs" 2> "$work/rigs.err"
    if ($LASTEXITCODE) { throw 'Model conversion failed' }
    dotnet $cli windows $english "$library/english" 2> "$work/english.err"
    if ($LASTEXITCODE) { throw 'Locale conversion failed' }
    dotnet $cli windows-materials $library $base $english "$library/materials.json" 2> "$work/materials.err"
    if ($LASTEXITCODE) { throw 'Material link scan failed' }
}
~~~

The rig reader checks bone order, triangle indices, counts of additional influences, exact fixed-point weight sums and the serialized pose. It names an empty single root $unnamed_root. The library records maxSpread, the maximum separation in source units between a transformed primary point and an additional influence on that vertex. A nonzero separation is possible because each influence has its own point. Investigate outliers against the original animations before treating a rest pose as representative.

The material scan maps slots to named image channels. Locale entries take precedence. A missing image path retains the original key and decoder state. A bound channel is evidence of a reference only. Color space, packed channels, final shader behavior and animated appearance still need verification. Synthetic tests include a rotated child, weighted deformation and malformed weight, count and parent cases.

## Windows level scenes

Run the existing StaticMeshConversionTests tool with `windows-level <profile> <media-directory> <texture-library> <new-level-directory>`. Use absolute paths. Supply the matching output of `windows` as the texture library. Use the 64/64 HELE tool binaries. Keep all original inputs, level output and captures private. A completed level has a level.json with input hashes, material slots, texture links, model hashes and counts.

| Profile | Source | Interpretation |
| --- | --- | --- |
| evolved | bloodgulch.map v7 | Single scenario structure BSP and its lightmap material groups |
| custom | bloodgulch.map v609 | Separate cache and bitmap library with edition checks |
| cod2 | iw_03.iwd and iw_13.iwd | Carentan IBSP v4 lumps 0, 7, 8 and 9 plus colorMap channels |
| cod4 | mp_crash.ff | Digest-pinned IWffu100 v5 world, 44-byte vertices and 48-byte surfaces |

All four use real source positions and primary UVs. The Halo reader follows environment and transparent shader bitmap references. For Crash, the mapping from sequential material references to the ordered world material list is inferred for this specific zone. A non-null inferredFrom marks a secondary match using the same model material name when the world material uses a shared reference. All triangle references are checked against the surface bounds in Crash. The viewer skips unsupported sky and effect passes and unresolved Crash overlays. Surface totals in the manifest include skipped geometry.

The four sibling projects compile against the local engine in helworks/helengine/engine. Override HelEngineDir if needed. The shared C# desktop program uses Helengine Core, MeshComponent, CameraComponent and DirectX9Renderer3D. No editor scene import or native C++ code generation is involved yet. Build Release for .NET 9 Windows x64 with HelengineFloat3=true and HelengineRealStorageBits and HelengineRealArithmeticBits set to 32. The loader specifies the source 64/64 policy explicitly. Put the build output in private/app and the complete level in private/level under the corresponding game. Use the root quiet launcher and a leased artifacts path for builds and tests.

The `windows-test` fixtures include a synthetic textured IBSP triangle, a bad local index and a bad lump extent. Pass `<level-directory> --capture <new.png>` to a desktop build for a three-frame offscreen test. It samples the renderer's own target, verifies that moving forward and turning changes the samples, then resets and checks that they match the initial frame before returning success. Diagnostic poses use selected scenario or multiplayer start positions with approximate eye heights, orientation and unit conversion. These checks establish geometry loading and camera movement only. They do not measure gameplay parity.
