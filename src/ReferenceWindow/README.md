# Review the start of a local reference video

Use this offline .NET 9 utility to check the first 600 seconds of a private video. It uses the local FFmpeg and FFprobe executables for probing, stream copy and decoding. It never downloads footage. The start of a file and the start of a playable section can differ.

## Build and test

Choose a fresh private working directory (`$work`) outside source control. Use a leased path when Sweet Storage is available. Set `$ffmpeg` to the absolute directory containing `ffmpeg.exe` and `ffprobe.exe`. Run from the repository root.

~~~powershell
$env:TEMP = $env:TMP = $env:TMPDIR = $work
$env:DOTNET_PROCESSOR_COUNT = '1'
dotnet build src/ReferenceWindow/ReferenceWindow.csproj -c Release -m:1 --artifacts-path "$work/sdk" --disable-build-servers
$tool = "$work/sdk/bin/ReferenceWindow/release/ReferenceWindow.dll"
dotnet $tool --test "$work/synthetic" $ffmpeg
~~~

The tests generate short local fixtures with FFmpeg. They exercise audio and video, absent audio, truncated coverage, invalid source configuration, timestamp offsets, 600-second windows, frame boundaries and refusal to replace an existing output.

## Measure a reference

Prepare a private JSON file at `$work/selection.json`. Replace the example values with local absolute paths and an eleven-character source ID.

~~~json
{
  "input": "D:/private/reference.mp4",
  "ffmpegDirectory": "C:/private/ffmpeg/bin",
  "youTubeId": "example_001",
  "metadataOnly": false,
  "durationSeconds": 600,
  "timeoutSeconds": 7200
}
~~~

~~~powershell
dotnet $tool "$work/selection.json" "$work/review"
~~~

Use a fresh directory for each run. The optional fields `title` and `declaredDurationSeconds` describe the source as supplied by the caller. The program never checks the ID or title against an external service. Omitting `metadataOnly` selects the safer metadata-only pass. The full pass copies the initial audio and video streams to `initial-window.mkv` without re-encoding. Both modes save `receipt.json` with SHA-256 hashes, source and tool identities, process results, clocks, track information and gaps.

Exit code 0 indicates the measured checks passed. Code 1 indicates invalid input or a failed operation. Code 2 identifies gaps such as a metadata-only run, a short recording, or individual frames crossing the requested cut. A remux may include audio packets or reordered video frames across the boundary. Use the per-stream timestamps for a precise review. The recorded frame rate describes the video file. It cannot establish game speed or prove an uninterrupted playthrough.

Keep videos, reports, private configuration and build products outside Git.

## Optional local visual checks

A build with `HelenUiBin` uses the existing HelenUI clue evaluator and its offline llama.cpp provider. Choose a trusted local directory containing `RecognitionCli.dll` and `SixLabors.ImageSharp.dll`. Use a fresh working directory for each set of images, a private cache, and a new report directory. The process requests CPU inference with two worker threads. It passes a fixed prompt and image bytes over the provider's authenticated loopback connection. The tool reads video files only.

~~~powershell
dotnet build src/ReferenceWindow/ReferenceWindow.csproj -c Release -m:1 --disable-build-servers --artifacts-path "$work/vision-sdk" "-p:HelenUiBin=$helenUiBin"
$vision = "$work/vision-sdk/bin/ReferenceWindow/release/ReferenceWindow.dll"
dotnet $vision --vision-test "$work/vision-tests" $ffmpeg
dotnet $vision --vision "$work/vision.json" "$work/review/receipt.json" "$work/frames" "$work/cache" "$work/observations"
~~~

Set the following fields in your private `vision.json` using absolute local paths. Supply a compatible model and projector pair. The timestamps must be strictly increasing and inside the requested interval.

~~~json
{
  "ffmpegDirectory": "C:/private/ffmpeg/bin",
  "server": "C:/private/models/llama-server.exe",
  "model": "C:/private/models/model.gguf",
  "projector": "C:/private/models/mmproj.gguf",
  "seconds": [0.5, 7, 30, 60, 120, 240, 420, 599]
}
~~~

The command verifies the decoded window against the receipt, samples its first video stream and records the actual presentation timestamp of each selected image. Only the small working images go to the private frames directory. Cached observations are keyed by the image, model, projector, prompt, schema and software hashes. The JSON report preserves incomplete runs and marks the observations as hypotheses. Read the evidence before attaching a phase label. A single frame cannot prove input, motion, character identity, playability or a transition between two events.

## Recordings from an owner

For a video you recorded, set `sourceKind` to `user-recording`, omit `youTubeId` and set `metadataOnly` to false. The application never invents an online ID. This path is independent of third-party videos.

~~~powershell
dotnet $tool --pair-tests "$work/pair-fixtures" $ffmpeg
dotnet $tool --opening-tests "$work/opening-fixtures"
dotnet $tool --machines "$work/apps.json" "$work/machines.json"
dotnet $tool --pair "$work/pair.json" $ffmpeg "$work/alignment.json"
dotnet $tool --menu-study "$work/menu-selection.json" default $ffmpeg "$work/menu-study"
~~~

For `--machines`, supply an array of objects with `id` and `exe`. The standard .NET PE reader checks the machine and the optional header. It does not execute code. The report identifies each input by hash.

