using System.Buffers.Binary;
using System.Globalization;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    // gameplay.htext stores model-local planes. A brush transform belongs to the scene.
    sealed record GoldCollisionHulls(int version, float[] planes, int[] children, int[] roots, float[] bounds)
    {
        // BSP hull order in the Steam 70 brush loader (hw.dll 1023f8fb..1023fa0b).
        // These boxes already use the Y-up basis. Their units change at scene cook time.
        static readonly float[] ReferenceBounds =
        [
            -16,-36,-16, 16,36,16,
            -32,-32,-32, 32,32,32,
            -16,-18,-16, 16,18,16
        ];

        static void Normal(float x, float y, float z) =>
            Check(x*x + y*y + z*z is > .99f and < 1.01f, "Invalid BSP clip plane normal");

        // A node can be shared by branches, hulls and models. Only a link back to the
        // current path is a cycle. Explicit exit markers avoid a recursive stack limit.
        static (List<int> Order, int[] Remap) Visit(int count, int[] heads, Func<int,int,int> child)
        {
            var order = new List<int>(count);
            var remap = new int[count];
            Array.Fill(remap,-1);
            var active = new bool[count];
            var stack = new Stack<int>();
            void Enter(int index)
            {
                Check(index >= -2 && index < count, "BSP clipnode index outside table");
                if (index >= 0) stack.Push(index);
            }
            foreach (int head in heads)
            {
                Enter(head);
                while (stack.TryPop(out int id))
                {
                    if (id < 0)
                    {
                        active[~id] = false;
                        continue;
                    }
                    Check(!active[id], "Cyclic BSP clipnodes");
                    if (remap[id] >= 0) continue;
                    remap[id] = order.Count;
                    order.Add(id);
                    active[id] = true;
                    stack.Push(~id);
                    Enter(child(id,1));
                    Enter(child(id,0));
                }
            }
            return (order,remap);
        }

        // Some non-solid water brushes have no compiled hulls. Their three equal
        // offsets can point just past the table, or at the next brush's first node.
        static HashSet<int> WaterModels(List<KeyValuePair<string,string>[]> entities)
        {
            var water = new HashSet<int>();
            var other = new HashSet<int>();
            foreach (var fields in entities)
            {
                string? Field(string key) => fields.FirstOrDefault(pair => pair.Key == key).Value;
                string? model = Field("model");
                if (model is not [ '*', .. ] ||
                    !int.TryParse(model.AsSpan(1),NumberStyles.None,CultureInfo.InvariantCulture,out int index) ||
                    index == 0) continue;
                if (Field("classname") == "func_water" && Field("skin") == "-3") water.Add(index);
                else other.Add(index);
            }
            water.ExceptWith(other);
            return water;
        }

        public static GoldCollisionHulls? Read(byte[] data, Lump models, Lump planeTable,
            Lump nodes, List<KeyValuePair<string,string>[]> entities)
        {
            if (nodes.Count == 0) return null;
            Check(nodes.Count <= 32768 && models.Count > 0, "Invalid BSP clipnode dimensions");
            // SV_HullPointContents sign-extends the child. A negative child is a
            // contents code. Liquids remain available separately in the fluid table.
            static int Link(int value) => value < 0 && value != -2 ? -1 : value;
            int Child(int id,int side) => Link(BinaryPrimitives.ReadInt16LittleEndian(
                data.AsSpan(nodes.At(id) + 4 + side*2)));

            var water = WaterModels(entities);
            var heads = new int[models.Count*3];
            for (int model = 0; model < models.Count; model++)
            {
                int start = models.At(model) + 40;
                int first = I(data,start);
                int next = model + 1 < models.Count ? I(data,models.At(model+1)+40) : nodes.Count;
                bool empty = first >= 0 && first <= nodes.Count && first == next && water.Contains(model) &&
                    I(data,start+4) == first && I(data,start+8) == first;
                for (int i = 0; i < 3; i++)
                    heads[model*3+i] = empty ? -1 : Link(I(data,start+i*4));
            }

            var (order,remap) = Visit(nodes.Count,heads,Child);
            int Map(int index) => index < 0 ? index : remap[index];
            var equations = new float[order.Count*4];
            var links = new int[order.Count*2];
            for (int i = 0; i < order.Count; i++)
            {
                int id = order[i];
                int plane = planeTable.At(I(data,nodes.At(id)));
                float x = F(data,plane), y = F(data,plane+4), z = F(data,plane+8);
                Normal(x,y,z);
                equations[4*i] = x;
                equations[4*i+1] = z;
                equations[4*i+2] = -y;
                equations[4*i+3] = -F(data,plane+12);
                links[2*i] = Map(Child(id,0));
                links[2*i+1] = Map(Child(id,1));
            }
            return new(1,equations,links,Array.ConvertAll(heads,Map),ReferenceBounds);
        }

        public GoldCollisionHulls Metric(float scale,int models)
        {
            if (version != 1 || models <= 0 || roots?.Length != 3*models ||
                children is not { Length: <= 65536 } || children.Length % 2 != 0 ||
                planes?.Length != 2*children.Length || bounds == null || !bounds.SequenceEqual(ReferenceBounds))
                throw new InvalidDataException("Invalid HELE collision hulls");
            int count = children.Length / 2;
            Check(Visit(count,roots,(id,side) => children[id*2+side]).Order.Count == count,
                "Unreachable HELE clipnode");
            float Distance(float value)
            {
                float metres = value*scale;
                Check(float.IsFinite(metres), "Nonfinite HELE hull distance");
                return metres;
            }
            var metric = (float[])planes.Clone();
            for (int i = 0; i < metric.Length; i += 4)
            {
                Normal(metric[i],metric[i+1],metric[i+2]);
                metric[i+3] = Distance(metric[i+3]);
            }
            return this with { planes = metric, bounds = Array.ConvertAll(bounds,Distance) };
        }
    }
}
