# Review the start of a local reference video

Use this offline .NET 9 utility to check the first 600 seconds of a private video. It uses the local FFmpeg and FFprobe executables for probing, stream copy and decoding. It never downloads footage. The start of a file and the start of a playable section can differ.

## Verify a private library against its receipts

Pass the FFmpeg directory, a new absolute JSON path, then one or more local paths. Point to physical folders or files. The scanner stops on a junction or symbolic link. Keep reports and recordings outside version control.

```powershell
dotnet $tool --inventory $ffmpeg "$work/library.json" $libraryDirectory $originalRecording
```

The inventory computes SHA-256 over each selected file. It probes recognized video containers with local FFprobe, reports duplicate byte streams, and checks the source and window recorded in each schema 1 `receipt.json`. Overlapping roots are counted once. A receipt can refer to other paths. The scanner reads those files only when the caller explicitly includes them in the selection. Probe metadata and prior window decode results do not establish full playback or gameplay coverage.

Exit 0 means all selected evidence matched. Exit 2 means at least one path was outside the selection. Exit 1 indicates changed content, invalid evidence or another error. Existing output files are preserved.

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

## Match a local controller recording

If the recording includes a sibling `<take>.csv.clock.jsonl`, both `--clock-pair` and `--pair` validate it against the closed CSV. The former report includes `clock.timing`. The latter carries it in `nameClock.timing` and `fileClock.timing`. Recordings without this file retain their previous output shape.

The reader checks anchor order, count, frequency, sample ordinals, CSV milliseconds, monotonic counters, report provenance and whether all samples admit a shared stopwatch origin. The origin interval allows for millisecond truncation and a pad read that crosses a clock tick. A truncated or inconsistent companion yields `status = invalid` and no timing estimates. The CSV remains independently reviewable.

For `status = verified`, inspect `collection` and `sonyCache` for the median, p95 and maximum in milliseconds. Repeated Sony reports count consecutive polls that reused the same accepted packet. The UTC bracket measures how long the timestamp read took. UTC drift compares elapsed wall time and the high-resolution counter at the anchors. The report omits raw counter samples. These observations alone cannot establish the frame presented by a game or captured by OBS. The existing offset estimates and video selection remain unchanged.

Use a game-specific input directory and a narrow UTC interval. The listing reads only top-level file metadata. A timestamp match is a candidate. Choose a closed video and the corresponding CSV explicitly.

~~~powershell
dotnet $tool --recent-tests
dotnet $tool --recent-captures $game $sinceUtc $inputDirectory $videoDirectory
dotnet $tool --clock-pair $game $video $csv $ffmpeg "$work/pair.json"
dotnet $tool --align-window "$work/pair.json" "$work/markers.json" "$work/window.json"
~~~

The first command runs synthetic tests for file names, sample timing, controller activity, marked intervals and invalid review plans. Supply the date as `yyyy-MM-ddTHH:mm:ssZ`. Video basenames use recorder-local time `yyyy-MM-dd HH-mm-ss`. CSV names use the recorder's UTC clock and game slug. Use absolute local paths and new output files.

`--clock-pair` checks the existing file locks, CSV structure, source hashes and stream timing with local FFprobe. It reads no audio samples. It reports the four clock estimates separately. A file's finalization time can lag its last frame. Active focus does not imply playable control. The report includes private controller activity intervals and belongs in the leased directory. It contains no keyboard sequence or raw snapshots.

`--align-window` consumes that report and a private, manually reviewed JSON plan. Provide `game`, `videoSha256`, `inputSha256`, integer `rate`, first frame `start`, desired frame `count`, `alignmentRadiusMs`, `maxResidualMs` and two arrays. Each `anchors` entry contains a unique `name`, a zero-based `frame`, a signal `kind` from the pair report and an `edge` of `start` or `end`. Each `exclude` entry contains `start`, exclusive `end` and `reason`. Sort the exclusions in presentation order. Verify decoded presentation timestamps independently before relying on integer frame indices.

At least three distinct image events must each resolve to exactly one matching signal edge near the creation-time estimate. The tool computes a median offset, checks all residuals and intersects the requested window with active recorder time. It refuses missing or ambiguous events, overlapping exclusions, stale data, incomplete coverage and inconsistent identities. The alignment includes display delay, user response and polling uncertainty. The window contains timing evidence only. Confirm gameplay and transitions separately in the engine. Keep personal inputs, footage and private working reports outside Git.

### Compare stick motion to a locally measured image sequence

Use `--compare-motion` after pairing. This optional check runs on CPU with a previously computed motion series. It does not launch the game or read a controller. Use a pair and a motion series for the same source file.

