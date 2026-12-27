# MenuCode

## Xbox 360

The separate Xenon commands reuse the local report writer, fresh output
directories and provider checks. They do not use the x86 menu recognizers.
Build as below and use absolute paths. Run these examples in the workspace
quiet launcher with TEMP and TMP set to the current Sweet Storage allocation.

```powershell
dotnet $tool x360-disc $iso "$work\maps" chill.map mainmenu.map shared.map
dotnet $tool x360-images $iso "$work\images"
dotnet $tool x360-target $image "$work\target.json"
dotnet $tool x360-matching $kit "$work\target.json" $image $game $newRevisionDirectory
dotnet $tool x360-revision "$work\target.json" $image $publishedChecksums $expectedXexPath $newRevisionReport
dotnet $tool x360-code "$work\target.json" $hexVa $decimalBytes "$work\code" $objdump
dotnet $tool x360-xenia "$work\target.json" $module $annotatedHirFolder "$work\observed"
```

- `x360-disc` reads an XDVDFS image and records disc offsets, paths and sizes
  in `disc.json`. Omit map names for an inventory only. Each selected basename
  must resolve uniquely. See [XenonMaps](../XenonMaps/README.md) for the next step.
- `x360-images` checks BLF chunk boundaries and extracts JPEG or PNG payloads
  from supported map-image records. `images.json` feeds XenonAssets in the
  adjacent Engrenagens project. Exit 2 indicates rejected records listed in
  `images-source.json`.
- `x360-target` records the SHA-256 of the standalone executable or the root
  default.xex within an ISO. XEX2 metadata is big endian. Encrypted or
  compressed images yield metadata only. Code input supports a clear,
  uncompressed XEX2 in the Helengine memory layout or a standalone
  PowerPC big-endian PE32 (machine 0x01F2). PE headers are little endian.
- `x360-matching` consumes the supplied Helengine-X360-Matching-Decomp.zip
  directly. The adapter pins the archive digest and checks every entry in
  SHA256SUMS before reading target.template.json. It reads the actual XEX
  again and checks its hash and revision against an earlier x360-target
  receipt. Keep a fresh directory per Title ID, Media ID and revision.
  The output target.json follows the kit schema. The build_id label only
  represents the XEX version field. Region and update remain unknown.
  evidence.json records the P1 verification. No function, compiler, address
  or matching status is inferred. Zero verified bytes with an unknown
  denominator cannot be reported as a percentage.
- `x360-revision` checks the XEX against a previously recorded SHA-256
  before comparing the complete XEX to one exact path in a project's
  build.sha1. It requires a unique entry and reports different digests
  with exit 2. Matching the published identifier alone establishes no
  symbol, function boundary or source equivalence. No PDB is imported.
- `x360-code` reopens the file and verifies its digest before mapping a
  32-bit hex VA. Choose a 4-byte aligned length in decimal up to 1 MiB
  within one executable section. The optional last argument is the full
  path to devkitPPC powerpc-eabi-objdump. When supplied, its address and
  byte listing must agree with every input word. The receipt records the
  provider hash. A listing agreement verifies bytes, not semantic accuracy.
  The C++-style pseudocode is a linear view with registers, branch labels
  and unsupported words. It does not recover original names, types,
  function boundaries or reachability. No game process or guest code runs.

- `x360-xenia` verifies annotated Xenia HIR against a readable, uncompressed
  target. The input directory should contain one address-named file per
  function, with the module header and source annotations produced by
  PPCHIRBuilder::Emit and HIRBuilder::Dump. The reported end is inclusive.
  Words are verified in big-endian order against the original executable.
  The report counts overlapping addresses only once. A conflicting word
  rejects the whole function, including rewritten import thunks. Missing
  source comments remain gaps in the C++ view. The HIR file is preserved
  verbatim for accepted functions. Metadata, annotations, direct call
  targets and pseudocode are inspection aids, separate from matching.
  Exit 2 means partial import and 1 means no usable input or fatal error.
  Symbolic carry helpers update xer.ca. Only extended helpers read the
  previous carry. FP helpers do not prove FPSCR or rounding equivalence.

Reference layouts were checked against Xenia Canary
`f21ebd49e979e44f081f474df78c3fbfee9cb3f2` (`DiscImageDevice::Verify`,
`ReadEntry`, `xex2_info.h`), and the local Helengine Xbox 360 packer's
`build_pe_headers` and `build_xex`. The target is separate from any
recompilation or object matching workflow.

