using System.Numerics;
using System.Text;
using helengine.demake.unreal3;

internal static partial class Program
{
    // A local prefab containing a mesh component and a level actor overriding its transform.
    static byte[] PlacedMesh536(bool clearMesh = false, int stackDepth = 0, float actorScale = 2,
        int componentParent = 2, int inheritedComponent = 6, int meshId = 4, bool duplicate = false,
        bool absolute = false, int overrideId = 8)
    {
        string[] classes = ["Level", "StaticMeshActor", "StaticMeshComponent", "StaticMesh", "Prefab", "Material"];
        string[] names = ["None", "Core", "Class", .. classes, "ObjectProperty", "StructProperty",
            "Vector", "Rotator", "Location", "Rotation", "DrawScale3D", "PrePivot", "Translation",
            "Scale", "Scale3D", "FloatProperty", "DrawScale", "BoolProperty", "HiddenGame", "CollideActors",
            "AbsoluteTranslation", "Scene", "Actor", "Component", "Mesh", "ActorTemplate", "ComponentTemplate", "Source",
            "Materials", "ArrayProperty", "Override"];
        int Index(string s) => Array.IndexOf(names, s) switch { -1 => throw new ArgumentException(s), var value => value };
        byte[] Body(int prefix, Action<BinaryWriter> fields)
        {
            using var body = new MemoryStream();
            using var w = new BinaryWriter(body);
            if (prefix == 32)
                foreach (int word in new[] { -2, -2, -1, -1, 0, stackDepth, -1, 0 }) w.Write(word);
            else w.Write(new byte[prefix]);
            fields(w);
            w.Write(0L);
            return body.ToArray();
        }
        void Name(BinaryWriter w, string s) { w.Write(Index(s)); w.Write(0); }
        void Tag(BinaryWriter w, string s, string type, int bytes)
        {
            Name(w, s); Name(w, type); w.Write(bytes); w.Write(0);
        }
        void Vector(BinaryWriter w, string s, float x, float y, float z)
        {
            Tag(w, s, "StructProperty", 12); Name(w, "Vector"); w.Write(x); w.Write(y); w.Write(z);
        }
        void Turn(BinaryWriter w)
        {
            Tag(w, "Rotation", "StructProperty", 12); Name(w, "Rotator"); w.Write(0); w.Write(16384); w.Write(0);
        }
        var actor = Body(32, w => {
            Tag(w, "StaticMeshComponent", "ObjectProperty", 4); w.Write(3);
            Vector(w, "Location", 10, 20, 30);
            if (duplicate) Vector(w, "Location", 1, 2, 3);
            Turn(w);
            Tag(w, "DrawScale", "FloatProperty", 4); w.Write(actorScale);
        });
        var component = Body(8, w => {
            if (clearMesh) { Tag(w, "StaticMesh", "ObjectProperty", 4); w.Write(0); }
            Vector(w, "Translation", 3, 4, 5);
            Tag(w, "HiddenGame", "BoolProperty", 0); w.Write(0);
            Tag(w, "Materials", "ArrayProperty", 12); w.Write(2); w.Write(0); w.Write(overrideId);
            if (absolute) { Tag(w, "AbsoluteTranslation", "BoolProperty", 0); w.Write(1); }
        });
        var prefab = Body(4, w => {
            Tag(w, "StaticMeshComponent", "ObjectProperty", 4); w.Write(6);
            Vector(w, "Location", -500, -500, -500);
            Vector(w, "DrawScale3D", 1, 2, 3);
            Vector(w, "PrePivot", 1, 1, 0);
        });
        var original = Body(8, w => {
            Tag(w, "StaticMesh", "ObjectProperty", 4); w.Write(meshId);
            Tag(w, "Scale", "FloatProperty", 4); w.Write(.5f);
            Vector(w, "Scale3D", 2, 1, 1);
            Turn(w);
            Tag(w, "HiddenGame", "BoolProperty", 0); w.Write(1);
            Tag(w, "CollideActors", "BoolProperty", 0); w.Write(0);
        });
        (int kind, int parent, string name, int template, byte[] data)[] rows = [
            (-1, 0, "Scene", 0, new byte[12]), (-2, 1, "Actor", 5, actor),
            (-3, componentParent, "Component", inheritedComponent, component), (-4, 0, "Mesh", 0, new byte[12]),
            (-2, 7, "ActorTemplate", 0, prefab), (-3, 5, "ComponentTemplate", 0, original),
            (-5, 0, "Source", 0, new byte[12]), (-6, 0, "Override", 0, new byte[12])];
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(new byte[109]);
        foreach (string name in names)
        {
            writer.Write(name.Length + 1);
            writer.Write(Encoding.Latin1.GetBytes(name + "\0"));
            writer.Write(0L);
        }
        int imports = (int)stream.Position;
        foreach (string kind in classes)
        {
            Name(writer, "Core"); Name(writer, "Class"); writer.Write(0); Name(writer, kind);
        }
        int exports = (int)stream.Position, start = exports + 72 * rows.Length, offset = start;
        foreach (var row in rows)
        {
            writer.Write(row.kind); writer.Write(0); writer.Write(row.parent); Name(writer, row.name);
            writer.Write(row.template); writer.Write(row.name == "Actor" ? 0x0200000000000000UL : 0UL);
            writer.Write(row.data.Length); writer.Write(offset); writer.Write(new byte[32]); offset += row.data.Length;
        }
        foreach (var row in rows) writer.Write(row.data);
        stream.Position = 0;
        writer.Write(PackageVersion.Tag); writer.Write(43 << 16 | 536); writer.Write(start);
        writer.Write(5); writer.Write("None\0"u8); writer.Write(0);
        foreach (int n in new[] { names.Length, 109, rows.Length, exports, classes.Length, imports, start }) writer.Write(n);
        stream.Position = 69; writer.Write(1);
        return stream.ToArray();
    }

