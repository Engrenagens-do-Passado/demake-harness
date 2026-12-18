using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

/// <summary>Native reference skeleton. Root parent and FName pairs retain their serialized values.</summary>
public sealed record SkeletonBone(NativeName Name,int Parent,int Flags,int Children,Vector3 Translation,Quaternion Rotation);
public sealed record SkinSection(int Material,int Chunk,int FirstIndex,int Triangles);
public sealed record SkinChunk(int FirstVertex,int RigidVertices,int SoftVertices,int MaxInfluences,int[] Palette);
public sealed record BoneChildCount(int Bone,int Declared,int ParentLinks);

/// <summary>Complete source export with the first GPU skin stream and original winding. Offsets are export-relative.</summary>
public sealed class SkeletalMeshLod {
    public ReadOnlyMemory<byte> RawExport { get; }
    public SkeletonBone[] Bones { get; }
    /// <summary>Disagreements are reported separately. Never change the stored counts or parent links.</summary>
    public BoneChildCount[] ChildCountDifferences { get; }
    public int DeclaredDepth { get; }
    public ushort[] ActiveBones { get; }
    public byte[] RequiredBones { get; }
    public int[] Materials { get; }
    public float[] Origin { get; }
    public int[] RotationOrigin { get; }
    public int DeclaredLods { get; }
    public SkinSection[] Sections { get; }
    public SkinChunk[] Chunks { get; }
    public ushort[] Indices { get; }
    public int Vertices { get; }
    public int Triangles=>Indices.Length/3;
    public int LodStart { get; }
    public int LodEnd { get; }
    public int IndexOffset { get; }
    public int VertexOffset { get; }
    public ReadOnlyMemory<byte> PackedVertices=>RawExport[VertexOffset..LodEnd];
    public ReadOnlyMemory<byte> IndexBytes=>RawExport.Slice(IndexOffset,Indices.Length*2);
    public ReadOnlyMemory<byte> UnparsedTail=>RawExport[LodEnd..];
    readonly int[] owners;
    const int Stride=40;

    sealed class Cursor(ReadOnlyMemory<byte> bytes,int start) {
        public int At=start;
        public ReadOnlySpan<byte> Take(int n) {
            if(At<0 || n<0 || n>bytes.Length-At)throw new InvalidDataException("Truncated skeletal stream at "+At);
            var span=bytes.Span.Slice(At,n);At+=n;return span;
        }
        public int Int()=>BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        public ushort Short()=>BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        public float Float()=>Finite(Take(4));
        public int Count(int stride) {
            int count=Int();
            if(count<0 || count>10_000_000 || (long)count*stride>bytes.Length-At)
                throw new InvalidDataException("Invalid skeletal count at "+(At-4));
            return count;
        }
        public void SkipArray(int stride)=>Take(Count(stride)*stride);
    }

    static float Finite(ReadOnlySpan<byte> bytes) {
        float f=BinaryPrimitives.ReadSingleLittleEndian(bytes);
        return float.IsFinite(f)?f:throw new InvalidDataException("Nonfinite skeleton or vertex component.");
    }
    public ReadOnlySpan<byte> Vertex(int index) {
        if((uint)index>=Vertices)throw new ArgumentOutOfRangeException(nameof(index));
        return PackedVertices.Span.Slice(index*Stride,Stride);
    }
    public Vector3 Position(int index) {
        var v=Vertex(index);return new(Finite(v),Finite(v[4..]),Finite(v[8..]));
    }
    public Vector2 UV(int index) {
        var v=Vertex(index);return new(Finite(v[24..]),Finite(v[28..]));
    }
    public int Joint(int index,int influence) {
        if((uint)influence>=4)throw new ArgumentOutOfRangeException(nameof(influence));
        int key=Vertex(index)[32+influence];
        var palette=Chunks[owners[index]].Palette;
        return key<palette.Length ? palette[key] : throw new InvalidDataException("Joint outside chunk palette.");
    }