### Rare packages

Use the same MenuCode build to read the two Xbox 360 Viva Piñata discs. Supply
an extracted XDVDFS image. Both `.iso` and `.000` are accepted for disc lookup.
The Xbox 360 PKG versions observed here are 1 and 2 with big-endian CAFF
`07.08.06.0036`. The reader bounds each inner stream by its declared length,
expands zlib sections and pairs the .data and .gpu records by local asset ID.
It reads the section table directly. No relocation or execution of guest code
is needed for these resource readers.

For consumers with an existing disc index, link both `RarePackage.cs` and
`RarePayload.cs`. The internal `Program.RarePayloads(bytes, package, select)`
enumerates matching slices in package order. The predicate receives the full
CAFF label, including the timestamp and revision. `Program.RareStandalone`
accepts one CAFF block at a known boundary, including trailing disc alignment.
Both methods default to `.data` and accept an explicit section name. Block and
asset indices start at zero. Offsets refer to the expanded section, and the
returned byte arrays are independent copies. Keep names that occur more than
once distinct by their source block and asset index. The consuming game
interprets the layout, references and version-specific defaults.

```powershell
dotnet $tool x360-rare $iso "$work\catalog.json" 10.pkg 75.pkg
dotnet $tool x360-rare-export $iso "$work\decoded" 10.pkg 75.pkg
dotnet $writer --batches "$work\decoded\source.json" "$private\assets-hele"
dotnet $writer --verify "$private\assets-hele"
```

Omit both package names to scan all PKGs. The writer is the adjacent
Engrenagens XenonAssets CLI. Exit 2 from the export indicates rejected items.
Review the private report before using a partial export. A failure to open
the image or parse a required package aborts the export. If no batches were
accepted, keep the report and skip the writer. For diagnostics use
`x360-pairs <iso> <new-folder> <pkg> ...` for the raw CPU/GPU slices of
selected packages and `x360-probe <iso> <path-substring> <new-json>` for file
signatures. These reports contain private binary data.

