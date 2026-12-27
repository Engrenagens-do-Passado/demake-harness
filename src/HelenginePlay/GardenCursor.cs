using System;
using helengine.character.runtime;

namespace helengine.demake.play;

/// <summary>
/// A ground cursor in metres, with +Y up and -Z forward at zero yaw. Supply only
/// traversable terrain to the support ray. Item selection tests independent volumes.
/// </summary>
public sealed class GardenCursor
{
    readonly StaticTriangleScene terrain;
    readonly TriggerBox limits;

    public GardenCursor(StaticTriangleScene terrain, TriggerBox limits, float3 start, float yaw = 0)
    {
        this.terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
        if (limits.Size.X <= 0 || limits.Size.Y <= 0 || limits.Size.Z <= 0)
            throw new ArgumentException("The ground search volume must have positive extents.", nameof(limits));
        this.limits = limits;
        if (!float.IsFinite(yaw)) throw new ArgumentOutOfRangeException(nameof(yaw));
        if (!limits.Overlaps(new TriggerBox(start, start)) || !Project(start, out var point))
            throw new ArgumentException("The cursor needs an initial position above the garden.", nameof(start));
        Yaw = yaw;
        Position = point;
    }

    public float3 Position { get; private set; }
    public float Yaw { get; private set; }
    public float3 Forward => new(-MathF.Sin(Yaw), 0, -MathF.Cos(Yaw));
    public float3 Right => new(MathF.Cos(Yaw), 0, -MathF.Sin(Yaw));

    /// <summary>Integrate stick axes and a left turn in radians/s. Retain support on missing ground.</summary>
    public bool Move(float right, float forward, float turnLeft, float speed, float seconds)
    {
        if (!float.IsFinite(right) || !float.IsFinite(forward) || !float.IsFinite(turnLeft))
            throw new ArgumentException("Nonfinite cursor input.");
        if (!float.IsFinite(speed) || speed < 0) throw new ArgumentOutOfRangeException(nameof(speed));
        if (!float.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        var nextYaw = Yaw + turnLeft * seconds;
        var travel = speed * seconds;
        if (!float.IsFinite(nextYaw) || !float.IsFinite(travel))
            throw new ArgumentOutOfRangeException(nameof(seconds));
        Yaw = MathF.IEEERemainder(nextYaw, MathF.Tau);
        var stick = Right * Math.Clamp(right, -1f, 1f) + Forward * Math.Clamp(forward, -1f, 1f);
        var delta = stick * (travel / MathF.Max(1, (float)stick.Length()));
        var desired = float3.Max(limits.Min, float3.Min(limits.Max, Position + delta));
        if (desired == Position || !Project(desired, out var point)) return false;
        Position = point;
        return true;
    }

    /// <summary>The cursor selects the nearest hit above its terrain point. Lower distances win.</summary>
    public bool TryPick(TriggerBox target, out float distance)
    {
        var origin = new float3(Position.X, limits.Max.Y, Position.Z);
        return target.Raycast(origin, -float3.UnitY, (float)(limits.Max.Y - Position.Y), out distance);
    }

    bool Project(float3 point, out float3 position)
    {
        var origin = new float3(point.X, limits.Max.Y, point.Z);
        var supported = terrain.Raycast(origin, -float3.UnitY, (float)limits.Size.Y, out var hit);
        position = hit.Point;
        return supported;
    }
}