    static void StaticMeshActor536()
    {
        StaticMeshInstance Read(byte[] data, int id = 2) =>
            StaticMeshInstances.ReadActor(new PropertyPackage("Synthetic.me1", data), id);
        var row = Read(PlacedMesh536());
        Require(row is { ActorId: 2, ComponentId: 3, MeshId: 4, Slot: 0, HiddenGame: false, CollideActors: false },
            "Placed mesh retains local identity and explicit false");
        Require(Vector3.Distance(Vector3.Transform(Vector3.Zero, row.ComponentToWorld), new(-2, 24, 60)) < .0001f,
            "Pivot subtraction before nonuniform actor scale");
        Require(Vector3.Distance(Vector3.Transform(Vector3.UnitX, row.ComponentToWorld), new(-6, 24, 60)) < .0001f,
            "Nested component rotation and scale applied once");
        Require(Read(PlacedMesh536(clearMesh: true)).MeshId == 0, "Explicit null mesh clears inherited reference");
        Require(row.Materials.SequenceEqual([0, 8]), "Material slot order and explicit mesh fallback");
        Reject(() => Read(PlacedMesh536(overrideId: 9)), "Out-of-range override");
        Reject(() => Read(PlacedMesh536(), 5), "Prefab is not a placed instance");
        Reject(() => Read(PlacedMesh536(stackDepth: 1)), "Nonempty state stack");
        Reject(() => Read(PlacedMesh536(componentParent: 5)), "Foreign component");
        Reject(() => Read(PlacedMesh536(inheritedComponent: 3)), "Cyclic component archetype");
        Reject(() => Read(PlacedMesh536(meshId: 1)), "Expected a static mesh export");
        Reject(() => Read(PlacedMesh536(duplicate: true)), "Duplicate position");
        Reject(() => Read(PlacedMesh536(actorScale: 0)), "Singular actor transform");
        Reject(() => Read(PlacedMesh536(actorScale: float.NaN)), "Nonfinite actor transform");
        Reject(() => Read(PlacedMesh536(absolute: true)), "Absolute component transform");
        Reject(() => Read(TextureFixture536(490, 9), 1), "Different cooked revision");
    }
}
