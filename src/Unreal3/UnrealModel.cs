using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

/// <summary>Indices refer to the model's original arrays. Plane uses dot(N,position) = W.</summary>
public readonly record struct BspNode(Vector4 Plane,int VertexStart,int VertexCount,int Surface,
    int Back,int Front,int Coplanar,byte Flags);
public readonly record struct BspSurface(int Material,uint Flags,int Base,int Normal,int U,int V,Vector4 Plane);
public readonly record struct BspVertex(int Point,int Side);
public readonly record struct BspTriangle(int A,int B,int C,int Surface,int Node);

/// <summary>Read the geometry prefix of a cooked UE3 Model. No component transforms or
/// visibility/collision decisions are applied. UnparsedTail begins after the vertex pool.</summary>
public sealed class UnrealModel
{
    public Vector3[] Points { get; }
    public Vector3[] Vectors { get; }
    public BspNode[] Nodes { get; }
    public BspSurface[] Surfaces { get; }
    public BspVertex[] Vertices { get; }
    public ReadOnlyMemory<byte> UnparsedTail { get; }
    public int ExportId { get; }

    public static UnrealModel Read(PropertyPackage package,int exportId)
    {
        ArgumentNullException.ThrowIfNull(package);
        if(exportId<1 || exportId>package.Table.Exports.Length || package.Table.Exports[exportId-1].Kind!="Model")
            throw new InvalidDataException("Expected a local UE3 Model export.");
        return new(package.Version,package.ReadTagged(exportId,4).NativeTail,exportId,
            package.Table.Imports.Length,package.Table.Exports.Length);
    }

    internal UnrealModel(PackageVersion version,ReadOnlyMemory<byte> native,int id,int imports,int exports)
    {
        var stride=version switch {
            (576,21,false)=>56,
            (801,30,false) or (887,41,false)=>60,
            _=>throw new InvalidDataException("Unsupported Model profile "+version)
        };
        ExportId=id;
        var reader=new Cursor(native.Span);
        reader.Skip(28); // FBoxSphereBounds
        Vectors=reader.Triples();
        Points=reader.Triples();
        Nodes=new BspNode[reader.Array(64)];
        for(int i=0;i<Nodes.Length;i++)
        {
            var p=reader.Take(64);
            Nodes[i]=new(Plane(p),Int(p,16),p[54],Int(p,20),Int(p,36),Int(p,40),Int(p,44),p[55]);
        }
        if(reader.Integer()!=id)throw new InvalidDataException("Unexpected BSP model owner.");
        Surfaces=new BspSurface[reader.Count(stride)];
        for(int i=0;i<Surfaces.Length;i++)
        {
            var p=reader.Take(stride);
            var s=new BspSurface(Int(p,0),unchecked((uint)Int(p,4)),Int(p,8),Int(p,12),Int(p,16),Int(p,20),Plane(p[32..]));
            if(s.Material < -imports || s.Material>exports || !Index(s.Base,Points.Length) ||
                !Index(s.Normal,Vectors.Length) || !Index(s.U,Vectors.Length) || !Index(s.V,Vectors.Length))
                throw new InvalidDataException($"Invalid Model surface {i} reference.");
            Surfaces[i]=s;
        }
        Vertices=new BspVertex[reader.Array(24)];
        for(int i=0;i<Vertices.Length;i++)
        {
            var p=reader.Take(24);
            Vertices[i]=new(Int(p,0),Int(p,4));
        }
        UnparsedTail=native[reader.Offset..];
        bool Child(int child)=>child==-1 || Index(child,Nodes.Length);
        foreach(var n in Nodes)
        {
            if(n.VertexStart<0 || n.VertexStart>Vertices.Length-n.VertexCount || !Index(n.Surface,Surfaces.Length)
                || !Child(n.Back) || !Child(n.Front) || !Child(n.Coplanar))
                throw new InvalidDataException($"Invalid Model node references in export {id}.");
            // Unused pool entries may still carry superseded point indices in cooked levels.
            for(int j=0;j<n.VertexCount;j++)
                if(!Index(Vertices[n.VertexStart+j].Point,Points.Length))
                    throw new InvalidDataException($"Invalid Model point at vertex {n.VertexStart+j}.");
        }
    }

    /// <summary>Triangulate convex BSP node polygons in serialized order. Point and surface
    /// indices are zero based. Triangle strip or source mesh assumptions are unnecessary.</summary>
    public IEnumerable<BspTriangle> Triangles()
    {
        for(int i=0;i<Nodes.Length;i++)
        {
            var n=Nodes[i];
            int first=n.VertexStart;
            for(int j=2;j<n.VertexCount;j++)
                yield return new(Vertices[first].Point,Vertices[first+j-1].Point,Vertices[first+j].Point,n.Surface,i);
        }
    }

    static bool Index(int index,int count)=>(uint)index<(uint)count;
    static int Int(ReadOnlySpan<byte> p,int offset)=>BinaryPrimitives.ReadInt32LittleEndian(p[offset..]);
    static float Scalar(ReadOnlySpan<byte> p,int offset)
    {
        float value=BinaryPrimitives.ReadSingleLittleEndian(p[offset..]);
        return float.IsFinite(value) ? value : throw new InvalidDataException("Non-finite Model coordinate.");
    }
    static Vector4 Plane(ReadOnlySpan<byte> p)=>new(Scalar(p,0),Scalar(p,4),Scalar(p,8),Scalar(p,12));

    ref struct Cursor(ReadOnlySpan<byte> bytes)
    {
        readonly ReadOnlySpan<byte> data=bytes;
        internal int Offset { get; private set; }
        internal ReadOnlySpan<byte> Take(int size)
        {
            if(size<0 || size>data.Length-Offset)throw new InvalidDataException("Model overruns its export.");
            var p=data.Slice(Offset,size);
            Offset+=size;
            return p;
        }
        internal void Skip(int n)=>Take(n);
        internal int Integer()=>Int(Take(4),0);
        internal int Count(int width)
        {
            int n=Integer();
            if(n<0 || (long)n*width>data.Length-Offset)
                throw new InvalidDataException("Unsupported or truncated Model array.");
            return n;
        }
        internal int Array(int width)
        {
            int actual=Integer();
            if(actual!=width)throw new InvalidDataException($"Model at {Offset-4} needs stride {width}, got {actual}.");
            return Count(width);
        }
        internal Vector3[] Triples()
        {
            var a=new Vector3[Array(12)];
            for(int i=0;i<a.Length;i++)
            {
                var p=Take(12);
                a[i]=new(Scalar(p,0),Scalar(p,4),Scalar(p,8));
            }
            return a;
        }
    }
}
