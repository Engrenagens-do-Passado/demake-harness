# HelenUI profiles for the first hour

Each recipe maps visible cues in one local `primeira-hora/<slug>/referencia.mp4`
to read-only HelenUI recognition variables or screens. Keep the private images
and video outside Git. A reference describes what is visible, without assuming
that a particular button was pressed.

## Authoring

Write one UTF-8 file named `<slug>.json` using the PcProfiles recipe format.

```json
{
  "slug": "example-game",
  "anchors": [
    {"id":"status-bar","name":"Moldura da barra de vida","kind":"hud","frame":120,"rect":[26,640,140,32],"threshold":0.94}
  ]
}
```

- Use local presentation frame indices starting at zero. Read `rate` and
  `frames` from the sibling `referencia.json`. A rate of 2997/100 is 29.97 Hz.
- Regions are [left, top, width, height] on **1280×720**. Double coordinates
  from 640×360. Choose integer multiples of two. Use at least 16×16 and
  avoid flat or almost black templates, watermarks and moving counters.
- Pick 10–24 distinctive cues throughout the hour. Prefer stable HUD elements,
  recurring hints, loading indicators, menus and identifiable equipment poses.
  A few scene landmarks are useful when no overlay is available. Inspect
  adjacent frames. Include only confirmed cues. Fewer are fine for sparse games.
- Use short Portuguese labels. IDs must be unique lowercase ASCII letters,
  digits and hyphens starting with a letter. Omit optional source and patchSha256.
  Thresholds are similarity scores in [0.5,1]. Start near 0.94 for stable
  features and 0.97 for landmarks. Every cue must also match a nearby frame.
- Use `screen` only for mutually exclusive screens, such as menus or loading.
  Use `hud` for persistent status indicators, `prompt` for contextual overlays,
  `subtitle` for captions, `pose` for equipment or gestures and `view` for
  distinctive locations. Keep separate meanings in separate cues.
- The profile builder validates source identity, extracts the image regions
  and runs HelenUI. Command inference and simulation remain separate.

## Build the reader and check the installation

Run the examples in PowerShell from the demake-harness root. Use the .NET 9
SDK on Windows with `ffmpeg` and `ffprobe` on PATH. Set `$helen` to the local
HelenUI checkout and `$recognitionBin` to the directory containing
`RecognitionCli.dll` and `SixLabors.ImageSharp.dll`. The build links sources
from `tools/pc-profiles` and enables OpenCvSharp with `LongplayMotion=true`.

For camera operations, set `$cameraBin` to a build of the HelenUI
`plugins/camera-track` project containing `CameraTrack.dll`. Omit the
`HelenCameraBin` line for a recognition-only build. The last check below
requires the camera build.

Set `$work` to a fresh, existing Sweet Storage lease for disposable files.
Set `$library` to the permanent first-hour directory and `$results` to a
new permanent directory outside version control. Use absolute paths. Keep
the two destinations separate so the build and frame cache can be discarded
after review.

~~~powershell
$env:TEMP = $env:TMP = $env:TMPDIR = $work
$launcher = (Resolve-Path '..\Invoke-QuietTask.ps1').Path
$recipes = (Resolve-Path 'src\ReferenceWindow\HelenUI').Path
$project = (Resolve-Path 'src\ReferenceWindow\ReferenceWindow.csproj').Path
$ffmpegDir = Split-Path -Parent (Get-Command ffmpeg.exe).Source

function Invoke-ReferenceStep {
    $stepArgs = $args
    & $launcher {
        dotnet @stepArgs 2>> "$work\reference.stderr.log"
        if ($LASTEXITCODE -ne 0) { throw "dotnet exited with $LASTEXITCODE" }
    }
}