~~~powershell
dotnet $tool --compare-motion "$work/pair.json" $csv "$work/frames.json" "$work/regions.json" "$work/correlation.json"
~~~

The series requires the video `sourceSha256`, integer `rate`, `first`, exclusive `end`, and consecutive `rows` of `frame`, `time` in seconds and optional `flow`. Flow contains signed displacement `dx` and `dy` in the image to the right and down from the previous frame, plus `reliable`. A missing or unreliable vector is excluded. Check presentation timestamps in the decoder before using a constant frame rate.

~~~json
{
  "deadZone": 0.28,
  "searchFrames": 8,
  "ranges": [
    { "name": "before", "start": 2, "end": 8 },
    { "name": "after", "start": 11, "end": 17 }
  ]
}
~~~

Each half-open range is in video seconds. The reader compares the most recent active sample less than 50 ms old to reliable image motion. The CSV uses a positive upward Y axis. Turning right usually moves the background left. The report includes per-axis and pooled Pearson correlations, the creation-time estimate, all shifts and the best observed shift. A positive shift samples an earlier command. A peak can include display delay, camera animation and movement of props. It does not establish input latency or the time when free movement became possible. The pooled score is omitted for low variation, fewer than ten active vectors or an insufficient sample count. Synthetic checks run with `--recent-tests`. Keep the working series and timing reports private.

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

## Local campaign review

[Web/publicar.cjs](Web/publicar.cjs) builds the private Locadora viewer from the collection's `catalogo.json`, the local longplay index named by `longplays`, and `primeira-hora/lote.json`. It copies the HTML, CSS and client script, prepares `registro.js` and updates `PRIMEIRA-LEVA.md`. Open `acompanhar.html` directly from that directory in a browser with H.264 support. No web server is required. The open page checks the local registry every 20 seconds. It offers an update without interrupting playback.

The following PowerShell example assumes the workspace root, a private collection in `$collection` and a disposable directory `$work` leased through Sweet Storage. Node, FFmpeg and FFprobe must be on the path. Avoid sharing the private directory or committing the generated media and receipts.

```powershell
$env:TEMP = $env:TMP = $work
$web = '.\demake-harness\src\ReferenceWindow\Web'
node "$web\recortar.cjs" $collection $work meia-vida
if ($LASTEXITCODE) { throw 'Reference export failed' }
node "$web\publicar.cjs" $collection
if ($LASTEXITCODE) { throw 'Viewer publication failed' }
node "$web\conferir.cjs" $collection --sessions --decode
if ($LASTEXITCODE) { throw 'Media validation failed' }
```

- Each title in the batch has a private `primeira-hora/<project>/ficha.json` with source times, reviewed landmarks, limits and available clips. The source times use seconds in the full recording. The local cut starts at `start` and stops at `end`. The final landmark may coincide with the last boundary. It is then selectable in the viewer without a zero-length MP4 chapter.
- `recortar.cjs` only reads local silent sources. It checks the source digest, produces a 3,600-second H.264 selection with chapters, verifies stream metadata and stores the result and receipt in the collection. It reuses completed matching exports. An existing conflicting export requires investigation. Omit the title arguments to process the full batch.
- To register a new engine recording, run `node "$web\publicar.cjs" $collection $movieDir meia-vida $uniqueId $title $note $independentReplayDir`. The movie directory contains `route.json`, `route.hctp`, numbered PNG checkpoints, optional `view.json` and MP4 intervals. Supplying the independent replay checks all checkpoint pixels and command, event and optional view files by digest before the session is marked verified. Use a fresh ID per recording. A clip may show gameplay, a scene inspection, an individual model or a menu. A completed reference hour says nothing about playable duration.
- `comparacao.json` selects a local file, optionally a session ID in `run`, and triples of local seconds, cut seconds and caption in `marks`. In `anterior.json`, `after` and `before` select two full sessions. Both use independent clocks at normal speed. Preserve array indices to keep existing comparison URLs stable. The display sorts markers by time.
- Use `?jogo=meia-vida&comparar=1` for the first recorded comparison, `&camera=1` for two versions of a route and `&original=1` for the silent reference. A session with camera measurements can link to its largest horizontal turn with `&sessao=<id>&giro=1`. The JSON report uses simulation ticks. MP4 seek positions use seconds from the beginning of the chosen clip.
- [Web/conferir.cjs](Web/conferir.cjs) checks local metadata, durations, frame counts and chapter boundaries. `--sessions` includes archived runs, `--clips-only` omits the hour selections and `--decode` decodes complete video streams with FFmpeg. Supply project names to limit the scope. The command returns a failure code on any invalid selection.
