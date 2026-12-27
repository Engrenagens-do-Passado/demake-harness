# Inspecting cooked static meshes

Read the package revision, licensee revision and byte order together. A decoded table only proves access to the export directory. Validate the body reference, section coverage, index ranges, vertex attributes and bounds before attempting conversion.

## Revision 740, licensee 26

Use `new StaticMeshPackage(fileName, bytes).Read(exportId)`. The supported little-endian layout has internal revision 18, a single cooked LOD, float3 positions and one to three half-precision UV sets. A separate color stream may contain zero or one four-byte value per vertex. A second contiguous copy is accepted only if both planes match byte for byte. `ColorBytes` contains the full original stream. `VertexColorBytes` reads the first copy. A count mismatch or distinct planes still fail validation. This rule gives no meaning to distinct color layers. No vertex or channel is discarded to force a match.

## Revision 727, licensee 75

This little-endian variant has a separate inspection API. The caller must select a position interpretation explicitly.

```csharp
var source = new StaticMesh727Inspection(fileName, bytes);
var review = source.Read(exportId,
    StaticMesh727PositionInterpretation.SignedNormalized32767Hypothesis);
var lod = review.Mesh.RenderLod0;
var provenance = review.Evidence;
```

The reader checks for one self-addressed header, internal revision 19 and one or two declared LODs. It inspects only LOD0. Positions may be float3 (12 bytes) or packed short4 (8 bytes). For packed data, each integral scale must fall between `ceil(bound)` and `ceil(bound + scale / 32767)`. The decoded extrema must also agree with the serialized bounds. This check cannot establish the exact runtime decoding equation. Keep the interpretation and maximum deviation with each result.

LOD0 preserves one to four half-precision UV sets. A separate color stream must be empty with zero stride or contain exactly one four-byte entry per vertex, with matching bulk stride and count. The inspection profile rejects repeated color planes. A consumer that samples only the first UV set must keep the other channels available for materials that need them.

`PositionBytes` exposes source-space float3 positions for the converter. `PositionStride` distinguishes the two source layouts. `DeclaredLodCount` records the package declaration. Use `PackedPositionOffset` and `PackedPositionBytes` on `NativeBytes` for the original data. Collision bytes preceding the header and data following the primary indices stay opaque.

## Reproduce the checks

Run `dotnet build tests/Ue3Tests/Ue3Tests.csproj -c Release --artifacts-path <build-root> -m:1`, then run the resulting `Ue3Tests.dll` with a new scratch directory as its sole argument. Synthetic fixtures cover truncations, incorrect byte order or revisions, bad extents, inconsistent indices and missing interpretation. Keep source packages and generated evidence private.
