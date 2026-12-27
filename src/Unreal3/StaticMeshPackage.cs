using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

/// <summary>The original element record, including opaque version-specific suffixes. Only material and primary-index range are interpreted.</summary>
public sealed record StaticMeshSection(int Material,int FirstIndex,int Triangles,ReadOnlyMemory<byte> RawRecord);

/// <summary>Original source-space streams of render LOD0. No axis map, winding change, normalization, vertex removal or UV replacement.</summary>
public sealed partial class StaticMeshLod {
    readonly int UvOffset;
    public int Index=>0;
    public int Vertices {get;}
    public int RenderPrefixVertices {get;}
    public int UvSets {get;}
    public int VertexStride {get;}
    public bool FullPrecisionUv {get;}
    public StaticMeshSection[] Sections {get;}
    public ReadOnlyMemory<ushort> Indices {get;}
    /// <summary>Source-space float3 positions. For packed positions, see NativeBytes and StaticMesh727Evidence for the original stream.</summary>
    public ReadOnlyMemory<byte> PositionBytes {get;}
    public ReadOnlyMemory<byte> AttributeBytes {get;}
    public ReadOnlyMemory<byte> IndexBytes {get;}
    /// <summary>Original separate color stream when present; interleaved layouts retain colors in AttributeBytes.</summary>
    public ReadOnlyMemory<byte> ColorBytes {get;}
    public ReadOnlyMemory<byte> NativeBytes {get;}
    /// <summary>Bytes after primary indices, including any further LODs or unparsed trailing streams. Not interpreted.</summary>
    public ReadOnlyMemory<byte> UnparsedNativeTail {get;}
    /// <summary>Raw collision/prefix and first-LOD header bytes remain available through NativeBytes.</summary>
    public int ParsedThrough {get;}
    public int Triangles=>Indices.Length/3;

    internal StaticMeshLod(ReadOnlyMemory<byte> data,int vertices,int prefix,int sets,int stride,bool full,
        StaticMeshSection[] sections,ushort[] indices,int positions,int attributes,int primaryIndices,int end,int uvOffset=12,ReadOnlyMemory<byte> colors=default,ReadOnlyMemory<byte> decodedPositions=default) {
        NativeBytes=data;Vertices=vertices;RenderPrefixVertices=prefix;UvSets=sets;VertexStride=stride;FullPrecisionUv=full;
        if(!decodedPositions.IsEmpty&&decodedPositions.Length!=checked(vertices*12))
            throw new InvalidDataException("The decoded position stream must contain a float3 for every vertex.");
        Sections=sections;Indices=indices;
        PositionBytes=decodedPositions.IsEmpty?data.Slice(positions,vertices*12):decodedPositions;
        AttributeBytes=data.Slice(attributes,vertices*stride);IndexBytes=data.Slice(primaryIndices,indices.Length*2);
        ParsedThrough=end;UnparsedNativeTail=data[end..];UvOffset=uvOffset;ColorBytes=colors;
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
    /// <summary>Unmodified bytes for one source UV set at its actual precision and position in the vertex.</summary>
    public ReadOnlyMemory<byte> UvBytes(int vertex,int set=0) {
        Vertex(vertex);
        if((uint)set>=UvSets)throw new ArgumentOutOfRangeException(nameof(set));
        int width=FullPrecisionUv?8:4;
        return AttributeBytes.Slice(vertex*VertexStride+UvOffset+set*width,width);
    }
    /// <summary>Original four color bytes, either interleaved or in their own buffer. Empty means no color stream was present.</summary>
    public ReadOnlyMemory<byte> VertexColorBytes(int vertex) {
        Vertex(vertex);
        if(UvOffset==12)return AttributeBytes.Slice(vertex*VertexStride+8,4);
        return ColorBytes.IsEmpty?ReadOnlyMemory<byte>.Empty:ColorBytes.Slice(vertex*4,4);
    }
    public Vector2 Uv(int vertex,int set=0) {
        var data=UvBytes(vertex,set).Span;
        return FullPrecisionUv?new(F(data,0),F(data,4)):new((float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(data)),
            (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(data[2..])));
    }
    public ReadOnlyMemory<byte> VertexChannels(int vertex) {Vertex(vertex);return AttributeBytes.Slice(vertex*VertexStride,VertexStride);}
    static float F(ReadOnlySpan<byte> bytes,int offset)=>BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]));

    internal static StaticMeshLod Read(ReadOnlyMemory<byte> data) => Read(data,new PackageVersion(490,9,false));

    /// <summary>Reads primary LOD0 streams for explicit verified variants while preserving opaque section suffixes and the complete native tail.</summary>
    internal static StaticMeshLod Read(ReadOnlyMemory<byte> data,PackageVersion version) {
        if(version is not ((490,9,false) or (536,43,false)))throw new InvalidDataException("Unsupported StaticMesh stream variant "+version);
        void Need(int at,long count){if(at<0||count<0||at+count>data.Length)throw new InvalidDataException("StaticMesh boundary at "+at);}
        int I(int at){Need(at,4);return BinaryPrimitives.ReadInt32LittleEndian(data.Span[at..]);}
        int End(int at,int header,int count,int width){if(count<0)throw new InvalidDataException("Negative StaticMesh count.");Need(at,header+(long)count*width);return checked(at+header+count*width);}
        int pos=End(40,0,I(36),32);pos=End(pos,8,I(pos+4),8);
        int sectionCount=I(pos+24),firstSection=pos+28;End(pos,28,sectionCount,version.Version==536?40:32);
        var sections=new StaticMeshSection[sectionCount];
        pos=firstSection;
        for(int i=0;i<sectionCount;i++){
            int at=pos;
            if(version.Version==536) {
                Need(at,40);
                pos=End(at,40,I(at+36),8);
            } else pos=End(at,0,1,32);
            sections[i]=new(I(at),I(at+16),I(at+20),data.Slice(at,pos-at));
        }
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
        if(PackageVersion.Read(package) is not ((490,9,false) or (536,43,false) or (576,21,false) or (740,26,false) or (801,30,false) or (887,41,false)))
            throw new InvalidDataException("Unsupported StaticMesh payload variant "+PackageVersion.Read(package));
        Package=new(file,package);
    }
    public StaticMeshInfo Read(int id) {
        if(id<1||id>Table.Exports.Length||Table.Exports[id-1].Kind!="StaticMesh")throw new InvalidDataException("Expected a StaticMesh export.");
        var properties=Package.ReadTagged(id,4);
        bool OwnedBody(int body)=>body>0&&body<=Table.Exports.Length&&
            Table.Exports[body-1].Kind=="RB_BodySetup"&&Table.Exports[body-1].Parent==id;
        var lod=Version switch {
            (490,9,false) or (536,43,false) => StaticMeshLod.Read(properties.NativeTail,Version),
            (576,21,false) => StaticMeshLod.Read576(properties.NativeTail,properties.End,OwnedBody),
            (740,26,false) => StaticMeshLod.Read740(properties.NativeTail,properties.End,OwnedBody),
            (801,30,false) => StaticMeshLod.Read801(properties.NativeTail,OwnedBody),
            (887,41,false) => StaticMeshLod.Read887(properties.NativeTail,OwnedBody),
            _ => throw new InvalidDataException("Unsupported StaticMesh payload variant "+Version)
        };
        foreach(var section in lod.Sections)
            if(section.Material < -Table.Imports.Length || section.Material>Table.Exports.Length)
                throw new InvalidDataException("StaticMesh material reference outside package tables.");
        return new(id,Table.ObjectPath(id),properties,Package.ExportBytes(id),lod);
    }
}
