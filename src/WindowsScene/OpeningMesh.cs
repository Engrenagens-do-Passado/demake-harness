using helengine.directx9;

namespace helengine.demake.desktop;

/// <summary>One layer-controlled, unlit opening in world space. Yaw is in radians.</summary>
internal static class OpeningMesh
{
    internal static Entity Create(DirectX9Renderer3D dx, Func<string, Entity> create, Stack<Action> release,
        float3 center, float yaw, float halfWidth, float halfHeight, float4 color)
    {
        if (!float.IsFinite(yaw)) throw new ArgumentOutOfRangeException(nameof(yaw));
        if (!float.IsFinite(halfWidth) || halfWidth <= 0) throw new ArgumentOutOfRangeException(nameof(halfWidth));
        if (!float.IsFinite(halfHeight) || halfHeight <= 0) throw new ArgumentOutOfRangeException(nameof(halfHeight));

        const int segments = 64;
        const int vertices = 1 + segments * 2;
        const int rimIndices = segments * 6;
        const int fillIndices = segments * 3;
        using var raw = new ModelAsset
        {
            Positions = new float3[vertices], Normals = new float3[vertices], TexCoords = new float2[vertices],
            Indices16 = [], Indices32 = new uint[rimIndices + fillIndices],
            Submeshes = [
                new() { MaterialSlotName = "Rim", IndexStart = 0, IndexCount = rimIndices },
                new() { MaterialSlotName = "Center", IndexStart = rimIndices, IndexCount = fillIndices }
            ]
        };
        var normal = new float3(MathF.Cos(yaw), 0, -MathF.Sin(yaw));
        var tangent = new float3(normal.Z, 0, -normal.X);
        Array.Fill(raw.Normals, normal);
        float thickness = MathF.Min(halfWidth, halfHeight) * .105f;
        for (int i = 0; i < segments; ++i)
        {
            float angle = MathF.Tau * i / segments;
            var right = tangent * MathF.Cos(angle);
            var up = float3.UnitY * MathF.Sin(angle);
            uint outer = (uint)(1 + 2 * i);
            uint next = (uint)(1 + 2 * ((i + 1) % segments));
            var edge = right * halfWidth + up * halfHeight;
            raw.Positions[outer] = edge;
            raw.Positions[outer + 1] = right * (halfWidth - thickness) + up * (halfHeight - thickness);
            raw.BoundsMin = float3.Min(raw.BoundsMin, edge);
            raw.BoundsMax = float3.Max(raw.BoundsMax, edge);

            // Share the inner loop with the triangle fan, with no coplanar overlap.
            int k = 6 * i;
            raw.Indices32[k] = outer;
            raw.Indices32[k + 1] = next;
            raw.Indices32[k + 2] = outer + 1;
            raw.Indices32[k + 3] = outer + 1;
            raw.Indices32[k + 4] = next;
            raw.Indices32[k + 5] = next + 1;
            k = rimIndices + 3 * i;
            raw.Indices32[k] = 0;
            raw.Indices32[k + 1] = outer + 1;
            raw.Indices32[k + 2] = next + 1;
        }

        RuntimeMaterial Material(float intensity)
        {
            var material = new RuntimeMaterial { LightingModel = RuntimeMaterialLightingModel.Unlit };
            release.Push(material.Dispose);
            material.RenderState.CullMode = MaterialCullMode.None;
            dx.SetBaseColor(material, new float4(color.X * intensity, color.Y * intensity, color.Z * intensity, 1));
            return material;
        }
        var model = dx.BuildModelFromRaw(raw);
        release.Push(() => dx.ReleaseModel(model));
        var rim = Material(1);
        var fill = Material(.16f);
        var entity = create("Opening");
        entity.LocalPosition = center;
        entity.AddComponent(new MeshComponent { Model = model, Materials = [rim, fill] });
        entity.InitializeHierarchy();
        return entity;
    }
}
