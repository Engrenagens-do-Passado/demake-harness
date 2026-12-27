using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

/// <summary>Full side lengths. Transform maps from box-local to source mesh space.</summary>
public sealed record BodyBox(Matrix4x4 Transform,Vector3 Size,bool Disabled)
{
    public Vector3 Corner(int index)
    {
        if((uint)index>=8)throw new ArgumentOutOfRangeException(nameof(index));
        var p=new Vector3((index&1)==0?-Size.X:Size.X,(index&2)==0?-Size.Y:Size.Y,(index&4)==0?-Size.Z:Size.Z);
        return Vector3.Transform(p*.5f,Transform);
    }
}

/// <summary>Source mesh coordinates and original face order. A vertex cloud may have no cooked faces.</summary>
public sealed record BodyConvex(Vector3[] Vertices,int[] Indices,bool Disabled);

/// <summary>Tagged RB_BodySetup.AggGeom. Disabled is bNoRBCollision only. The caller decides
/// which shapes to use, resolves actor and component flags and applies the instance transform.
/// Uninterpreted lists other aggregate fields, including additional shape arrays.</summary>
public sealed record BodyGeometry(BodyBox[] Boxes,BodyConvex[] Convexes,string[] Uninterpreted)
{
    const TaggedStructInterpretation Tagged=TaggedStructInterpretation.ConfirmedTaggedProperties;

    public static BodyGeometry Read(PropertyPackage package,int exportId)
    {
        ArgumentNullException.ThrowIfNull(package);
        if(package.Version is not ((536,43,false) or (576,21,false))||
           exportId<1||exportId>package.Table.Exports.Length||package.Table.Exports[exportId-1].Kind!="RB_BodySetup")
            throw new InvalidDataException("Expected PC 536/43 or 576/21 RB_BodySetup.");
        var agg=Find(package.ReadTagged(exportId,4),"AggGeom");
        if(agg==null)return new([],[],[]);
        return ReadFields(package,exportId,agg);
    }

    internal static BodyGeometry ReadFields(PropertyPackage package,int exportId,PropertyTag agg)
    {
        if(agg.StructType is not { Text:"KAggregateGeom",Number:0 })throw new InvalidDataException("Unknown AggGeom schema.");
        var fields=TaggedPropertyValueReader.ReadTaggedStruct(package,exportId,agg,Tagged);
        TaggedProperties[] Rows(string name)=>Find(fields,name) is {} array?
            TaggedPropertyValueReader.ReadTaggedStructArray(package,exportId,array,Tagged):[];
        return new(Rows("BoxElems").Select(Box).ToArray(),Rows("ConvexElems").Select(Convex).ToArray(),
            fields.Items.Where(t=>t.Name.Text is not ("BoxElems" or "ConvexElems")).Select(t=>t.Name.Text).ToArray());
    }

    static PropertyTag? Find(TaggedProperties properties,string field)
    {
        var items=properties.Items.Where(t=>t.Name.Text==field).ToArray();
        return items switch
        {
            []=>null,
            [{ArrayIndex:0,Name.Number:0} t]=>t,
            _=>throw new InvalidDataException($"Ambiguous body field {field}")
        };
    }
    static bool Disabled(TaggedProperties row)=>Find(row,"bNoRBCollision") switch
    {
        null=>false, {Value:bool value}=>value, _=>throw new InvalidDataException("Invalid bNoRBCollision")
    };

    static BodyBox Box(TaggedProperties row)
    {
        var tm=Find(row,"TM");
        if(tm?.StructType is not {Text:"Matrix",Number:0})throw new InvalidDataException("Expected KBoxElem matrix");
        float Length(string axis)=>Find(row,axis)?.Value is float value?value:
            throw new InvalidDataException("Missing KBoxElem length "+axis);
        return ReadBox(tm.RawValue.Span,new(Length("X"),Length("Y"),Length("Z")),Disabled(row));
    }

    static float Float(ReadOnlySpan<byte> data)
    {
        float f=BinaryPrimitives.ReadSingleLittleEndian(data);
        return float.IsFinite(f)?f:throw new InvalidDataException("Non-finite body coordinate.");
    }

    internal static BodyBox ReadBox(ReadOnlySpan<byte> raw,Vector3 size,bool disabled)
    {
        if(raw.Length!=64||size.X<=0||size.Y<=0||size.Z<=0||!float.IsFinite(size.LengthSquared()))
            throw new InvalidDataException("Invalid KBoxElem size or transform.");
        // Both profiles serialize each FPlane as W then its inherited FVector (X,Y,Z).
        // System.Numerics stores row vectors with the homogeneous component last.
        Span<float> m=stackalloc float[16];
        for(int i=0;i<m.Length;i++)m[i]=Float(raw[(4*i)..]);
        if(m[0]!=0||m[4]!=0||m[8]!=0||m[12]!=1)
            throw new InvalidDataException("Expected affine KBoxElem matrix.");
        var tm=new Matrix4x4(m[1],m[2],m[3],m[0],m[5],m[6],m[7],m[4],m[9],m[10],m[11],m[8],m[13],m[14],m[15],m[12]);
        float determinant=tm.GetDeterminant();
        if(!float.IsFinite(determinant)||determinant==0)throw new InvalidDataException("Singular KBoxElem matrix.");
        return new(tm,size,disabled);
    }

    static BodyConvex Convex(TaggedProperties row)
    {
        ReadOnlySpan<byte> Array(string field)=>Find(row,field) is {Type.Text:"ArrayProperty"} t?
            t.RawValue.Span:throw new InvalidDataException("Missing convex array "+field);
        return ReadConvex(Array("VertexData"),Array("FaceTriData"),Disabled(row));
    }

    internal static BodyConvex ReadConvex(ReadOnlySpan<byte> xyz,ReadOnlySpan<byte> faces,bool disabled)
    {
        static int Count(ReadOnlySpan<byte> raw,int stride)
        {
            if(raw.Length<4)throw new InvalidDataException("Missing convex array count.");
            int n=BinaryPrimitives.ReadInt32LittleEndian(raw);
            if((long)n*stride!=raw.Length-4)throw new InvalidDataException("Convex array length.");
            return n;
        }
        int n=Count(xyz,12),k=Count(faces,4);
        if(n==0||k%3!=0)throw new InvalidDataException("Expected convex triangles.");
        var vertices=new Vector3[n];
        var indices=new int[k];
        for(int i=0;i<n;i++)
        {
            var p=xyz[(4+i*12)..];
            vertices[i]=new(Float(p),Float(p[4..]),Float(p[8..]));
        }
        for(int i=0;i<k;i++)
        {
            int j=BinaryPrimitives.ReadInt32LittleEndian(faces[(4+i*4)..]);
            if((uint)j>=vertices.Length)throw new InvalidDataException("Invalid convex vertex index.");
            indices[i]=j;
        }
        return new(vertices,indices,disabled);
    }
}
