using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

/// <summary>The original 32-byte element record. Only material and primary-index range are interpreted.</summary>
public sealed record StaticMeshSection(int Material,int FirstIndex,int Triangles,ReadOnlyMemory<byte> RawRecord);

/// <summary>Original source-space streams of render LOD0. No axis map, winding change, normalization, vertex removal or UV replacement.</summary>
public sealed class StaticMeshLod {
    public int Index=>0;
    public int Vertices {get;}
    public int RenderPrefixVertices {get;}
    public int UvSets {get;}
    public int VertexStride {get;}
    public bool FullPrecisionUv {get;}
    public StaticMeshSection[] Sections {get;}
    public ReadOnlyMemory<ushort> Indices {get;}
    public ReadOnlyMemory<byte> PositionBytes {get;}
    public ReadOnlyMemory<byte> AttributeBytes {get;}
    public ReadOnlyMemory<byte> IndexBytes {get;}
    public ReadOnlyMemory<byte> NativeBytes {get;}
    /// <summary>Bytes after primary indices, including any further LODs or unparsed trailing streams. Not interpreted.</summary>
    public ReadOnlyMemory<byte> UnparsedNativeTail {get;}
    /// <summary>Raw collision/prefix and first-LOD header bytes remain available through NativeBytes.</summary>
    public int ParsedThrough {get;}
    public int Triangles=>Indices.Length/3;

    internal StaticMeshLod(ReadOnlyMemory<byte> data,int vertices,int prefix,int sets,int stride,bool full,
        StaticMeshSection[] sections,ushort[] indices,int positions,int attributes,int primaryIndices,int end) {
        NativeBytes=data;Vertices=vertices;RenderPrefixVertices=prefix;UvSets=sets;VertexStride=stride;FullPrecisionUv=full;
        Sections=sections;Indices=indices;PositionBytes=data.Slice(positions,vertices*12);
        AttributeBytes=data.Slice(attributes,vertices*stride);IndexBytes=data.Slice(primaryIndices,indices.Length*2);
        ParsedThrough=end;UnparsedNativeTail=data[end..];
    }
    void Vertex(int vertex){if((uint)vertex>=Vertices)throw new ArgumentOutOfRangeException(nameof(vertex));}
    public Vector3 Position(int vertex) {
        Vertex(vertex);var data=PositionBytes.Span[(vertex*12)..];
        return new(F(data,0),F(data,4),F(data,8));
    }
    public Vector3 PackedNormalZ(int vertex) {
        Vertex(vertex);var data=AttributeBytes.Span[(vertex*VertexStride+4)..];
        return new(data[0]/127.5f-1,data[1]/127.5f-1,data[2]/127.5f-1);
    }
    public Vector2 Uv(int vertex,int set=0) {
        Vertex(vertex);if((uint)set>=UvSets)throw new ArgumentOutOfRangeException(nameof(set));
        var data=AttributeBytes.Span[(vertex*VertexStride+12+set*(FullPrecisionUv?8:4))..];
        return FullPrecisionUv?new(F(data,0),F(data,4)):new((float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(data)),
            (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(data[2..])));
    }
    public ReadOnlyMemory<byte> VertexChannels(int vertex) {Vertex(vertex);return AttributeBytes.Slice(vertex*VertexStride,VertexStride);}
    static float F(ReadOnlySpan<byte> bytes,int offset)=>BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]));

    /// <summary>Verified490/9 little-endian layout only. Reads primary streams of LOD0; preserves the complete native tail.</summary>
    internal static StaticMeshLod Read(ReadOnlyMemory<byte> data) {
        void Need(int at,long count){if(at<0||count<0||at+count>data.Length)throw new InvalidDataException("StaticMesh boundary at "+at);}
        int I(int at){Need(at,4);return BinaryPrimitives.ReadInt32LittleEndian(data.Span[at..]);}
        int End(int at,int header,int count,int width){if(count<0)throw new InvalidDataException("Negative StaticMesh count.");Need(at,header+(long)count*width);return checked(at+header+count*width);}
        int pos=End(40,0,I(36),32);pos=End(pos,8,I(pos+4),8);
        int sectionCount=I(pos+24),firstSection=pos+28;pos=End(pos,28,sectionCount,32);
        var sections=new StaticMeshSection[sectionCount];
        for(int i=0;i<sectionCount;i++){int at=firstSection+32*i;sections[i]=new(I(at),I(at+16),I(at+20),data.Slice(at,32));}
        int count=I(pos+4),positions=pos+16;
        if(count<=0||I(pos)!=12||I(pos+12)!=count)throw new InvalidDataException("Invalid StaticMesh position stream.");
        pos=End(pos,16,count,12);
        int sets=I(pos),stride=I(pos+4),full=I(pos+12);
        if(sets is <1 or >8||full is not (0 or 1)||stride!=12+sets*(full==1?8:4)||I(pos+8)!=count||I(pos+16)!=stride||I(pos+20)!=count)
            throw new InvalidDataException("Unsupported StaticMesh attribute layout.");
        int attributes=pos+24;pos=End(pos,24,count,stride);pos=End(pos,16,count,4);
        if(I(pos+4)!=2)throw new InvalidDataException("Unsupported StaticMesh primary-index width.");
        int indexCount=I(pos+8),indicesOffset=pos+12;
        if(indexCount<=0||indexCount%3!=0)throw new InvalidDataException("Invalid StaticMesh primary triangle count.");
        Need(indicesOffset,indexCount*2L);ushort[] indices=new ushort[indexCount];int prefix=0;
        for(int i=0;i<indices.Length;i++){ushort v=BinaryPrimitives.ReadUInt16LittleEndian(data.Span[(indicesOffset+2*i)..]);if(v>=count)throw new InvalidDataException("StaticMesh index outside original vertices.");indices[i]=v;prefix=Math.Max(prefix,v+1);}
        int covered=0;
        foreach(var section in sections.Where(s=>s.Triangles!=0).OrderBy(s=>s.FirstIndex)) {
            if(section.Triangles<0||section.FirstIndex!=covered)throw new InvalidDataException("StaticMesh element ranges overlap or omit primary indices.");
            if(section.Triangles>(indexCount-covered)/3)throw new InvalidDataException("StaticMesh element exceeds index stream.");
            covered+=section.Triangles*3;
        }
        if(covered!=indexCount)throw new InvalidDataException("StaticMesh element/triangle count mismatch.");
        return new(data,count,prefix,sets,stride,full==1,sections,indices,positions,attributes,indicesOffset,indicesOffset+indexCount*2);
    }
}

