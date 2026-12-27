using System.Buffers.Binary;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    // Names are the wire format of gameplay.htext. Each node stores its own plane.
    sealed record GoldVisibility(int version, int areaCount, float[] planes, int[] children, byte[] bits)
    {
        public static GoldVisibility? Read(byte[] data, Lump models, Lump planeTable,
            Lump visibility, Lump nodes, Lump leaves)
        {
            int world = models.At(0);
            int count = I(data, world + 52);
            if (visibility.Size == 0 && count == 0 && nodes.Count == 0 && leaves.Count == 0) return null;
            Check(nodes.Count is > 0 and <= 32768 && leaves.Count is > 0 and <= 32768 &&
                count > 0 && count < leaves.Count, "Invalid BSP visibility dimensions");
            Check(I(data, leaves.At(0)) == -2, "Expected solid BSP leaf zero");
            int root = I(data, world + 36);
            Check(root >= 0, "Invalid BSP visibility root");

            var seen = new bool[nodes.Count];
            var areas = new bool[count];
            var normals = new List<float>();
            var links = new List<int>();
            int Visit(int id, int depth)
            {
                if (id < 0)
                {
                    // The BSP complements physical leaf numbers. HELE complements area numbers.
                    int leaf = ~id;
                    if (leaf == 0) return 0;
                    Check(leaf <= count && !areas[leaf - 1], "Invalid or repeated BSP visibility leaf");
                    areas[leaf - 1] = true;
                    return ~(leaf - 1);
                }
                Check(id < nodes.Count && !seen[id] && depth < 256, "Invalid BSP visibility tree");
                seen[id] = true;
                int node = nodes.At(id);
                int plane = planeTable.At(I(data, node));
                float x = F(data, plane), y = F(data, plane + 4), z = F(data, plane + 8);
                Check(x*x + y*y + z*z is > .99f and < 1.01f, "Invalid BSP visibility normal");
                normals.AddRange([x, z, -y, -F(data, plane + 12)]);
                int slot = links.Count;
                links.Add(0);
                links.Add(0);
                for (int side = 0; side < 2; side++)
                {
                    short child = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(node + 4 + side*2));
                    links[slot + side] = Visit(child, depth + 1);
                }
                return slot / 2;
            }
            Visit(root, 0);
            Check(Array.TrueForAll(areas, found => found), "Unreachable BSP visibility area");

            int width = (count + 7) / 8;
            byte[] rows = visibility.Size == 0 ? [] : new byte[checked(count * width)];
            for (int area = 0; area < count; area++)
            {
                int leaf = leaves.At(area + 1);
                int contents = I(data, leaf);
                Check(contents < 0 && contents != -2, "Invalid BSP visibility area contents");
                int offset = I(data, leaf + 4);
                if (visibility.Size == 0)
                {
                    Check(offset == -1, "Missing BSP visibility data");
                    continue;
                }
                // Offsets are relative to lump 4 and may be shared. A zero byte starts
                // a run of empty bytes in this observer's row, never in the next row.
                for (int column = 0; column < width;)
                {
                    byte literal = data[visibility.At(offset++)];
                    if (literal != 0) rows[area * width + column++] = literal;
                    else
                    {
                        int run = data[visibility.At(offset++)];
                        Check(run > 0 && run <= width - column, "Invalid BSP visibility run");
                        column += run;
                    }
                }
            }
            return visibility.Size == 0 ? null : new(1, count, normals.ToArray(), links.ToArray(), rows);
        }

        public GoldVisibility Metric(float scale)
        {
            if (version != 1 || areaCount is <= 0 or >= 32768 ||
                children is not { Length: > 0 and <= 65536 } || children.Length % 2 != 0 ||
                planes?.Length != children.Length * 2 || bits?.Length != areaCount * ((areaCount + 7) / 8))
                throw new InvalidDataException("Invalid HELE visibility dimensions");
            var metric = (float[])planes.Clone();
            for (int i = 3; i < metric.Length; i += 4)
            {
                metric[i] *= scale;
                Check(float.IsFinite(metric[i]), "Invalid HELE visibility plane distance");
            }
            return this with { planes = metric };
        }
    }
}