$properties = @(
    '-p:LongplayMotion=true'
    "-p:HelenUiBin=$recognitionBin"
    "-p:HelenProfiles=$helen\tools\pc-profiles"
    "-p:HelenCameraBin=$cameraBin"
)
Invoke-ReferenceStep build $project -c Release -m:1 --disable-build-servers `
    --artifacts-path "$work\sdk" @properties
$tool = "$work\sdk\bin\ReferenceWindow\release\ReferenceWindow.dll"
Invoke-ReferenceStep $tool --vision-test "$work\vision-test" $ffmpegDir
Invoke-ReferenceStep $tool --helen-hour check-geometry
~~~

[VisionTests](../VisionTests.cs) creates a short synthetic video and checks
receipts, frame timestamps and invalid findings. Look for
`WINDOW_VISION_TESTS PASS`. `check-geometry` prints
`HELEN_GEOMETRY_OK` after the synthetic checks in
[HelenHour.Camera.cs](../HelenHour.Camera.cs) and
[HelenHour.Relative.cs](../HelenHour.Relative.cs). These cover similarity
fits, held-out errors, fragment rejection, angular motion, depth ordering
and optical flow with a moving foreground. They require no camera capture,
model weights or COLMAP reconstruction.

## Verify sources and compile profiles

Each `$library\<slug>` folder supplies `referencia.mp4`, `referencia.json` and
`ficha.json`. Both JSON files must identify the same `game`. The receipt also
supplies `sha256`, `size`, `width`, `height`, `frames`, `rate`, `seconds` and
`audioStreams`. [Source inspection](../HelenHour.cs) checks a silent,
16:9 hour against the file digest, byte count and FFprobe metadata. The file
must contain one video stream and may carry chapter data. Both reported
rates must match the receipt. Supported rates are `30`, `60`, `30/1`,
`60/1`, `2997/100` and `30000/1001`. Keep the exact fraction.

Use the same slug in the directory, recipe filename and `slug` field.
The reader accepts 1–256 anchors, each from the local `pc` source. The
16×16 recommendation above allows a margin over the 8×8 validation minimum.

For a batch, pass the same list of slugs after both commands. Omitting
the list selects every JSON recipe in that directory. Build multiple
titles together to check for cross-title matches.

~~~powershell
$slug = 'example-game'
$hour = Join-Path $library $slug
$cache = "$work\stills"
$profiles = "$results\profiles"
$scans = "$results\scans"
Invoke-ReferenceStep $tool --helen-hour samples $recipes $library $cache $slug
Invoke-ReferenceStep $tool --helen-hour build $recipes $cache $profiles $slug
~~~

`samples` reads the local `pc` source in presentation order. It caches
1280×720 grayscale PGM files for each selected frame and its available
neighbors within two frames under `<cache>/<slug>/<sha256>/`. The cache
also holds `<slug>/source.json`. Rerun `samples` when an anchor moves. Use
a fresh cache for a different source and a fresh destination for changed
outputs. The profile writer can reuse byte-identical files and rejects
conflicting ones.

[Profile compilation](../HelenHour.Recognition.cs) raises thresholds as
needed to separate a cue from solid colors, other titles' anchor frames
and, for screens, other screen examples. Each patch needs a grayscale
standard deviation of at least 4, its own match and a match on the previous
or next frame. The reader checks all 256 uniform intensities and tests
held-out neighbors from other titles in the batch. A single-title build
has no cross-title evidence. Inspect `WEAK` and `CHECK` diagnostics on
failure and wait for `HELEN_OK` before using an export.

- `<profiles>/locadora-<slug>.json` defines HelenUI screens and boolean
  variables. Its PNG references are under `assets/locadora-<slug>/`.
- `<profiles>/evidence/<slug>/` holds `source.json`, the tuned `recipe.json`,
  `validation.json` and `locadora-<slug>.helenui.zip`. The Designer archive
  contains `project.json` and only the referenced images. Keep the complete
  output tree for scanning and masking.

## Scan a timeline and mask a shot

Use zero-based presentation frames throughout. Every interval includes
`first` and excludes `end`. The numbers here illustrate a 300-frame shot.
Choose a continuous shot from the source before using it for reconstruction.

~~~powershell
$first = 1200
$end = 1500
$width = 640
$mask = "$work\shot-mask.png"
Invoke-ReferenceStep $tool --helen-hour scan $profiles $library $scans $slug 0 0 1
Invoke-ReferenceStep $tool --helen-hour mask $profiles $scans $slug $first $end $width $mask
~~~

[Scan](../HelenHour.Scan.cs) takes `first end stride` after the slug.
Only `scan` interprets `end=0` as the final frame count. A stride of 1–60
selects every nth frame starting at `first`. `<scans>/<slug>/helenui.json`
stores source and profile identities, sample counts and contiguous
`runs` of sorted signal IDs. Consecutive samples with the same IDs share
a run ending at the first change or the requested end. With a stride
above one, gaps between samples remain
unobserved. `ambiguous` counts samples with multiple candidate screens.
A missing signal gives no evidence of an input.

`mask` requires a matching, continuous stride-one scan covering the shot.
Use a width from 320 through 3840 divisible by 16. The 16:9 PNG keeps
usable pixels white. It excludes the outer margins and the union of
observed HUD and prompt regions, with 8 pixels of padding at the recipe
resolution. Subtitle exclusions span the full width. For the first-person
titles listed in `MaskImage`, the reader also removes detected pose regions
and a small central square. It rejects a mask with less than 20% usable
area. Check the mask visually for moving objects outside those regions.

## Generate synchronized depth in HelenUI

[Export-HelenDepth.ps1](Export-HelenDepth.ps1) reads the scan at
`<hour>/helenui/helenui.json`. Stage the full-rate report there once.
If a report already exists, verify it matches the scan before continuing.
Set `$python` to a Python executable with NumPy, Transformers and CUDA
PyTorch. Set `$weights` to a local Depth Anything V2 Large model directory
containing `model.safetensors`. HelenUI's `tools/gears-of-war-pc/render_depth.py`
runs offline with CUDA decoding and H.264 NVENC support in FFmpeg.

~~~powershell
$depthDir = "$hour\helenui"
New-Item -ItemType Directory -Force -Path $depthDir | Out-Null
$scan = "$scans\$slug\helenui.json"
$report = "$depthDir\helenui.json"
if (!(Test-Path -LiteralPath $report)) { [IO.File]::Copy($scan, $report, $false) }
if ((Get-FileHash $scan).Hash -ne (Get-FileHash $report).Hash) { throw 'Scan mismatch' }
& "$recipes\Export-HelenDepth.ps1" -Library $library -Games @($slug) `
    -Work $work -HelenUI $helen -Python $python -Weights $weights
