# Demake Harness

Demake Harness is a collection of C# tools for inspecting local game data and checking gameplay recordings. **Unreal Engine 3** is the first supported engine. Its package readers live under `helengine.demake.unreal3`. They can inspect tables and convert supported textures, meshes and audio without starting the game.

**The same query works across compatible projects.** The index records the package, qualified object name, class, export ID, record bounds in the expanded package, and SHA-256 hashes. Use a local installation or files you have permission to inspect. The repository contains no game files.

[Build and test](#getting-started) · [Record game controls on Windows](#record-game-controls-on-windows) · [Follow sequence connections](#follow-sequence-connections) · [Check version support](#verified-versions-and-limits)

For a gameplay port, see [Tracing a source decision through a Helengine replay](docs/gameplay-evidence.md). It connects the conversion tools, the two desktop integration paths, input provenance and the first divergent simulation tick.

## Getting started

Use the .NET 9 SDK or later with the .NET 9 runtime. The tools do not require Python, an editor, or native compression libraries. Run the commands from the repository root. The solution, project names, and command-line binary remain `Ue3Harness.slnx`, `Ue3Harness`, `Ue3Tests`, and `ue3-harness` respectively. Commands and option names remain in Portuguese.

Supply absolute directories through the path variables. Choose a working directory outside the source data. If Sweet Storage is available, request a folder and assign its returned absolute path to `$work`. Otherwise, use a new working directory of your own. Set `$instalacao` to the installation directory and `$pacotes` to the package directory before running the queries. The paths below are portable examples based on your home directory. Replace them with the directories you actually use.

~~~powershell
# With Sweet Storage, assign its returned path to $work instead.
$work = Join-Path $HOME (Join-Path 'demake-work' ([guid]::NewGuid().ToString('N')))
New-Item -ItemType Directory -Path $work | Out-Null
$instalacao = Join-Path $HOME 'Games/Example'
$pacotes = Join-Path $instalacao 'Packages'
$indice = Join-Path $work 'index'
$env:TEMP = $env:TMP = $env:TMPDIR = $work
$sdk = Join-Path $work 'sdk'
dotnet build Ue3Harness.slnx -m:1 -c Release --artifacts-path $sdk --disable-build-servers
dotnet "$sdk/bin/Ue3Tests/release/Ue3Tests.dll" "$work/tests"
$cli = "$sdk/bin/Ue3Harness/release/ue3-harness.dll"
dotnet $cli --help
~~~

The tests create only synthetic data in a new directory. Use a fresh test path for every run. Each example below writes to a different output path. When repeating an operation, select a new report path to preserve previous results. Use a new index directory for a different source.

## Review a video against a recording

[ReferenceWindow](src/ReferenceWindow/README.md) checks local video and audio with FFmpeg and FFprobe. It can pair a controller session with a clip, compare frames around groups of inputs, and build an offline review page. The comparison keeps clock uncertainty visible. A video alone cannot establish an input or measure a game's response time. Keep personal recordings, input files, converted media, private configuration and reports outside Git.

## Record game controls on Windows

[GameRecorder](src/GameRecorder) is a separate Windows x64 application. It checks the foreground executable against the [seven supported games](src/GameRecorder/games.json). It starts idle. You can run the package CLI and its tests on their own.

Build from the repository root on Windows with the .NET 9 desktop runtime. Use the work directory from the build instructions.

~~~powershell
dotnet build tests/GameRecorderTests/GameRecorderTests.csproj -c Release -m:1 --artifacts-path $sdk --disable-build-servers
dotnet "$sdk/bin/GameRecorderTests/release/GameRecorderTests.dll" "$work/recorder-tests"
dotnet publish src/GameRecorder/GameRecorder.csproj -c Release -m:1 --artifacts-path $sdk -o "$work/recorder"
& "$work/recorder/GameRecorder.exe"
~~~

Select **Testar controle** to try a controller in the recorder window. The display shows button names, both sticks and both triggers. It clears after 20 seconds, on loss of focus or when you end the test. This test never writes a recording.

1. Start a supported game. For the original Windows edition of Gears of War, set `GEARS_HOME` before launching the recorder if your installation is outside the default location. Steam games use the local library manifests.
2. Press **F8** in the game to start. Press **F9** to insert a marker. Press **F8** again to stop and save. The window also has a **Parar e salvar** button.
3. Leaving the game pauses capture. Return to the same window and press **F8** to resume. Focusing a different supported game ends the previous take. Start a new take for that game.
4. Use **Abrir pasta** to open the output folder. CSV files stay under `%LOCALAPPDATA%/Demake Harness/inputs/<game-id>/`. Keep them private.

The recorder samples game control states, five mouse buttons, relative movement and both wheel axes. The [column definitions](src/GameRecorder/Frame.cs) preserve the original WalkRecorder prefix. The timestamps measure elapsed time including pauses. The Windows timer can miss very short presses. The two recorder hotkeys, system shortcuts and hardware-only keys such as Fn are outside gameplay coverage. Key states can disclose what you type in a game window. **Stop before using chat, login screens or overlays.** This tool does not capture video, audio or the desktop.

### Recording a controller

**Automático** records one source per sample. It prefers a fresh DualSense report, then the lowest available XInput slot. If a remapper exposes the same controller twice, this prevents combining the two readings. Select **DualSense direto** or a numbered **Xbox / XInput** slot before starting to lock a source. **Sem controle** disables controller sampling. A recorder selection does not remap input in a game. The [Steam Input legacy gamepad layout](https://partner.steamgames.com/doc/features/steam_controller/legacy_mode) can expose Xbox-style controls to older games.

The CSV preserves all 114 original columns and appends 25 controller fields on the same clock. No device identifier is saved. The recorder does not install a driver, inject input or write output reports. The controller is sampled only in an active recording with the matching game window in focus, or during the explicit local controller test. Device discovery checks availability while idle.

| Columns | Values |
| --- | --- |
| `pad_source` | 0 no reading, 1 XInput, 2 DualSense USB, 3 DualSense enhanced Bluetooth, 4 DualSense basic report |
| `pad_slot` | 0 unavailable, 1–4 one-based XInput slot, 1 for direct DualSense |
| `pad_lx, pad_ly, pad_rx, pad_ry` | Both sticks, signed 16-bit, right and up positive. No dead zone applied |
| `pad_lt, pad_rt` | Analog triggers, 0–255 |
| `pad_up, pad_down, pad_left, pad_right` | D-pad, including diagonals |
| `pad_start, pad_back, pad_ls, pad_rs, pad_lb, pad_rb` | Options, Create, stick clicks and shoulders |
| `pad_a, pad_b, pad_x, pad_y` | Cross, circle, square, triangle by position |
| `pad_touch, pad_mute, pad_home` | Direct reports only, where available. A missing flag reads as zero |

The basic report omits mute. XInput does not expose the three extra Sony controls. Touchpad coordinates, motion sensors, haptics and microphone data are excluded. A stale DualSense report expires after 250 ms. A system level virtual controller and a per-game Steam mapping can expose different inputs. Test the chosen source before recording. A controller being detected does not verify that the game consumes it.

## Finding a texture

~~~powershell
dotnet $cli descobrir --raiz $instalacao --limite 4
dotnet $cli sondar --raiz $pacotes --arquivo '*.upk' --limite 4
dotnet $cli versoes --raiz $pacotes --arquivo '*.upk'
dotnet $cli conferir --raiz $pacotes --arquivo '*.upk' --saida "$work/package-check.json"
dotnet $cli resumo --relatorio "$work/package-check.json"
dotnet $cli indice --raiz $pacotes --arquivo '*.upk' --destino $indice
dotnet $cli classes --indice $indice --classe 'Texture*'
dotnet $cli unreal --indice $indice --classe Texture2D --nome '*wall*' --limite 5 --saida "$work/walls.json"
dotnet $cli unreal --indice $indice --pacote 'Maps/Example.upk' --id 1 --raiz $pacotes
~~~

The file pattern explicitly defines coverage and matches relative paths with forward slashes. To check every file in a tree containing only packages, omit the pattern. The program refuses to complete an index if any selected file fails. Query only indexes with an intact manifest.

In a mixed directory, **descobrir** reads up to eight bytes from each file and groups results by extension and signature. A zero count may indicate another format or an outer compression layer. **versoes** reads the version even when the layout is unknown. **cabecalhos** reports generations and compression. **conferir** expands packages, checks bounds and references, calculates hashes, and records failures for each file.

**indice** validates and reuses an existing index of the same source. **classes** reports manifest totals. **unreal** validates the partitions it queries and combines the filters below. Use `comparar --indice $indice --outro $segundoIndice`, with `$segundoIndice` pointing to a separately produced index, to validate hashes for every partition and source, along with class totals across independent producers.

| Option | Criterion |
| --- | --- |
| `--classe` | Object class name |
| `--nome` | Local name without parents |
| `--caminho` | Qualified name including parents |
| `--pacote` | Relative package path |
| `--id` | Positive ID local to the package |
| `--sha256` | An 8 to 64 digit hexadecimal prefix of the record hash |
| `--raiz` | During a query, validate the size and hash of the selected original packages |

Text filters accept `*` and `?` and ignore case. `--limite` limits displayed rows only. The optional `--saida` report retains every result in a new file. A Texture2D record can be smaller than the texture data, which may use external blocks. Finding an object in the index does not establish that its pixels can be decoded.

## Reading and converting objects

Choose the package and its local object ID from the index. The IDs below are examples of different objects. Data is read in memory. Reports are for local use and may contain names, paths, and properties.

~~~powershell
dotnet $cli propriedades --raiz $pacotes --arquivo 'Maps/Example.upk' --id 17 --inicio 4 --bytes 0 --saida "$work/properties.json"
dotnet $cli textura --raiz $pacotes --indice $indice --nome '*wall*' --externos '*.tfc' --saida "$work/textures.json"
dotnet $cli resumo --relatorio "$work/textures.json"
dotnet $cli malha --raiz $pacotes --arquivo 'Maps/Example.upk' --id 89 --saida "$work/geometry.json"
dotnet $cli malha --raiz $pacotes --arquivo 'Maps/Example.upk' --classe SkeletalMesh --saida "$work/skeletons.json"
dotnet $cli malha --raiz $pacotes --arquivo 'Maps/Example.upk' --classe AnimSet --saida "$work/tracks.json"
dotnet $cli som --raiz $pacotes --arquivo 'Maps/Example.upk' --id 123 --saida "$work/audio.json"
dotnet $cli som --raiz $pacotes --arquivo 'Maps/Example.upk' --id 123 --decoder ffmpeg --saida "$work/pcm.json"
~~~

**Properties.** Supply the starting offset relative to the export according to the verified class and version. Four bytes is an example. The reader preserves native names, indices, repeated entries, order, ranges, opaque structures, and the remainder of the object. In C#, use `PropertyPackage.ReadTagged(id, inicio)`. `ExportName(id)` returns the FName pair. `Names[...Index]` retrieves the base string without guessing a suffix. `--bytes 0` omits the hexadecimal value preview. The query `palavras --expandir auto --id 17` shows integers bounded by that same export.

**Textures.** `TexturePackage.Read(id)` identifies available mip levels and block sources. `Decode` returns RGBA8 without resizing or gamma correction. The command selects the largest available area or requires the level specified by `--mip`. For external data, supply the cache or package pattern under the same root directory. The search requires a unique source and verifies its hash. Missing external blocks, empty textures, and explicitly requested discarded levels are reported as diagnostics.

The supported formats are DXT1, DXT3, DXT5, BC5, A8R8G8B8, G8, and V8U8. BC5 retains its two channels in R and G. [V8U8](https://learn.microsoft.com/en-us/windows/win32/direct3d9/d3dformat) retains the original bits of its two signed components. Both use B = 0 and A = 255. Reconstructing a normal requires knowledge of the material.

**Meshes.** `StaticMeshPackage.Read(id).RenderLod0` exposes positions, attributes, UVs, sections, and primary indices in the original coordinate space. It preserves unreferenced vertices and triangle order. The report distinguishes the total vertex count from the prefix addressed by the indices, records channel hashes, and reports how many bytes remain opaque. Other LODs, collision data, and native trailing data remain accessible as bytes.

**Skeletons and tracks.** With `--classe SkeletalMesh`, the query validates the reference skeleton, first LOD, bone palettes per chunk, indices, and integer weights. `SkeletalMeshPackage.Read(id)` returns data in its original order and retains the complete export. Offsets are relative to the export. `childCountDifferences` records where declared child counts differ from parent links. The reader preserves both. An empty material table may accompany sections with material index 255. The consuming application decides how to handle that case.

Use `--classe AnimSet` to retrieve the order and FName pairs of the original tracks. The corresponding API is `SkeletalMeshPackage.ReadTrackNames(id)`. The reader preserves order and suffixes. Bone mapping, coordinate conversion, and track use belong to the consumer. This query does not decode animation curves or later LODs.

**Sound.** `SoundPackage.Read(id)` reads the embedded PC block of SoundNodeWave and validates the Ogg/Vorbis stream, including CRC, page sequence, channels, and sample rate. The library does not start processes. Optional conversion to PCM s16le uses an installed FFmpeg explicitly selected with `--decoder`. Channels and sample rate are preserved by default. Use `--rate` and `--channels` to change the output. The report includes hashes of the decoder and samples. Each sound is limited to 128 MiB of PCM and 120 seconds of process time. The operation does not play audio.

### Typed properties for UI and sequence inspection

Use `ObjectReferenceArrayReader.Read` only after the caller has established the element schema independently. Pass `ObjectReferenceArrayInterpretation.ConfirmedObjectReferences` for a counted array of signed object references. A valid count or a plausible object ID alone cannot establish the schema. The result preserves order, duplicates, nulls, import references and expanded-package offsets. Keep missing tags distinct from present but empty arrays.

`TaggedPropertyValueReader` reads exact `StrProperty` strings and `DelegateProperty` object and function references without invoking them. Use `ReadTaggedStruct` with `TaggedStructInterpretation.ConfirmedTaggedProperties` only when the struct uses tagged fields. It requires the terminator at the exact boundary. Each reader checks the original tag against the owning export. The game project resolves localization, interactive behavior and layout. The synthetic tests exercise invalid references, detached buffers, malformed strings, unknown schemas and truncated records.

### Identifying a variant

**sondar** examines at most 64 KiB from each file and groups candidates by header layout. It checks table bounds, the position of generations, and declared sizes. An alternative position is a layout hypothesis. Probing does not enable a reader or open objects. Use **conferir** to validate tables and object ranges for an implemented variant.

To compare header regions, use **palavras** with a single file, a starting offset from 0 to 1 MiB, and a size from 4 to 4,096 bytes in multiples of four. It displays hexadecimal bytes and little-endian integers. By default, it reads the physical file. With `--expandir auto`, the reader selects the variant by version and the query uses decompressed logical addresses.

~~~powershell
dotnet $cli palavras --raiz $pacotes --arquivo 'Maps/Example.pkg' --inicio 8 --bytes 24
dotnet $cli palavras --raiz $pacotes --arquivo 'Maps/Example.pkg' --expandir auto --lzo '*.pkg'
dotnet $cli conferir --raiz $pacotes --arquivo '*.pkg' --lzo '*.pkg' --saida "$work/wrapped-packages.json"
dotnet $cli resumo --relatorio "$work/wrapped-packages.json"
~~~

**resumo** accepts reports from **conferir** and **textura**. It validates totals, identities, and available dimensions. Package summaries count physical and expanded bytes separately. Texture summaries distinguish references from images sharing the same RGBA hash and dimensions, and report formats, external data, and failure groups. The summary preserves the exit code of a partial or empty read. To validate the source again, rerun the original operation with a new output path.

## Follow sequence connections

The `sequencia` command reads the output pins and links stored on an operation. Select one package. Supply the property offset relative to each export, based on the verified game and class layout. The offset in the example is illustrative.

~~~powershell
dotnet $cli sequencia --raiz $pacotes --arquivo 'Maps/Example.upk' --inicio 4 --limite 5 --saida "$work/sequence.json"
dotnet $cli sequencia --raiz $pacotes --arquivo 'Maps/Example.upk' --inicio 4 --id 17
~~~

By default it inspects `Sequence`, `SeqAct_*`, `SeqEvent_*` and `SeqCond_*`. Use `--classe` to choose an explicit class pattern. Use `--id` to inspect an individual export. The JSON output preserves input, output and variable pins, signed object references, input indices, conditions, descriptions and source hashes. The variable references include offsets in the expanded package. An absent array appears as `null`. An empty array appears as `[]`.

In C#, call `SequenceConnectionReader.Read(package, exportId, propertyStartOffset)`. The reader validates array bounds, tag types and object references. For a local connection, the CLI checks the input index against the target's explicit `InputLinks` array at the supplied property offset. A missing array leaves class defaults unknown. An explicit empty array has no valid indices. Unresolved imports, zero references, absent fields and target read failures are reported separately. The CLI reports invalid indices and read failures as errors. The reported `complete` flag describes the requested reads. Inspect each connection's `status` to distinguish verified and unresolved destinations. A player trace is still required to establish the route and timing.

## Inventory a project

The `acervo` command reads a JSON selection. Use a different selection and output directory for each game. A target uses either `relativeRoot` below the project root or a numeric Steam `appId`. This example expects an authorized package directory called `source` inside your project.

~~~json
{
  "version": 1,
  "targets": [
    {
      "id": "example",
      "name": "Local sample",
      "relativeRoot": "source",
      "expectedExtensions": [".upk"],
      "expectedRevisions": [{"version": 490, "licensee": 9, "byteOrder": "LE"}],
      "bulkExtensions": [".tfc"]
    }
  ]
}
~~~

Set `$project` to the absolute project directory and save the selection there as `source.json`. Adjust the revision to match the files you inspected. In a mixed directory the reader can also find package signatures under other extensions. Auxiliary bulk files stay separate.

~~~powershell
dotnet $cli acervo --raiz $project --alvos "$project/source.json" --destino "$work/headers"
dotnet $cli acervo --modo tabelas --raiz $project --alvos "$project/source.json" --destino "$work/tables"
dotnet $cli resumo-acervo --acervo "$work/tables" --destino "$work/summary"
dotnet $cli texto --raiz $project --arquivo '*.ini' --termo 'Map=' --encoding windows-1252
~~~

The default pass checks prefixes. The table pass records source hashes and counts exports by class. A repeated reference counts once per occurrence. The summary reconciles saved reports without reopening the installations. Run a new table pass to detect changed files. The text search reads strict UTF-8 by default. Choose Windows-1252 or ISO-8859-1 explicitly for a known legacy encoding. A byte order mark takes precedence.

## Local Steam installations

~~~powershell
dotnet $cli steam --nome 'Example*|Sample*'
dotnet $cli steam --raiz $pastaSteam --app 100,200
~~~

Set `$pastaSteam` to the absolute Steam directory for the second example. Supply known app IDs to open only the relevant manifests. The query uses the local libraries configured in the client. It does not query accounts, proof of purchase, or licenses. Results include the directory, the local state reported by the manifest, and download counters when available. An incomplete installation must finish before its content can be validated.

## Verified versions and limits

Version pairs below are the package version and licensee revision.

| Capability | Coverage |
| --- | --- |
| Signature and version | Unreal prefix in little-endian and big-endian byte order |
| Little-endian tables | 490/9, 490/10, 536/43, 576/21, 631/19, 727/75, 737/22, 740/26, 801/30, and 887/41 |
| Properties and Texture2D | 490/9, 490/10, 536/43, 576/21, 727/75, 740/26, 801/30, and 887/41. Some objects have no pixels or insufficient data |
| Sequence input, output and variable links | Little-endian 490/9, 536/43, 576/21, 727/75, 740/26, 801/30 and 887/41 with a verified property offset |
| StaticMesh, SkeletalMesh, AnimSet, and SoundNodeWave | 490/9, in the layouts described above. SkeletalMesh uses 16-bit indices and 40-byte GPU vertices |
| Extended header | Generations follow additional fields in 631/19, 737/22, 740/26, 801/30, and 887/41. The last three include an allocation directory |
| Table variations | Additional package list in 536 and 576. Per-export component map in 490 and 536. Variable export header and suffixes in 727. Single-byte and UTF-16 names |
| Internal compression | Uncompressed data or 128 KiB LZO1X blocks in verified layouts |
| Outer LZMA layer | `--lzma '*.comp'` requires LZMA-alone with an explicit size in every matching file |
| Outer LZO layer | `--lzo '*.pkg'` checks for the signature and 128 KiB block size before opening an outer sequence. Files without this layer may coexist in the same directory. The inner signature must also be valid |
| Per-package limits | 512 MiB of input or LZO expansion, 256 MiB of LZMA expansion. The two patterns must not overlap |
| Directories without images | In 727/75, 740/26, and 887/41, empty directories are accepted only with verified bounds and suffixes. No image is synthesized. The summary distinguishes unavailable levels, invalid counts, and properties without native data |
| Outside current coverage | Universal property and resource decoding, encrypted content, and game execution |

The version pair is required, but different serialization variants may share the same numbers. Structural validation is still mandatory. To add a variant, implement `IPackageLayout` with precise acceptance criteria and register the reader in `PackageLayouts`. Selection fails if zero or multiple readers match. Add an independent synthetic sample and tests for bounds, names, references, truncation, and a neighboring version that must be rejected. Compare the new index against a verified reference before declaring compatibility.

Queries return 0 on success, 1 for invalid arguments or formats or an integrity failure, 2 for a partial read or a comparison mismatch, and 3 when there are no matches. Keep source data, indexes, and private reports out of Git.
