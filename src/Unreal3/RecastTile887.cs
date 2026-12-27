using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

/// <summary>Surface only. Neighbors are local, zero based, -1 at a boundary. Source coordinates in UE units.</summary>
public sealed record RecastPolygon887(int[] Vertices,int[] Neighbors,int Flags,int Area);
public sealed record RecastTile887(Vector3[] Points,RecastPolygon887[] Polygons,int OffMeshCount)
{
    public static RecastTile887 Read(PropertyPackage package,int id)
    {
        if(package.Version is not (887,41,false)||id<1||id>package.Table.Exports.Length||
           package.Table.Exports[id-1].Kind!="RecastActor")throw new InvalidDataException("Expected a PC 887/41 RecastActor.");
        var tail=package.ReadTagged(id,26).NativeTail.Span;
        if(tail.Length<10||Word(tail,0)!=1501||Int(tail,2)!=1||Int(tail,6)<96||Int(tail,6)>tail.Length-10)
            throw new InvalidDataException("Expected a single serialized navigation tile.");
        return Decode(tail.Slice(10,Int(tail,6)));
    }
    static int Int(ReadOnlySpan<byte> data,int offset)=>BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
    static int Word(ReadOnlySpan<byte> data,int offset)=>BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
    static float F(ReadOnlySpan<byte> data,int offset)=>BinaryPrimitives.ReadSingleLittleEndian(data[offset..]);

    internal static RecastTile887 Decode(ReadOnlySpan<byte> data)
    {
        if(data.Length<96||Int(data,0)!=0x444e4156||Int(data,4)!=4)
            throw new InvalidDataException("Expected Detour version 4.");
        int total=Int(data,20),vertices=Int(data,24),links=Int(data,28),details=Int(data,32),
            extra=Int(data,36),triangles=Int(data,40),tree=Int(data,44),jumps=Int(data,48),ground=Int(data,52);
        if(total is <1 or >32767||vertices is <3 or >65535||links<0||details<1||extra<0||triangles<0||
           tree<0||jumps<0||ground!=total-jumps||ground!=details||
           96L+vertices*12L+total*32L+links*12L+details*8L+extra*12L+triangles*4L+tree*16L+jumps*32L!=data.Length)
            throw new InvalidDataException("Invalid navigation tile counts.");
        var points=new Vector3[vertices];
        for(int i=0;i<vertices;i++)
        {
            int offset=96+12*i;
            var p=new Vector3(-F(data,offset),-F(data,offset+8),F(data,offset+4));
            if(!float.IsFinite(p.LengthSquared()))throw new InvalidDataException("Invalid navigation point.");
            points[i]=p;
        }
        var polys=new RecastPolygon887[ground];
        for(int i=0;i<ground;i++)
        {
            int offset=96+12*vertices+32*i;
            int count=data[offset+30],area=data[offset+31];
            if(count is <3 or >6||area>=64)throw new InvalidDataException("Invalid surface polygon.");
            var ids=new int[count];var neighbors=new int[count];
            for(int j=0;j<count;j++)
            {
                int vertex=Word(data,offset+4+2*j),neighbor=Word(data,offset+16+2*j)-1;
                if(vertex>=vertices||neighbor>=ground||neighbor==i||Array.IndexOf(ids,vertex,0,j)>=0)
                    throw new InvalidDataException("Invalid vertex or non-local portal.");
                ids[j]=vertex;
                neighbors[j]=neighbor;
            }
            polys[i]=new(ids,neighbors,Word(data,offset+28),area);
        }
        for(int i=0;i<ground;i++)
        {
            var s=polys[i];
            for(int j=0;j<s.Neighbors.Length;j++)
            {
                int next=s.Neighbors[j];
                if(next<0)continue;
                var t=polys[next];
                int k=Array.IndexOf(t.Vertices,s.Vertices[(j+1)%s.Vertices.Length]);
                if(k<0||t.Neighbors[k]!=i||t.Vertices[(k+1)%t.Vertices.Length]!=s.Vertices[j])
                    throw new InvalidDataException("Nonreciprocal surface portal.");
            }
        }
        return new(points,polys,jumps);
    }
}