~~~

The exporter requires silent H.264 starting at timestamp zero, with exact
duration and rate `60/1`, `30/1` or `2997/100`. The profile reader also
accepts `30000/1001`, which the exporter rejects. Preserve the original
rate. The renderer writes one grayscale image per frame at a temporary
60 Hz. The exporter retimes timestamps and AVC timing metadata for lower
rates without dropping or duplicating frames. It checks the resulting
640×360 video-only `profundidade.mp4` and writes `profundidade.json` with
the clock and SHA-256 hashes of the source, video, renderer and weights.
A rerun verifies the existing pair. Conflicts and missing receipts fail.

Brightness represents relative inverse depth. The renderer normalizes the
1st and 99th percentiles separately for each frame. Nearer surfaces appear
brighter and flat inputs are black. Gray values have no metric scale and
cannot be compared directly across frames.

## Reconstruct a shot

Cut the same `[first,end)` range from both videos, resetting timestamps to
zero. Keep one 16:9 stream, the original rate and all `end - first` frames
in each file. CameraTrack samples the RGB clip internally. Keep the depth
clip at full rate even with `--step 6`.

~~~powershell
$media = @{
    rgb = "$hour\referencia.mp4"
    depth = "$depthDir\profundidade.mp4"
}
foreach ($name in $media.Keys) {
    & ffmpeg -nostdin -v error -n -i ($media[$name]) -map 0:v:0 -an -sn -dn `
        -map_metadata -1 -map_chapters -1 `
        -vf "trim=start_frame=$($first):end_frame=$end,setpts=PTS-STARTPTS" `
        -fps_mode passthrough -c:v libx264 -crf 16 -pix_fmt yuv420p "$work\$name.mp4"
    if ($LASTEXITCODE -ne 0) { throw "Could not cut $name" }
}
$focal = '320'
$staged = "$work\shot.json"
Invoke-ReferenceStep "$cameraBin\CameraTrack.dll" track "$work\rgb.mp4" $staged `
    --width $width --step 6 --mask $mask --focal $focal

$track = "$results\shot.json"
$bundle = "$results\shot.colmap"
New-Item -ItemType Directory -Path $bundle -ErrorAction Stop | Out-Null
Copy-Item -LiteralPath "$work\shot.colmap\text" -Destination $bundle -Recurse -ErrorAction Stop
[IO.File]::Copy($staged, $track, $false)
~~~

Put COLMAP on PATH or pass `--colmap <path>`. Replace the illustrative
`320` with the calibrated focal length in pixels at `$width`, using a
decimal point. `--focal` fixes the lens with a centered principal point and
zero distortion. Omit it to estimate intrinsics. Both checks below still
need an independent nominal focal length at that width.

Use a fresh output basename for each reconstruction. CameraTrack can clear
its own work folder on a rerun. Keep the `helenui.camera-track.v1` document
`shot.json` and its `shot.colmap/text/<component>/` exports together. The
[depth check](../HelenHour.Depth.cs) needs `cameras.txt`, `images.txt` and
`points3D.txt` to match components by camera and registered views. JSON
model IDs can differ from directory names.

## Choose the coordinate system

Both commands take the shot's first frame in the **full reference** as
the offset. A local registration at frame `i` becomes `first + i`. Read
`components[].status` and `poses` even after a successful command. A valid
report may contain no accepted poses. Each pose identifies its `model`
and global `frame`, camera center `x,y,z` and angles in degrees. Yaw turns
from +X toward +Y and pitch increases upward.

Components need at least 10 supported poses, 100 points, a `SIMPLE_RADIAL`
camera within 10% of nominal focal length, absolute radial coefficient at
most 0.12 and mean reprojection error at most 2 pixels. Isolated matches
are removed. For each pose, `depthRho` measures Spearman correlation of
brightness with negative camera-space Z across at least 12 valid points.
Missing or constant samples give no rank. Ignore poses with zero `weight`.

### Relative motion without world landmarks

[Relative](../HelenHour.Relative.cs) reads `movimento.json` and `movimento.csv`
from `$hour`. It checks the source and CSV hashes, frame count, rate and
row timing. If missing, generate these files from the full reference and
its reviewed `entradas-visiveis.json`. Use a new summary directory and copy
the pair into `$hour` only after verifying the source. The summary requires
an exact 3600-second clock. The zeros request all frames and automatic
flow lens estimation respectively.

~~~powershell
Invoke-ReferenceStep $tool --track-video "$hour\referencia.mp4" "$work\tracks" 0
Invoke-ReferenceStep $tool --camera-flow "$work\tracks" "$work\flow" 0
Invoke-ReferenceStep $tool --summarize-motion "$work\flow" $hour "$work\motion"
~~~

With the verified pair in place, pass the individual title directory.

~~~powershell
Invoke-ReferenceStep $tool --helen-hour relative $track "$work\depth.mp4" `
    $hour $first $focal "$results\relative.json"
~~~

### Check rotation against the full hour of depth

[Export-HelenGuide.ps1](Export-HelenGuide.ps1) combines the complete
HelenUI cue timeline, raw image feature tracks and full-rate depth. The
command below reuses the binary tracks under `$work\medidas-<slug>\`.
Omit `-TrackRoot` to regenerate tracks in a fresh directory inside the
lease. Both paths verify the original video, clock, scan and profile.
Use the private compiled profiles directory including its evidence folder.

~~~powershell
& "$recipes\Export-HelenGuide.ps1" -Library $library -Games @($slug) `
    -Work $work -Profiles $profiles -Reader $tool -TrackRoot $work
Invoke-ReferenceStep $tool --helen-hour relative $track "$work\depth.mp4" `
    $hour $first $focal "$results\guided.json" --guide "$hour\helenui"
~~~

For manual inspection the underlying command takes a focal length in pixels
at width 640, independent of the feature resolution or COLMAP output width.

~~~powershell
Invoke-ReferenceStep $tool --helen-hour guide $profiles $hour "$work\tracks" `
    320 "$work\suggestions"
~~~

Replace 320 with the title's measured prior. For the script, override priors
with `-Focal640 @{ 'example-game'=320 }`. An optional private
`helenui/lente.json` defines higher priority half-open intervals in
`windows` or `running`, each with `first`, `end` and `focal`. It must identify
the same `game`, `sourceSha256`, `width` 640 and `height` 360. Lens changes,
scene exclusions and missing evidence break the motion measurement over
that pair. The initial frame has no previous frame to compare against.

The script verifies and installs `guia.csv` and `guia.json` under
`<hour>/helenui`. Reruns compare both files before copying anything. Keep
the CSV and receipt together. Each CSV row contains the change **into**
that frame, measured in degrees, with separate confidence for rotation
and relative translation. Translation is a direction in camera space.
It has no speed or scale. Screen motion may come from a vehicle, a scripted
camera or a moving subject. A weak fit cannot establish absence of input.

For a guided check, the reader validates depth and angle evidence by hash,
integrates angular samples only over fully supported intervals, and tests
the COLMAP rotations against them. Keep the original report for comparison.
Inspect every component. Do not join independent coordinate frames or
promote a component rejected for inconsistent geometry.

### Interpret the relative result

`helenui-relative-v1` accepts components with status `relative`. The check
compares rotation with integrated optical flow over consecutive sampling
steps. Every intermediate flow row needs both angles and support of at
least 0.38. At least eight intervals and 20% of possible pairs must qualify.
Median and 90th-percentile angular errors must stay within 1° and 2°.
At least eight poses and half the component must have a valid depth rank
with median at least 0.5. At least ten poses with `depthRho` ≥ 0.25 and a
nonzero baseline must remain.

Each component starts at its first retained camera center. The initial view
defines +X forward, +Y left and +Z up. The farthest retained center from
that origin is one unit away. Use `(model, frame)` as the key. Components
can overlap in time and each has its own origin, orientation and scale.

### Absolute alignment to independent landmarks

[Align](../HelenHour.Camera.cs) takes a separate CSV of measured camera
poses. Set `$marks` to its path. Use the exact header
`frame,x,y,z,yaw,pitch,weight`, unique nonnegative full-reference frame
indices, camera centers in a consistent world coordinate system with +Z
up, pitch in [−90,90] and weights in [0,1]. Use finite decimal numbers
with a point. Weights below 0.45 exclude a landmark from the fit.

~~~powershell
Invoke-ReferenceStep $tool --helen-hour align $track "$work\depth.mp4" `
    $marks $first $focal "$results\aligned.json"
~~~

`helenui-alignment-v1` requires eight or more overlapping landmarks and
enough translation to fit a positive scale. The fit holds out matches
0, 3, 6 and so on in frame order. Median and 90th-percentile errors must
stay within 6 and 12 landmark units for position and 1° and 2° for angles.
Refitting with all matches may change scale by at most 5%. Only components
with status `accepted` contribute poses. Overlaps resolve to the highest
weight and then the largest depth sample count. Absolute coordinates
inherit their origin, axes and units entirely from the landmarks.
