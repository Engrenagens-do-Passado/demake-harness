using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

/// <summary>Source units, XYZ row vectors, zero-based collection slot. MeshId is signed and zero means unresolved.
/// LocalToWorld excludes the component scale tags. ComponentToWorld includes them once.</summary>
public sealed record StaticMeshInstance(int ActorId,int Slot,int ComponentId,int MeshId,Matrix4x4 LocalToWorld)
{
    public float Scale { get; init; } = 1;
    public Vector3 Scale3D { get; init; } = Vector3.One;
    public bool HiddenGame { get; init; }
    public bool? CollideActors { get; init; }
    /// <summary>Component overrides in original section order. Zero falls back to the mesh material.</summary>
    public IReadOnlyList<int> Materials { get; init; } = Array.Empty<int>();
    public Matrix4x4 ComponentToWorld => Matrix4x4.CreateScale(Scale3D * Scale) * LocalToWorld;
}

/// <summary>Cooked collection actors only. No implicit external package loading or archetype resolution.</summary>
public static partial class StaticMeshInstances
{
    public static StaticMeshInstance[] ReadCollection(PropertyPackage package,int actorId)
    {
        ArgumentNullException.ThrowIfNull(package);
        bool matrices = HasMatrixTail(package.Version);
        var table = package.Table;
        var actor = Export(table,actorId,"StaticMeshCollectionActor");
        Export(table,actor.Parent,"Level");
        var tags = package.ReadTagged(actorId,4);
        var array = Field(tags,"StaticMeshComponents","ArrayProperty")
            ?? throw new InvalidDataException("Missing StaticMeshComponents");
        var ids = References(array.RawValue.Span,tags.NativeTail.Length,matrices);
        var result = new StaticMeshInstance[ids.Length];
        for (int slot=0;slot<ids.Length;slot++)
        {
            int id = ids[slot];
            if (id==0)
            {
                result[slot] = new(actorId,slot,0,0,default);
                continue;
            }
            var component = Export(table,id,"StaticMeshComponent");
            if (component.Parent!=actorId) throw new InvalidDataException($"Foreign component #{id} in actor #{actorId}");
            var fields = package.ReadTagged(id,8);
            int mesh = (Field(fields,"StaticMesh","ObjectProperty")?.Value as NativeObjectReference)?.Index ?? 0;
            if (mesh>0) Export(table,mesh,"StaticMesh");
            if (mesh<0 && table.Imports[-mesh-1].Kind!="StaticMesh")
                throw new InvalidDataException($"Invalid mesh import {mesh}");
            var pose = matrices ? Matrix(tags.NativeTail.Span.Slice(64*slot,64)) : Pose(fields);
            result[slot] = new(actorId,slot,id,mesh,pose)
            {
                Scale = (float?)Field(fields,"Scale","FloatProperty")?.Value ?? 1,
                Scale3D = Vector(fields,"Scale3D",Vector3.One),
                Materials = MaterialReferences(fields,table),
                HiddenGame = (bool?)Field(fields,"HiddenGame","BoolProperty")?.Value ?? false,
                CollideActors = (bool?)Field(fields,"CollideActors","BoolProperty")?.Value
            };
            Validate(result[slot].ComponentToWorld);
        }
        return result;
    }

    internal static bool HasMatrixTail(PackageVersion version) => version switch
    {
        (576,21,false) or (801,30,false) => true,
        (887,41,false) => false,
        _ => throw new InvalidDataException("Unsupported collection revision " + version)
    };

    static IReadOnlyList<int> MaterialReferences(TaggedProperties fields,PackageTable table)
    {
        var array = Field(fields,"Materials","ArrayProperty");
        if (array==null) return Array.Empty<int>();
        int[] references = References(array.RawValue.Span,0,false);
        foreach (int id in references)
            if (id < -table.Imports.Length || id > table.Exports.Length)
                throw new InvalidDataException($"Invalid component material reference {id}");
        return Array.AsReadOnly(references);
    }