/// <summary>Properties and raw export remain independently accessible; only the explicitly named render LOD is decoded.</summary>
public sealed record StaticMeshInfo(int Id,string Path,TaggedProperties Properties,ReadOnlyMemory<byte> RawExport,StaticMeshLod RenderLod0) {
    public string Coverage=>"Render LOD0 primary positions, attributes, sections and indices; further LODs/native data preserved opaque.";
}

public sealed class StaticMeshPackage {
    readonly PropertyPackage Package;
    public PackageTable Table=>Package.Table;
    public PackageVersion Version=>Package.Version;
    public StaticMeshPackage(string file,byte[] package) {
        if(PackageVersion.Read(package) is not {Version:490,Licensee:9,BigEndian:false})
            throw new InvalidDataException("Unsupported StaticMesh payload variant "+PackageVersion.Read(package));
        Package=new(file,package);
    }
    public StaticMeshInfo Read(int id) {
        if(id<1||id>Table.Exports.Length||Table.Exports[id-1].Kind!="StaticMesh")throw new InvalidDataException("Expected a StaticMesh export.");
        var properties=Package.ReadTagged(id,4);var lod=StaticMeshLod.Read(properties.NativeTail);
        foreach(var section in lod.Sections)
            if(section.Material < -Table.Imports.Length || section.Material>Table.Exports.Length)
                throw new InvalidDataException("StaticMesh material reference outside package tables.");
        return new(id,Table.ObjectPath(id),properties,Package.ExportBytes(id),lod);
    }
}