For `--pair`, supply one object with `game`, `receipt`, `video`, `csv`, `startFromName` (ISO timestamp with offset), `sourcePlan` and `seconds`. Use a completed recording from GameRecorder. Both the 114-column legacy input and the 139-column controller extension are checked. Boundaries must be neutral. Snapshot bins are kept separate from the intervals when input recording was active. File creation, filename, input stopwatch, encoded video, image samples and audio are distinct clocks. Both UTC estimates appear in the report. Correlation with a source movie locates its contents within the recording. It cannot calibrate an input clock.

The output contains structural statistics and coarse candidate menu actions. It omits raw input data. The image matcher uses grayscale timing samples and rejects repeated or flat imagery as conclusive evidence. The audio matcher requires three separated excerpts by default. Frame, sound and no-match findings stay separate. A missing match alone cannot prove that a movie was absent.

For `--menu-study`, supply an array with `project`, `title`, `receipt`, `report` (from `--pair`), `from` and `length` in whole seconds and `poster` relative to that interval. The interval must fall inside the same closed, active game session according to both clock estimates. The local viewer includes only the selected segments, event labels, relative times and clock uncertainty. Keep it private. Frame-sampled control states and visible responses do not establish a causal latency measurement. The HTML controls only switch and play local media. The evidence, selection and calculations are in C#.

## Short PlayStation video tests

Use a source plan with the fields `project`, `evidence`, `seconds` (1 to 30), `sourceRoot`, `sources` (array of leaf `file`, lowercase `sha256` and optional zero-based `audioIndex`), and `basis`. Select a track explicitly for multitrack material. Keep each game's plan with its local output. The supported categories are `configured-startup`, `opening-excerpt`, `splash-review` and `emulator-recording`. Never use an online walkthrough as an imported asset.

~~~powershell
dotnet $tool --opening "$work/plan.json" $ffmpeg $helvideo $psxavenc $python "$work/ps1"
dotnet $tool --history "$work/batch.json"
dotnet $tool --gallery "$work/films.json" default "$ffmpeg/ffmpeg.exe" "$work/films"
~~~

The existing Helengine Helvideo writer, verifier and decoder run under CPython. The command also invokes FFmpeg, FFprobe and psxavenc. The input is normalized to a declared movie list on a 30 Hz clock. Only source audio is used. Missing audio stays silent. The default presentation uses the existing 320 × 240, 30 Hz HVID contract with at most four sectors per frame and 22,050 Hz mono SPU audio. Do not count preview frames as executed game frames. For an existing emulator capture the tool extracts a new MP4 excerpt directly, without passing it through the game.

A history batch supplies `projects` with `projectId`, `disc`, `takeRoot`, `discRoot`, `videoRoot`, `destination`, `plan`, and an optional `exact` trim paired with `exactSha256`. Also supply `ffprobe`, an optional archived take via `screenRoot` and `screenDestination` (empty strings to skip), and the private archive settings. The history command preserves prior bytes, compares launcher and remote disc hashes, and checks session counters, elapsed time and audio. A silent splash review must have no audio track. The second stage's receipt references the immutable conversion and the separately measured emulator run. It retains the recorder's limits and never certifies a physical console.

For the gallery, each entry has `name`, `type`, `detail` and either `history` or an archived `archived` receipt with its original `recorded` UTC date. The generator copies verified MP4s, checks every copy and writes a self-contained offline directory.

The separate `--archive-recordings` command performs external writes. It requires the approved `host`, `ssh`, `linuxRoot`, `media` and `drive` fields of the private batch. Use it only for explicitly approved gameplay recordings. It checks all four copies by SHA-256, rejects a conflicting target, and never sends the source plan, a game disc, an input file or the owner's PC recording. Private evidence is distinct from any editorial publication.

## Compare clicks when the clocks disagree

Build with `HelenUiBin`. Point the following commands at a local `--menu-study` output and a fresh private directory. They use FFmpeg and FFprobe locally. No model server or network access is required.

~~~powershell
dotnet $tool --event-tests "$work/event-tests" $ffmpeg
dotnet $tool --event-review "$work/menus" $ffmpeg "$work/compare"
~~~

The review validates each MP4 against the private study receipt. It groups events whose two clock estimates span overlapping intervals, including events that just touch. For each group, it looks for decoded timestamps strictly between the adjacent groups and outside the group's own estimates. It prefers a frame 250 ms before the earlier edge and one 400 ms after the later edge, moving toward the middle of any shorter available gap. FFprobe's timestamps are checked against the frames returned by FFmpeg.

Open the generated index locally to review a pair or play its short excerpt. The JSON report includes each timestamp, digest and absolute difference between the two grayscale JPEG previews. The displayed percentage uses a threshold of 24 out of 255 to suppress small brightness variations. The figure measures differences in the previews. Animation, compression, movement and unrelated cuts can all contribute. It cannot identify the active widget or measure response latency. Use the original footage and package evidence for any claim about behavior. Exit status 2 indicates that no isolated frame was available for one or more sides. Status 1 indicates invalid evidence or a processing failure. The review folder contains personal footage. Keep it separate from gameplay archives, public repositories and broadcasts.
