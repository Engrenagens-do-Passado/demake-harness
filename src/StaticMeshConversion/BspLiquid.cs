using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    /// <summary>Original contents code and [minX,minY,minZ,maxX,maxY,maxZ] in Z-up BSP units.</summary>
    public sealed record LiquidBox(int Contents, float[] Bounds);

    /// <summary>Conservative water, slime, lava and current volumes from world model hull zero.
    /// Submodel fluids and ladders are handled by the entity consumer.</summary>
    public static LiquidBox[] ReadLiquid(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));
        int Short(int at) => BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(at));
        float Real(int at) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(at));
        static void Require(bool ok, string description)
        {
            if (!ok) throw new InvalidDataException("BSP liquid: " + description);
        }
        (int Start, int Count) Table(int id, int stride)
        {
            int start = Int(4 + id * 8), length = Int(8 + id * 8);
            Require(length >= 0 && start >= 0 && start <= data.Length - length &&
                (length == 0 || start >= 124) && length % stride == 0, $"invalid lump {id}");
            return (start, length / stride);
        }

        Require(data.Length >= 124 && Int(0) == 30, "expected BSP30");
        var nodes = Table(5, 24);
        var leaves = Table(10, 28);
        if (nodes.Count == 0 && leaves.Count == 0) return [];
        var planes = Table(1, 20);
        var models = Table(14, 64);
        Require(models.Count > 0 && nodes.Count is > 0 and <= 32768 &&
            leaves.Count is > 0 and <= 32768, "invalid world tree dimensions");
        var seen = new bool[nodes.Count];
        var path = new List<(Vector3 Normal, float Distance)>();
        var output = new List<LiquidBox>();
        int budget = 262144;

        // A leaf's short bounds enclose its convex region and can extend across dry rooms.
        // For each plane, bound dot(normal, p) over the whole candidate, not just its center.
        void Clip(int contents, Vector3 low, Vector3 high, int depth)
        {
            Require(--budget >= 0 && depth < 96, "excessive water subdivisions");
            foreach (var (normal, distance) in path)
            {
                double min = 0, max = 0;
                int axis = 0;
                for (int i = 0; i < 3; ++i)
                {
                    double a = normal[i];
                    min += a * (a >= 0 ? low[i] : high[i]);
                    max += a * (a >= 0 ? high[i] : low[i]);
                    if (Math.Abs(a) > Math.Abs(normal[axis])) axis = i;
                }
                if (min >= distance) continue;
                if (max <= distance) return;

                // Axis planes are exact. For a slope, bisect across its largest transverse
                // contribution until the surface varies by at most eight units per step.
                int j = (axis + 1) % 3, k = (axis + 2) % 3;
                double dx = Math.Abs((double)normal[j]) * (high[j] - low[j]);
                double dy = Math.Abs((double)normal[k]) * (high[k] - low[k]);
                if (dx + dy > 8 * Math.Abs(normal[axis]))
                {
                    int split = dx > dy ? j : k;
                    var upper = high;
                    var lower = low;
                    upper[split] = lower[split] = (low[split] + high[split]) * .5f;
                    Clip(contents, low, upper, depth + 1);
                    Clip(contents, lower, high, depth + 1);
                    return;
                }
                // Round toward the wet side. Never expand a box into a rejected half-space.
                double edge = (distance - (double)normal[j] * (normal[j] >= 0 ? low[j] : high[j])
                                        - (double)normal[k] * (normal[k] >= 0 ? low[k] : high[k])) / normal[axis];
                float value = (float)edge;
                if (normal[axis] > 0)
                    low[axis] = Math.Max(low[axis], value < edge ? MathF.BitIncrement(value) : value);
                else
                    high[axis] = Math.Min(high[axis], value > edge ? MathF.BitDecrement(value) : value);
                if (low[axis] >= high[axis]) return;
            }
            output.Add(new(contents, [low.X, low.Y, low.Z, high.X, high.Y, high.Z]));
        }

        void Visit(int id)
        {
            if (id < 0)
            {
                int leaf = ~id;
                Require(leaf < leaves.Count, "invalid leaf index");
                int at = leaves.Start + leaf * 28;
                int contents = Int(at);
                if (contents is not (-3 or -4 or -5 or (>= -14 and <= -9))) return;
                Vector3 low = new(Short(at + 8), Short(at + 10), Short(at + 12));
                Vector3 high = new(Short(at + 14), Short(at + 16), Short(at + 18));
                Require(low.X <= high.X && low.Y <= high.Y && low.Z <= high.Z, "inverted leaf bounds");
                if (low.X < high.X && low.Y < high.Y && low.Z < high.Z) Clip(contents, low, high, 0);
                return;
            }
            Require(id < nodes.Count && !seen[id] && path.Count < 256, "invalid, repeated or excessively deep node");
            seen[id] = true;
            int node = nodes.Start + id * 24;
            int index = Int(node);
            Require((uint)index < planes.Count, "invalid plane index");
            int plane = planes.Start + index * 20;
            Vector3 normal = new(Real(plane), Real(plane + 4), Real(plane + 8));
            float distance = Real(plane + 12);
            Require(normal.LengthSquared() is > .99f and < 1.01f && float.IsFinite(distance), "invalid partition plane");
            path.Add((normal, distance));
            Visit(Short(node + 4));
            path[^1] = (-normal, -distance);
            Visit(Short(node + 6));
            path.RemoveAt(path.Count - 1);
        }
        int root = Int(models.Start + 36);
        Require(root >= 0, "invalid world root");
        Visit(root);
        return output.ToArray();
    }
}
