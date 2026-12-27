# XenonMaps

XenonMaps reads private Xbox 360 Halo cache files without starting the game.
The optional adapter targets Windows x64 and .NET 10. It reads big-endian
retail Halo 3, ODST and Reach cache variants recognized by the provider.
Local testing covered Halo 3, ODST and Reach. The adapter stays outside the main solution
so the other harness tools can build without this dependency.

## Build

Use a trusted local [Reclaimer release](https://github.com/Gravemind2401/Reclaimer/releases/tag/v2.1.1650).
The [upstream project](https://github.com/Gravemind2401/Reclaimer) is GPL-3.0.
Keep the libraries private and review the license before distributing a
combined program. This repository contains no Reclaimer binaries or source.
Pass the directory containing the two 2.1.1651 assemblies in `$reader`.

| File | Tested SHA-256 |
| --- | --- |
| Reclaimer.Blam.dll | `553adaa18e1e2bccaeb97925b9ce9472a3a19f225e0fa2411c53f3ded5a121d8` |
| Reclaimer.Core.dll | `852fb82ce9d8acdef0f658f37509375017932db7579aac6e1f231f18915079d2` |

From the harness root, set `$work` to your private Sweet Storage reservation
and `$map` to a local map. Keep the companion maps from the same disc beside
it. For example, a multiplayer map can reference resources in `shared.map`.
Use a fresh output directory for every command.

```powershell
$env:TEMP = $env:TMP = $env:TMPDIR = $work
$tool = "$work\sdk\bin\XenonMaps\release\XenonMaps.dll"
& ..\Invoke-QuietTask.ps1 {
    dotnet build src\XenonMaps\XenonMaps.csproj -c Release -m:1 --disable-build-servers --artifacts-path "$work\sdk" "-p:ReclaimerRoot=$reader"
    if ($LASTEXITCODE) { throw "Build failed" }
    dotnet $tool --test
    if ($LASTEXITCODE) { throw "Synthetic tests failed" }
    dotnet $tool plan $map "$work\plan"
    if ($LASTEXITCODE) { throw "Map index failed" }
}
```

`index` writes only `tags.json` with all tag names, IDs, classes, build and
map hash. `plan` also writes `selection.json` with the map SHA-256 and two
arrays of unique numeric IDs, `textures` for bitm and `models` for mode.
Narrow these arrays before a trial run. One may be empty. The full plan can
generate hundreds of megabytes. The reader checks the hash before using
the IDs. Keep separate output folders for different maps because tag IDs
are local to the map.

```powershell
& ..\Invoke-QuietTask.ps1 {
    dotnet $tool batch $map "$work\decoded" "$work\plan\selection.json"
    if ($LASTEXITCODE -eq 2) { throw "Partial batch. Inspect source.json" }
    if ($LASTEXITCODE) { throw "Batch failed" }
}
```

## Inspect the result

- `source.json` records the build, available companion hashes, reader version,
  requested IDs, successes and failures by tag. Companion presence does not
  establish which files a resource used. A batch returns 2 if any requested
  tag failed, 1 on a fatal error and 0 on full success.
- When at least one tag succeeds, pass `assets.json` and its adjacent RGBA
  files to `engrenagens/tools/XenonAssets` for HELE conversion. Keep all
  reports, original files and decoded content outside Git.
- Each bitmap exports the top mip of each submap, up to 4096² pixels per
  2D surface. The reader requires BGRA8 or BGRX8 after decompression and
  converts to RGBA8 with opaque alpha for the X channel. The receipt gives
  a submap number and pixel hash per surface. Cube, volume and array textures
  are excluded. Failure of one submap excludes the entire tag from the
  manifest. Use only the files listed in the manifest.
- Each render model exports its meshes separately in source coordinates.
  The adapter expands positions and UV0 with the provider's bounds, retains
  normals when available and converts segment triangles to contiguous
  submesh ranges. Unnamed material slots receive a numbered placeholder.
  Meshes require positions, UV0 and complete indexed triangles. An invalid
  mesh rejects its entire tag. The counts include all decoded mesh variants.
  They are independent of placement, visibility and level of detail.
- Material slot names alone do not establish texture bindings. The batch
  command does not reconstruct shaders, rigging, animations, collisions,
  world BSPs, sound or scene hierarchies. Other tags remain in the index.
- For rejected Halo 3 tags, the reader also tries to record resource IDs
  and segment/fixup fields from the map's zone table. A negative segment
  index with zero fixup size means this reference provides no resource
  segment for decoding. No replacement data is inferred from other tags.

The synthetic checks exercise selection hashes, duplicate IDs, BGRA, BGRX,
Y8 and A8 channel conversion, bounds expansion, submesh ranges, optional
normals and out-of-range triangle rejection.

## Structure BSPs

Run `dotnet $tool world $map $newFolder` with the same companion files as
above. The exporter reads each sbsp tag, stores unique meshes in assets.json,
and records the source hash, BSP tags, region permutations, row-major instance
transforms, shader IDs, first diffuse bitmap mapping and tiling in world.json.
It uses submap zero. Binding keys are the section name and submesh ordinal.
The synthetic tests distinguish a normal map from a diffuse bitmap and check
UV scaling metadata and the translation row.

Exit 2 indicates partial coverage. Inspect world.json errors before using
the output. A failed section may affect multiple placements. A segment
without a diffuse mapping remains in the scene. Use XenonAssets on the
intermediate assets.json, then place world.json next to the HELE manifest.
The original scenario scripts, lightmaps, collision BSP, sky and actor
placements are outside this export.
