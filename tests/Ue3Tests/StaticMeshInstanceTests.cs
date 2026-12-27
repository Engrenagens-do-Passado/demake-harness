using System.Buffers.Binary;
using System.Numerics;
using helengine.demake.unreal3;

internal static partial class Program
{
    static void CollectionInstances()
    {
        var array = new byte[16];
        void Word(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(array.AsSpan(offset), value);
        Word(0, 3);
        Word(4, 523);
        Word(12, 525);
        Require(StaticMeshInstances.HasMatrixTail(new(576,21,false)), "576 collection matrix tail");
        Require(!StaticMeshInstances.HasMatrixTail(new(887,41,false)), "887 collection component transforms");
        bool tail801 = StaticMeshInstances.HasMatrixTail(new(801,30,false));
        Require(tail801 && StaticMeshInstances.References(array, 192, tail801).SequenceEqual([523,0,525]),
            "801 native matrices include the empty component slot");
        Reject(() => StaticMeshInstances.References(array,128,tail801), "801 rejects omitted matrix slot");
        Reject(() => StaticMeshInstances.References(array,0,tail801), "801 rejects absent matrix data");
        Reject(() => StaticMeshInstances.HasMatrixTail(new(801,31,false)), "801 unsupported licensee");
        Reject(() => StaticMeshInstances.HasMatrixTail(new(801,30,true)), "801 unsupported endianness");
        Require(StaticMeshInstances.References(array, 192, true).SequenceEqual([523, 0, 525]),
            "576 null component keeps its native matrix slot");
        Require(StaticMeshInstances.References(array, 0, false).SequenceEqual([523, 0, 525]),
            "887 component transforms are stored in the component");
        Reject(() => StaticMeshInstances.References(array, 191, true), "Short collection matrix tail");
        Reject(() => StaticMeshInstances.References(array, 192, false), "Unexpected 887 native tail");
        Reject(() => StaticMeshInstances.References(array[..15], 0, false), "Truncated reference");
        Word(0, int.MaxValue);
        Reject(() => StaticMeshInstances.References(array, 0, false), "Reference count overflow");

        byte[] data = new byte[64];
        void Element(int i, float value) => BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 4), value);
        Element(1, 1);
        Element(4, -1);
        Element(10, 1);
        Element(12, 11);
        Element(13, -12);
        Element(14, 13);
        Element(15, 1);
        var transform = StaticMeshInstances.Matrix(data);
        var placed = new StaticMeshInstance(1, 2, 3, 4, transform) { Scale = 2, Scale3D = new(3, 4, 5) };
        Require(Vector3.Transform(Vector3.One, placed.ComponentToWorld) == new Vector3(3, -6, 23),
            "Apply Scale and Scale3D in local axes before native rotation and translation");
        Reject(() => StaticMeshInstances.Matrix(data[..63]), "Truncated native transform");
        Element(3, 1);
        Reject(() => StaticMeshInstances.Matrix(data), "Perspective transform");
        Element(3, 0);
        Element(12, float.NaN);
        Reject(() => StaticMeshInstances.Matrix(data), "Nonfinite translation");

        static PropertyTag Tag(string name, string kind, byte[] raw) =>
            new(new(0,0,name), new(0,0,"StructProperty"), 0, raw.Length,
                new(0,0,kind), null, 0, 0, default, raw, null);
        static Matrix4x4 Pose(params PropertyTag[] fields) =>
            StaticMeshInstances.Pose(new TaggedProperties(0, 0, 0, fields, default));
        Require(Pose() == Matrix4x4.Identity, "Default pose");
        Element(12, 11);
        var translation = Tag("Translation", "Vector", data[48..60]);
        var angles = new byte[12];
        var rotation = Tag("Rotation", "Rotator", angles);
        BinaryPrimitives.WriteInt32LittleEndian(angles.AsSpan(4), 16384);
        Require(Vector3.Distance(Vector3.Transform(Vector3.UnitX, Pose(translation, rotation)),
            new(11,-11,13)) < 1e-5f, "Positive yaw in Unreal rotator units");
        BinaryPrimitives.WriteInt32LittleEndian(angles, 16384);
        Require(Vector3.Distance(Vector3.Transform(Vector3.UnitX, Pose(rotation)), Vector3.UnitZ) < 1e-5f,
            "Pitch before yaw");
        BinaryPrimitives.WriteInt32LittleEndian(angles.AsSpan(8), -32768);
        Require(Vector3.Distance(Vector3.Transform(Vector3.UnitY, Pose(rotation)), Vector3.UnitX) < 1e-5f,
            "Signed roll before pitch and yaw");
        Reject(() => Pose(rotation, rotation), "Ambiguous rotation");
        Reject(() => Pose(Tag("Translation", "Rotator", angles)), "Wrong translation type");
        Reject(() => Pose(Tag("Rotation", "Rotator", angles[..11])), "Truncated rotation");
    }
}
