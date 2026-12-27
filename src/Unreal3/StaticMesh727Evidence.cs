using System.Numerics;
namespace helengine.demake.unreal3;

/// <summary>Explicitly experimental position interpretation; an unset policy never produces geometry.</summary>
public enum StaticMesh727PositionInterpretation {
    Unspecified, SignedNormalized32767Hypothesis
}

/// <summary>Source provenance for the restricted inspection profile. Opaque collision and compressed positions remain in NativeBytes.</summary>
public sealed record StaticMesh727Evidence(int HeaderOffset, int BodySetup, int CollisionOffset, int CollisionBytes, int PackedPositionOffset, int PackedPositionBytes,
    Vector3 Origin, Vector3 Extent, Vector3 DecodedMinimum, Vector3 DecodedMaximum, float MaximumBoundsDeviation, StaticMesh727PositionInterpretation Interpretation) {
    /// <summary>8 means the explicit signed-normalized hypothesis; 12 means original IEEE float3 bytes with identity metadata.</summary>
    public int PositionStride { get; init; } = 8;
    /// <summary>Source header count. Only LOD0 is interpreted; remaining native bytes stay opaque.</summary>
    public int DeclaredLodCount { get; init; } = 1;
}

/// <summary>The existing mesh representation along with the interpretation used by the caller.</summary>
public sealed record StaticMesh727InspectionResult(StaticMeshInfo Mesh, StaticMesh727Evidence Evidence);
