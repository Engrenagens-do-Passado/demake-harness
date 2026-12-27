# Static mesh conversion for Helengine

This C# library takes a decoded UE3 static mesh and builds a Helengine model plus a dictionary of auxiliary channels. The package reader remains independent of the engine. The caller supplies all three signed axes, the triangle order, a policy for extra UV channels and a function that names each material slot.

```csharp
var rules = new MeshRules(Axis.X, Axis.Z, Axis.Y, TriangleOrder.Source,
    ExtraUvEncoding.AllowNativeFloat, (section, material) => $"slot_{section}");
using var result = StaticMeshConverter.Convert(source, "rooms/door.model", rules);
byte[] model = result.ModelBytes();
byte[] channels = result.ChannelBytes("rooms/door.json");
```

The example assumes an observer facing positive X with positive Y to the right in the source. Choose the basis for the actual camera and renderer. The converter checks for a signed permutation and carries its determinant into tangent handedness. Triangle order is independent. Material references retain their original signs and section order. Empty sections retain their source data. The slot callback is used for nonempty sections.

Full conversion includes unreferenced LOD0 vertices. Original native bytes include any undecoded LOD data. UV0 goes to TexCoords. Additional half UVs go to uvHalf. If the source has extra full precision UVs, RequireHalf rejects it. AllowNativeFloat retains them in sourceVertexBytesBase64 with sourceUvEncoding set to float32-le and no half channel. Absent vertex colors produce no rgba8. Consumers can retrieve individual source UVs with StaticMeshLod.UvBytes. The named historical prefix method exists solely to compare old index-limited outputs.

## Verification

Use a private build directory. The build needs an existing set of compatible Helengine assemblies.

```text
dotnet build tests/StaticMeshConversionTests/StaticMeshConversionTests.csproj -m:1 -c Release -p:EngineBinaryRoot=<engine-dll-directory> --artifacts-path <private-sdk>
dotnet <private-sdk>/bin/StaticMeshConversionTests/release/StaticMeshConversionTests.dll
```

The synthetic fixture covers all 48 signed bases and both face orders, invalid axes, channel preservation and rejection of invalid input. Use each game's own checks for known content and visual orientation. Keep game files and reports private.
