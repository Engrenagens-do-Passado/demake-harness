using System.Numerics;

namespace helengine.demake.windows;

/// <summary>One coordinate system for the imported bind pose, skin offsets and sampled clips.</summary>
internal static class GoldStudioSpace
{
    internal const float MetresPerUnit = .0254f;

    /// <summary>Keep unnamed bones addressable by index. A literal dollar sign in an authored name is escaped.</summary>
    internal static string JointSegment(string source, int index) =>
        source.Length == 0 ? "$joint" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)
                           : Uri.EscapeDataString(source);

    internal static float3 Position(float x, float y, float z) =>
        new(x * MetresPerUnit, z * MetresPerUnit, -y * MetresPerUnit);

    internal static float3 Direction(float x, float y, float z) => new(x, z, -y);

    /// <summary>Studio angles are radians. Change basis after composing Rz * Ry * Rx.</summary>
    internal static float4 Rotation(float x, float y, float z)
    {
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, z)
              * Quaternion.CreateFromAxisAngle(Vector3.UnitY, y)
              * Quaternion.CreateFromAxisAngle(Vector3.UnitX, x);
        q = Quaternion.Normalize(q);
        return new(q.X, q.Z, -q.Y, q.W);
    }
}