The export preserves one pair per resource kind, version and pair of SHA-256
digests. An alias points to the first observation, even when decoding failed.
Unpaired records have no such digests and are listed individually. The
source report includes the XEX digest, per-package digest for accepted
entries, offsets, batches and limits. Mesh and frame suffixes start at zero.
See [models](RareModels.md) and [textures](RareTextures.md) for supported
layouts. Format references are CAFFeinated
[PinataPKG.cpp](https://github.com/OlieGamerTV/CAFFeinated/blob/3f10d07a0e29e82c70999809137f1dddc6b62870/code/PinataPKG.cpp)
and [Bundle.cpp](https://github.com/OlieGamerTV/CAFFeinated/blob/3f10d07a0e29e82c70999809137f1dddc6b62870/code/Bundle.cpp).

After conversion, `x360-table <output-root> <new-tsv>` joins reader reports
and HELE manifests below each target.json. The TSV records one row per output
file with the original name and a path relative to the specified root.
Keep it beside the conversion folders. Use a separate folder per disc.

## Decompiler comparison

Use `decomp-compare` for local Zword and Ghidra exports of readable ELF32
files. Supply both indexes, a fresh absolute private folder and every original
ELF referenced by digest. Run under the workspace quiet launcher with a valid
Sweet Storage allocation for TEMP and TMP. The comparison runs offline.

```powershell
dotnet $tool decomp-compare "$private\zword\index.json" "$private\ghidra\index.json" "$private\review" $ppcElf $i386Elf
```

Each index contains `tool`, `version` and a `functions` array. Each row has
`name`, `binarySha256`, `architecture` (`powerpc:be:32` or `x86:le:32`),
`address` (hex VA), `size` (decimal bytes), `sha256` of the selected span,
`status`, `instructionCount`, `assemblyFile`, `assemblySha256`,
`pseudocodeFile` and `pseudocodeSha256`. The two artifacts are UTF-8 files
beside the index. Omit both the filename and digest of a missing artifact.
Missing assembly requires a zero instruction count. Each nonempty assembly
line gives the VA in hex, contiguous instruction bytes in hex and the text
of the instruction, separated by whitespace. Tool-specific counts
`renderedExact` and `unmodeledInstructions` are optional. Unknown counts stay
null. An optional `warnings` array contains plain text.

The reader verifies a unique executable, file-backed ELF load segment, the
symbol digest and each artifact digest. Pairing uses the executable digest
and numeric VA. Different span lengths remain unresolved. For i386, an
optional `relocations` array can record `address` of the relocated operand,
`target`, `original` and `loaded` full instruction encodings in hex. The
reader checks the declared change against an allocated ELF SHT_REL slot of
type R_386_32 or R_386_PC32, retaining the original and loaded encodings.
Symbol resolution still needs review. The reader never loads the executable.

`comparison.json` records gaps, boundary conflicts, byte differences,
mnemonic changes and explicit hexadecimal branch and call targets.
`review.html` shows the two pseudocode outputs together. Totals per
architecture count only compared symbol spans. Overlapping spans can count
the same instruction more than once. A successful comparison can include
partial decompilations or gaps common to both listings. It establishes
neither source recovery nor gameplay equivalence. Exit 2 indicates an
unpaired, conflicting or missing result. Exit 1 indicates malformed evidence
or an input or output error.

## Windows menu analysis

MenuCode is a local, read-only tool for examining selected Unreal Engine 3 menu
registrations in Windows PE32 x86 and PE32+ AMD64 images. It produces an
auditable chain from an exported UnrealScript name to a native entry and, when
there is enough evidence, a specific call or static class implementation.
It never launches the game. Recovered pseudocode can have incorrect types,
calling conventions, locals or control flow. Keep the instructions and the
script observations alongside it.

## Build and test

Use a private scratch allocation for all build products and provider scratch
files. In a Sweet Storage workspace use a separate valid lease. From the root
of the harness, supply its absolute path in `$work`. The .NET 9 CLI uses only
the base class library. Its synthetic regression checks need no game data,
network, external tools or installed games.

```powershell
$env:TEMP = $env:TMP = $env:TMPDIR = $work
$env:DOTNET_PROCESSOR_COUNT = '2'
$env:MSBUILDDISABLENODEREUSE = '1'
dotnet build .\src\MenuCode\MenuCode.csproj -c Release -m:1 --disable-build-servers --artifacts-path "$work\sdk" -p:NuGetAudit=false
$tool = "$work\sdk\bin\MenuCode\release\MenuCode.dll"
dotnet $tool --test
dotnet $tool --help
```

Use fresh absolute output paths. Exit code 1 indicates an invalid input or
process failure. Coverage and comparison commands can return 2 for an
incomplete result or disagreement. Check the exit code after each command
and keep diagnostic files from failed runs. A successful exit verifies only
the checks implemented by that command.

## Locate the menu registrations

`catalog` accepts a game array with fields `id`, `steam` and `file`, and an
installation inventory with a `matches` array of `appId`, `path` and `ready`.
Paths in the inventory are absolute installation roots. The executable name
is relative to the corresponding root. ID zero uses the supplied classic
root. The existing GameRecorder game list uses this shape. Use only files
you have permission to analyze.

```powershell
dotnet $tool catalog $games $inventory $classicRoot "$run\catalog"
dotnet $tool show "$run\catalog\sample.json" 'Difficulty|Menu|Confirm'
dotnet $tool class "$run\catalog\sample.json" UMenu
```

The catalog filters ASCII and UTF-16LE identifiers by UI-related terms.
It checks pointer pairs in data sections and records contiguous registration
runs. The `show` regular expression lists at most 75 hits. A string match
alone is insufficient. `class` locates candidate names for a registered
class. `refs` finds possible absolute and relative references and `view`
reads a bounded group of pointers. Addresses use hexadecimal preferred-image
virtual addresses. Check candidates against real instructions and ownership.

## Check a field or an initialized registration

`controls` rebuilds a single catalog with a private JSON query containing
the image `sha256`, one to 32 specific identifier fragments in `terms` and
an optional `initializers` array. For the supported x86 layout each object
contains `owner`, `pointer` and `entry`. These last two hexadecimal addresses
identify the table reference and initializer entry. The reader checks the
empty member-pointer fields, row stride, terminator, writes and adjustments.
Keep the new catalog in a separate directory and use that exact version
for all later stages. An unknown or ambiguous layout must be investigated.

`fields` selects a small set of reflected properties. Its query contains
`game`, the executable `sha256`, a property `group` and an array of `names`.
The reader supports a bounded MSVC x86 descriptor construction sequence.
It checks the declaration, allocation, constructor, offset and table store
together and requires one match per field. An offset on its own cannot
identify the active object or establish a user's current settings.

```powershell
dotnet $tool controls "$run\catalog\sample.json" $query "$work\extended"
dotnet $tool fields "$work\extended" $fields "$work\property-sites"
```

## Read a bounded selection

Supply an absolute path to a trusted local [Kuna](https://github.com/Noelo-Lab/kuna/releases/tag/v1.1022)
CLI in `$kuna`. The tested release was 1.1022. This project includes no
provider binaries. Record the provider hash for each run. Use a fresh private
`$run` directory that contains the plan and, after review, a link recipe.
The following synthetic `plan.json` selects one registered action.

```json
{"sample":["intUMenuexecSelectDifficulty"]}
```

```powershell
dotnet $tool collect $kuna "$run\catalog" "$run\plan.json" "$run\registrations"
dotnet $tool measure "$run\catalog" "$run\registrations" "$run\wrappers"
dotnet $tool lift $kuna "$run\catalog" "$run\wrappers" "$run\entry-code"
```

1. Select up to 64 distinct names per game with an unambiguous registration
   in a run of at least two pairs. The index is rebuilt against the input hash.
2. Measure reachable instructions within a 768-byte entry window, check bytes
   against the input image, and record the interval and its SHA-256. Calls
   are recorded separately. Unsupported jumps, unrecognized switch tables,
   missing bytes or unexpected holes must remain visible as gaps.
3. Request only the measured half-open intervals with strict boundaries.
   Keep each command, response, stderr, warning, and pseudocode hash. Inspect
   original instructions when two providers disagree or a value looks wrong.

## Follow one supported dispatch per entry

Link recipes are private, per executable SHA-256. Build them from the actual
class references and instructions for that exact version. Include in
`links.json` one object per game ID with `sha256`, `owners` and `links`.
The following addresses and digest are placeholders for the shape only.

```json
{
  "sample": {
    "sha256": "<lowercase image digest>",
    "owners": {
      "UMenu": {
        "encoding": "push", "nameEncoding": "utf16le",
        "classRef": "400000", "builderRef": "400005",
        "builder": "400010", "jump": "400010",
        "constructor": "400020", "tableStore": "400020",
        "table": "400120"
      }
    },
    "links": {"intUMenuexecSelectDifficulty": "134"}
  }
}
```

The owner key includes the engine class prefix. Supported owner reference
patterns are `push`, `lea` and `record`, with UTF-16LE or ASCII names.
Use an empty `jump` if the builder is itself the constructor. Values in
`links` are hexadecimal byte offsets into a verified class table. A leading
`+` means a direct call to the following absolute hexadecimal address. Skip
ambiguous entries. An object of a derived class may override the method.
The label `impl_` is a local name for an identified target.

```powershell
dotnet $tool links check $kuna "$run\catalog" "$run\wrappers" "$run\links.json" "$run\checked"
dotnet $tool links collect $kuna "$run\catalog" "$run\wrappers" "$run\links.json" "$run\targets"
dotnet $tool lift $kuna "$run\catalog" "$run\targets" "$run\impl-code"
dotnet $tool compare $previousRun $run "$work\comparison.json"
```

The second pass collects distinct targets in 3,072-byte windows. Only a
recognized, bounded x86 switch pattern is followed. The comparison checks
the earlier selection against the second run by build, provider, address,
length and pseudocode. A shared one-byte return can be relabeled. Keep the
same selection and order when testing reproducibility. Provider-generated
type names may depend on other functions in the batch.

## Check a virtual call on a different receiver

A parent implementation can return immediately while a derived menu handles
the same action. The optional `dispatch` step checks one x86 registration
layout with a common registrar, a chain of parent references, a saved
receiver, a virtual slot and a second registered handler invoking that slot.
It accepts a private query with `game`, `registration` for the parent method,
`receiver` for the derived class, `via` for the click handler and `helpers`
for an ordered list of up to eight hexadecimal helper addresses. Each helper
must be a direct call or tail transfer from the handler or a previously
verified body. An unrecognized layout, a cycle or unchanged implementation
fails the check. A derived implementation is still conditional on the
runtime type of the receiver.

```powershell
dotnet $tool dispatch $kuna $run $query "$extra\targets"
dotnet $tool lift $kuna "$run\catalog" "$extra\targets" "$extra\impl-code"
```

To include the extra code in the corresponding action, set the guide's
`receiver` to an object with `folder` (path to the extra results relative to
the review page) and `captions` (lowercase hex address without a prefix
to caption). Each extra address must be distinct from the original batch.
The reader recomputes the dispatch proof and checks file hashes before
displaying the code.

## Inspect a helper or a conditional scene event

`follow` continues from a measured body and a direct relative call or
external tail transfer. Specify both addresses in hexadecimal. The source
proof and tool hash must match. A new invocation reads one edge at a time.

```powershell
dotnet $tool follow $kuna "$run\catalog" "$run\targets\sample\bodies.json" $from $target "$extra\targets"
dotnet $tool lift $kuna "$run\catalog" "$extra\targets" "$extra\impl-code"
```

`scene` checks one supported x86 scene-closing sequence. Supply the same
analysis root used for `dispatch`, a private query and a fresh target folder.
The query identifies the image by `game` and `sha256`. It supplies the
`registration`, the class names `client`, `baseClient`, `scene`, the two
client `owners` using the link metadata above and the `baseCall` in the
derived constructor. The query also names the exact `stackSite` and
`sceneSite` instruction sequences plus `eventName`, `eventInit`, `testSite`
and `notifySite`. The last three addresses identify the name initializer,
delegate guard and call setup. Each site must match the supported form.
The class tables and event name stores can show a possible notification.
Actual receiver identities, guard values and delivery require other evidence.

```powershell
dotnet $tool scene $kuna $run $sceneQuery "$event\targets"
dotnet $tool lift $kuna "$run\catalog" "$event\targets" "$event\impl-code"
```

For `browse`, a chapter may list several `extras`. Each entry specifies
`folder` relative to the private guide root, `kind` (`receiver`, `direct`
or `scene`), `registration` and a map of `captions` keyed by lowercase
hexadecimal addresses without a prefix. The renderer rechecks each chain,
instruction range, machine-code digest and pseudocode file. It rejects an
overlap or a missing caption. The older single `receiver` key still works.

## Verify and review offline

- `independent` runs [rsleigh](https://github.com/ShaneBreazeale/rsleigh/releases/tag/v0.7.0)
  on a JSON map from game IDs to arrays of hexadecimal target addresses.
  It compares instruction bytes and reports coverage and truncation.
  A byte match cannot establish semantic equivalence.
- `reko` runs [Reko](https://github.com/uxmal/reko/releases/tag/version-0.12.5)
  on bounded copies of selected routines in a fresh private scratch area.
  These slices lack the caller, callee and global data context. Switches
  needing tables are rejected. Keep the binary slices private and temporary.
- `browse` uses the same directory layout as the commands above. It rechecks
  input images, provider identities, bodies, edges and pseudocode hashes.
  The guide is a JSON object per game ID. Each chapter has `title`, `overview`,
  `findings` (array), `limit`, `actions` (registration to caption), `sources`
  (label to path) and optional `examples`. Each example specifies `caption`,
  `path`, `first` (one-based line), `count` (1–80) and `contains` (required
  literal anchor). Source and excerpt paths are relative to the destination
  HTML directory. Generated HTML uses local links and native disclosure
  controls and works offline without JavaScript. Script excerpts come from
  separate package readers and need independent provenance.
  To compare an independently written rule with the original evidence, add
  an optional `implementation` object to a chapter. It contains a short
  `result` string and two excerpts named `rule` and `test`. Each points to
  a distinct local UTF-8 C# file and requires its complete file `sha256`
  digest in addition to the regular fields. The reader checks both digests
  and both line anchors before rendering the page. Run the tests separately
  and keep their receipts in the private review directory.
- `archive` takes an array of objects with `source` (absolute), `prefix`
  (group ID), `paths` (relative items), and optional `receipt` (relative
  manifest). It copies selected local report files to a fresh directory,
  records byte counts and SHA-256, then checks the copies. `verify` rechecks
  each declared member of an existing archive against its manifest.

```powershell
dotnet $tool browse $run $guide "$privateReview\index.html"
dotnet $tool archive $selection "$privateReview\evidence"
dotnet $tool verify "$privateReview\evidence"
```

Keep the images, plans, addresses, logs, source excerpts, generated code and
review pages in local private storage outside version control. Use synthetic
fixtures for regression tests. Document the distinctions between a sampled
script path, a native class candidate and an observed runtime response.