    /// <summary>Parse a complete serialized export starting at its verified native boundary. No LOD selection or repair.</summary>
    public SkeletalMeshLod(ReadOnlyMemory<byte> export,int propertyEnd,IReadOnlyList<string> names,PackageVersion version) {
        if(version is not (490,9,false))throw new InvalidDataException("Unsupported SkeletalMesh layout "+version);
        RawExport=export;
        var cursor=new Cursor(export,propertyEnd);
        cursor.Take(28); // bounds retained in the export
        Materials=new int[cursor.Count(4)];
        for(int i=0;i<Materials.Length;i++)Materials[i]=cursor.Int();
        Origin=[cursor.Float(),cursor.Float(),cursor.Float()];
        RotationOrigin=[cursor.Int(),cursor.Int(),cursor.Int()];
        int boneCount=cursor.Count(48);
        if(boneCount is 0 or >65536)throw new InvalidDataException("Unsupported reference skeleton size.");
        Bones=new SkeletonBone[boneCount];
        for(int i=0;i<boneCount;i++) {
            int name=cursor.Int(),suffix=cursor.Int(),flags=cursor.Int();
            if((uint)name>=names.Count || suffix<0)throw new InvalidDataException("Invalid bone FName.");
            var id=new NativeName(name,suffix,names[name]+(suffix==0?"":"_"+(suffix-1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Quaternion q=new(cursor.Float(),cursor.Float(),cursor.Float(),cursor.Float());
            Vector3 t=new(cursor.Float(),cursor.Float(),cursor.Float());
            int children=cursor.Int(),parent=cursor.Int();
            if(i==0 ? parent is not (0 or -1) : (uint)parent>=i)throw new InvalidDataException("Invalid parent in reference skeleton.");
            if(children<0)throw new InvalidDataException("Negative declared child count.");
            Bones[i]=new(id,parent,flags,children,t,q);
        }
        var childCounts=new int[boneCount];
        for(int i=1;i<boneCount;i++)childCounts[Bones[i].Parent]++;
        ChildCountDifferences=Enumerable.Range(0,boneCount).Where(i=>childCounts[i]!=Bones[i].Children)
            .Select(i=>new BoneChildCount(i,Bones[i].Children,childCounts[i])).ToArray();
        DeclaredDepth=cursor.Int();
        DeclaredLods=cursor.Int();
        if(DeclaredLods is <=0 or >64)throw new InvalidDataException("No supported LODModel.");
        LodStart=cursor.At;
        int sections=cursor.Count(10);
        if(sections is 0 or >65536)throw new InvalidDataException("Invalid skeletal section count.");
        Sections=new SkinSection[sections];
        for(int i=0;i<sections;i++)Sections[i]=new(cursor.Short(),cursor.Short(),cursor.Int(),cursor.Short());
        int width=cursor.Int(),indices=cursor.Count(2);
        if(width!=2 || indices==0 || indices%3!=0)throw new InvalidDataException("Unsupported skeletal index buffer.");
        IndexOffset=cursor.At;
        Indices=new ushort[indices];
        for(int i=0;i<indices;i++)Indices[i]=cursor.Short();
        cursor.SkipArray(2); // shadow indices
        int active=cursor.Count(2);
        ActiveBones=new ushort[active];
        for(int i=0;i<active;i++) {
            ActiveBones[i]=cursor.Short();
            if(ActiveBones[i]>=boneCount)throw new InvalidDataException("Invalid active bone index.");
        }
        cursor.SkipArray(1); // shadow sidedness
        int chunkCount=cursor.Count(28);
        if(chunkCount is 0 or >65536)throw new InvalidDataException("Invalid chunk count.");
        Chunks=new SkinChunk[chunkCount];
        long cpuCount=0;
        for(int i=0;i<chunkCount;i++) {
            int first=cursor.Int(),rigid=cursor.Count(33);cursor.Take(rigid*33);
            int soft=cursor.Count(40);cursor.Take(soft*40);
            int paletteSize=cursor.Count(2);
            if(paletteSize>256)throw new InvalidDataException("Invalid chunk palette length.");
            var palette=new int[paletteSize];
            for(int b=0;b<palette.Length;b++) {
                palette[b]=cursor.Short();
                if(palette[b]>=boneCount)throw new InvalidDataException("Invalid palette entry.");
            }
            int nr=cursor.Int(),ns=cursor.Int(),influences=cursor.Int();
            if(first<0 || nr!=rigid || ns!=soft || influences is <0 or >4)throw new InvalidDataException("Invalid CPU chunk.");
            cpuCount+=rigid+soft;
            Chunks[i]=new(first,rigid,soft,influences,palette);
        }
        cursor.Int();Vertices=cursor.Int();
        if(Vertices<=0 || cpuCount!=Vertices)throw new InvalidDataException("CPU and GPU vertex counts differ.");
        cursor.SkipArray(16); // adjacency
        int required=cursor.Count(1);
        RequiredBones=cursor.Take(required).ToArray();
        foreach(byte bone in RequiredBones)if(bone>=boneCount)
            throw new InvalidDataException("Invalid required bone index.");
        int flagsBulk=cursor.Int(),points=cursor.Int(),stored=cursor.Int();cursor.Int();
        if(flagsBulk!=0 || points<0 || stored!=2L*points)throw new InvalidDataException("Unsupported raw point data.");
        cursor.Take(stored);
        if(cursor.Int()!=Stride || cursor.Int()!=Vertices)throw new InvalidDataException("Unsupported GPU skin vertex layout.");
        VertexOffset=cursor.At;
        if((long)Vertices*Stride>export.Length-VertexOffset)throw new InvalidDataException("Truncated GPU skin stream.");
        cursor.Take(Vertices*Stride);LodEnd=cursor.At;
        owners=new int[Vertices];Array.Fill(owners,-1);
        for(int i=0;i<Chunks.Length;i++) {
            var chunk=Chunks[i];
            long last=(long)chunk.FirstVertex+chunk.RigidVertices+chunk.SoftVertices;
            if(last>Vertices)throw new InvalidDataException("Chunk exceeds vertex stream.");
            for(int v=chunk.FirstVertex;v<last;v++) {
                if(owners[v]!=-1)throw new InvalidDataException("Overlapping skin chunks.");
                owners[v]=i;
                _=Position(v);_=UV(v);
                int weight=0;
                for(int j=0;j<4;j++){_=Joint(v,j);weight+=Vertex(v)[36+j];}
                if(weight!=255)throw new InvalidDataException("Weights do not sum to 255.");
            }
        }
        var covered=new bool[indices];
        foreach(var section in Sections) {
            if((section.Material>=Materials.Length && !(Materials.Length==0 && section.Material==255)) ||
                section.Chunk>=Chunks.Length || section.FirstIndex<0 || section.FirstIndex%3!=0 ||
                section.FirstIndex+3L*section.Triangles>indices)
                throw new InvalidDataException("Invalid skeletal section.");
            for(int j=section.FirstIndex;j<section.FirstIndex+section.Triangles*3;j++) {
                if(covered[j] || Indices[j]>=Vertices || owners[Indices[j]]!=section.Chunk)
                    throw new InvalidDataException("Overlapping section or invalid skin index.");
                covered[j]=true;
            }
        }
        if(covered.Contains(false))throw new InvalidDataException("Sections omit source indices.");
    }
}

public sealed class SkeletalMeshPackage {
    public PropertyPackage Package { get; }
    public SkeletalMeshPackage(string file,byte[] bytes) {
        if(PackageVersion.Read(bytes) is not (490,9,false))throw new InvalidDataException("Unsupported skeletal package version.");
        Package=new(file,bytes);
    }
    public SkeletalMeshLod Read(int id) {
        if(id<=0 || id>Package.Table.Exports.Length || Package.Table.Exports[id-1] is not {Kind:"SkeletalMesh"} row)
            throw new InvalidDataException("Expected a SkeletalMesh export.");
        int offset=Package.ReadTagged(id,4).End-row.Offset;
        var mesh=new SkeletalMeshLod(Package.ExportBytes(id),offset,Package.Names,Package.Version);
        foreach(int material in mesh.Materials)
            if(material < -Package.Table.Imports.Length || material>Package.Table.Exports.Length)
                throw new InvalidDataException("Invalid signed skin material reference.");
        return mesh;
    }

    public NativeName[] ReadTrackNames(int id) {
        if(id<=0 || id>Package.Table.Exports.Length || Package.Table.Exports[id-1].Kind!="AnimSet")
            throw new InvalidDataException("Expected an AnimSet export.");
        var fields=Package.ReadTagged(id,4).Items.Where(t=>t.Name.Text=="TrackBoneNames").ToArray();
        if(fields.Length==0)return [];
        if(fields is not [{ArrayIndex:0,Type.Text:"ArrayProperty"} tag])throw new InvalidDataException("Ambiguous track name array.");
        var bytes=tag.RawValue;
        if(bytes.Length<4)throw new InvalidDataException("Truncated track name list.");
        int count=BinaryPrimitives.ReadInt32LittleEndian(bytes.Span);
        if(count<0 || bytes.Length!=4+8L*count)throw new InvalidDataException("Invalid track name array.");
        var names=new NativeName[count];
        for(int i=0;i<count;i++) {
            int at=tag.ValueOffset+4+8*i;
            string display=LeTables.ReadName(Package.NameArray,Package.RawBytes,at);
            names[i]=LeTables.SerializedName(Package.RawBytes,at,display);
        }
        return names;
    }
}