    internal static int[] References(ReadOnlySpan<byte> values,int tailBytes,bool matrices)
    {
        if (values.Length<4) throw new InvalidDataException("Missing component count");
        int count = BinaryPrimitives.ReadInt32LittleEndian(values);
        if (count<0 || values.Length!=4+4L*count || tailBytes!=(matrices ? 64L*count : 0))
            throw new InvalidDataException("Collection count, references and matrix data disagree");
        int[] ids = new int[count];
        for (int i=0;i<count;i++) ids[i] = BinaryPrimitives.ReadInt32LittleEndian(values[(4+i*4)..]);
        return ids;
    }

    static PackageTable.Export Export(PackageTable table,int id,string kind)
    {
        if (id<=0 || id>table.Exports.Length || table.Exports[id-1].Kind!=kind)
            throw new InvalidDataException($"Expected {kind} at export #{id}");
        return table.Exports[id-1];
    }

    static PropertyTag? Field(TaggedProperties tags,string name,string type)
    {
        PropertyTag? result=null;
        foreach (var item in tags.Items)
        {
            if (item.Name.Text!=name) continue;
            if (result!=null || item.ArrayIndex!=0 || item.Type.Text!=type)
                throw new InvalidDataException($"Ambiguous or invalid {name}");
            result=item;
        }
        return result;
    }

    static Vector3 Vector(TaggedProperties tags,string name,Vector3 fallback)
    {
        var field = Field(tags,name,"StructProperty");
        if (field==null) return fallback;
        if (field.StructType?.Text!="Vector" || field.RawValue.Length!=12)
            throw new InvalidDataException("Invalid "+name);
        var bytes = field.RawValue.Span;
        return new(BinaryPrimitives.ReadSingleLittleEndian(bytes),BinaryPrimitives.ReadSingleLittleEndian(bytes[4..]),
            BinaryPrimitives.ReadSingleLittleEndian(bytes[8..]));
    }

    // Equivalent row-vector order to Engrenagens campaign_instances._rotation.
    internal static Matrix4x4 Pose(TaggedProperties fields)
    {
        var translation = Vector(fields,"Translation",Vector3.Zero);
        var rotation = Field(fields,"Rotation","StructProperty");
        if (rotation==null) return Matrix4x4.CreateTranslation(translation);
        if (rotation.StructType?.Text!="Rotator" || rotation.RawValue.Length!=12)
            throw new InvalidDataException("Invalid component Rotation");
        var angles = rotation.RawValue.Span;
        static float Radians(ReadOnlySpan<byte> data) =>
            BinaryPrimitives.ReadInt32LittleEndian(data) % 65536 * (MathF.PI/32768);
        return Matrix4x4.CreateRotationX(-Radians(angles[8..])) *
               Matrix4x4.CreateRotationY(-Radians(angles)) *
               Matrix4x4.CreateRotationZ(Radians(angles[4..])) *
               Matrix4x4.CreateTranslation(translation);
    }

    internal static Matrix4x4 Matrix(ReadOnlySpan<byte> data)
    {
        if (data.Length!=64) throw new InvalidDataException("Truncated collection matrix");
        Span<float> f = stackalloc float[16];
        for (int i=0;i<16;i++) f[i]=BinaryPrimitives.ReadSingleLittleEndian(data[(4*i)..]);
        var matrix = new Matrix4x4(f[0],f[1],f[2],f[3],f[4],f[5],f[6],f[7],f[8],f[9],f[10],f[11],f[12],f[13],f[14],f[15]);
        Validate(matrix);
        return matrix;
    }

    static void Validate(Matrix4x4 matrix)
    {
        if (matrix.M14!=0 || matrix.M24!=0 || matrix.M34!=0 || matrix.M44!=1 ||
            !float.IsFinite(matrix.M41) || !float.IsFinite(matrix.M42) || !float.IsFinite(matrix.M43) ||
            !float.IsFinite(matrix.GetDeterminant()))
            throw new InvalidDataException("Expected a finite affine transform");
    }
}
