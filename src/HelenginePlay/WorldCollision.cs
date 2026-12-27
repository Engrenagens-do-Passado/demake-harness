using System;
using System.IO;
using System.Numerics;
using helengine.character.runtime;

namespace helengine.demake.play;

/// <summary>
/// Streams placed HELE triangles into the character runtime. Coordinates are
/// already in metres with Y up. Each game decides which surfaces are solid.
/// </summary>
public sealed class WorldCollision(Func<PlayTriangle, bool>? solid = null)
{
    readonly StaticTriangleScene scene = new();
    bool complete;

    public int Accepted { get; private set; }
    public int Rejected { get; private set; }
    public int Degenerate { get; private set; }

    public void Add(PlayTriangle triangle)
    {
        if (complete) throw new InvalidOperationException("Collision collection is complete.");
        if (solid != null && !solid(triangle))
        {
            Rejected++;
            return;
        }
        static float3 Position(Vector3 v) => new(v.X, v.Y, v.Z);
        int before = scene.Count;
        scene.Add([Position(triangle.A), Position(triangle.B), Position(triangle.C)], [0u, 1u, 2u]);
        if (scene.Count > before) Accepted++;
        else Degenerate++;
    }

    /// <summary>Returns the same scene for sweeps, ground checks and weapon queries.</summary>
    public StaticTriangleScene Complete()
    {
        if (scene.Count == 0) throw new InvalidDataException("No solid world triangles.");
        complete = true;
        return scene;
    }
}
