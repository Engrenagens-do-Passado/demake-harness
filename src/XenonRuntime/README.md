# Windows scene tests for Xbox 360 assets

The five application projects link the same C# sources through Windows.props.
Each has a game.json and a separate executable. This is a managed Windows
preview using Helengine Core, Direct3D 9, HELE v26 and 32-bit floats.

Build from the parent of demake-harness. Use a current Sweet Storage lease
for $work and the existing private extraction directory for $data.
The example assumes the local .NET 9 Windows SDK dependencies, including
SharpDX.Direct3D9 4.0.1, are already in the user's NuGet cache.

```powershell
$env:TEMP = $env:TMP = $env:TMPDIR = $work
$data = "$PWD\demake-harness\output\private\x360-20261226"
& .\Invoke-QuietTask.ps1 {
    dotnet build halo3\Halo3.csproj -c Release --artifacts-path "$work\sdk" -m:1 --disable-build-servers -p:UseSharedCompilation=false -p:HelengineFloat3Strict32=true "-p:NuGetPackageRoot=$HOME\.nuget\packages"
    if ($LASTEXITCODE) { throw "Build failed" }
    & "$work\sdk\bin\Halo3\release\Halo3.exe" --check $data "$work\first-frame.png"
    if ($LASTEXITCODE) { throw "Scene check failed" }
}
```

Omit the PNG path to skip the offscreen render target readback. The hidden
test measures GPU samples and checks camera reset or selection of individual
mesh streams. Interactive mode takes just the data directory.
The default lookup assumes a binary under each project's output/windows.

* Survey reads worlds/<source>/assets.json and world.json from the
  [BSP export](../XenonMaps/README.md). Instance matrices keep source units.
  The runtime rotates the Z-up frame into Y-up after applying each instance.
  The heading in game.json is in degrees. The optional start index selects a
  point from the sorted horizontal surface candidates. These points are
  heuristics and can include roofs and ceilings.
* ModelInspector selects individual package streams by disc and HELE ID in
  outros-jogos/recursos.tsv. Centering and neutral shading are display aids.
  No scene placement, asset assembly, gameplay state or behavior is inferred.
* Both loaders check each consumed HELE file against its recorded SHA-256
  and asset ID. No game executable, provider DLL or disc image is needed
  at runtime. The original executable logic is unavailable.
