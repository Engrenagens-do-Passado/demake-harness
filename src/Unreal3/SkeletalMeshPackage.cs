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
    readonly bool later;
    readonly bool layout536;
    readonly bool layout576;
    readonly bool shortSections;
    readonly bool layout727;
    public ReadOnlyMemory<byte> BoundHeader { get; }
    public int[] BoundKeys { get; }=[];
    readonly (int Rigid,int Soft)[] cpuStarts;
    public int TextureCoordinateCount { get; }
    public int Stride=>layout536||shortSections||layout727?28+4*TextureCoordinateCount:later||layout576?32:40;
    /// <summary>801/30 uses an extra prefix and a length-prefixed ES03 skeleton descriptor.
    /// Both slices preserve the native data, independently of the subsequent reference pose.</summary>
    public ReadOnlyMemory<byte> SkeletonPrefix { get; }
    public ReadOnlyMemory<byte> SkeletonDescriptor { get; }
    // Preserve the additional serialized fields without deriving a rendering rule from them.
    public byte[] SectionBytes { get; }
    public uint[] BoneExtraWords { get; }
    /// <summary>727/75's extra serialized word preceding the GPU stream flags; retained verbatim.</summary>
    public int[] StreamPrefixWords { get; }=[];
    public int[] StreamFlags { get; }
    public float[] StreamBounds { get; }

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
        var v=Vertex(index)[(later?16:0)..];return new(Finite(v),Finite(v[4..]),Finite(v[8..]));
    }
    public Vector2 UV(int index)=>UV(index,0);
    public Vector2 UV(int index,int set) {
        if((uint)set>=(uint)TextureCoordinateCount)throw new ArgumentOutOfRangeException(nameof(set));
        var v=Vertex(index);
        if(!later&&!layout536&&!layout576)return new(Finite(v[24..]),Finite(v[28..]));
        int offset=28+set*4;
        float u=(float)BinaryPrimitives.ReadHalfLittleEndian(v[offset..]);
        float w=(float)BinaryPrimitives.ReadHalfLittleEndian(v[(offset+2)..]);
        if(!float.IsFinite(u)||!float.IsFinite(w))throw new InvalidDataException("Nonfinite skeletal texture coordinate.");
        return new(u,w);
    }
    public byte Weight(int index,int influence) {
        if((uint)influence>=4)throw new ArgumentOutOfRangeException(nameof(influence));
        return Vertex(index)[(later?12:(layout536||layout576)?24:36)+influence];
    }
    public ReadOnlySpan<byte> PackedNormal(int index)=>Vertex(index).Slice(later?4:(layout536||layout576)?16:20,4);
    public ReadOnlySpan<byte> PackedTangent(int index)=>Vertex(index).Slice(later?0:12,4);
    public ReadOnlySpan<byte> JointIndices(int index)=>Vertex(index).Slice(later?8:(layout536||layout576)?20:32,4);
    /// <summary>Original serialized CPU data, including the full float UVs. Empty when stripped by the cooker.</summary>
    public ReadOnlyMemory<byte> CpuVertex(int index) {
        if((uint)index>=Vertices)throw new ArgumentOutOfRangeException(nameof(index));
        if(cpuStarts.Length==0)return ReadOnlyMemory<byte>.Empty;
        int owner=owners[index];
        var range=cpuStarts[owner];var chunk=Chunks[owner];
        int local=index-chunk.FirstVertex,rigidSize=layout536?49:33;
        if(local<chunk.RigidVertices)return RawExport.Slice(range.Rigid+local*rigidSize,rigidSize);
        return RawExport.Slice(range.Soft+(local-chunk.RigidVertices)*(rigidSize+7),rigidSize+7);
    }

    // The 536/43 stream drops low significand bits rather than rounding to nearest.
    static bool SameUv536(float value,ushort packed) {
        uint bits=BitConverter.SingleToUInt32Bits(value);
        int exponent=(int)((bits>>23)&255)-127;
        if(exponent< -14)return (packed&0x7fff)==0;
        if(exponent>15)return false;
        int expected=((exponent+15)<<10)|(int)((bits>>13)&1023)|(int)((bits>>16)&0x8000);
        return packed==expected;
    }
    void Validate536(int vertex) {
        var cpu=CpuVertex(vertex).Span;
        var gpu=Vertex(vertex);
        // Tangent Y is stored only in the CPU record. The fourth normal byte is repacked.
        if(!gpu[..16].SequenceEqual(cpu[..16])||!gpu[16..19].SequenceEqual(cpu[20..23]))
            throw new InvalidDataException("536 CPU and GPU position or basis mismatch.");
        if(cpu.Length==49 ? gpu[20]!=cpu[48]||gpu[24]!=255 : !gpu[20..28].SequenceEqual(cpu[48..56]))
            throw new InvalidDataException("536 CPU and GPU influences differ.");
        for(int k=0;k<TextureCoordinateCount*2;k++){
            float full=Finite(cpu.Slice(24+k*4,4));
            ushort packed=BinaryPrimitives.ReadUInt16LittleEndian(gpu.Slice(28+k*2,2));
            if(!SameUv536(full,packed))throw new InvalidDataException("536 CPU and GPU UV mismatch.");
        }
    }
    public int Owner(int index) {
        if((uint)index>=owners.Length)throw new ArgumentOutOfRangeException(nameof(index));
        return owners[index];
    }
    public int Joint(int index,int influence) {
        if((uint)influence>=4)throw new ArgumentOutOfRangeException(nameof(influence));
        int key=JointIndices(index)[influence];
        var palette=Chunks[owners[index]].Palette;
        return key<palette.Length ? palette[key] : throw new InvalidDataException("Joint outside chunk palette.");
    }

    /// <summary>Parse a complete serialized export starting at its verified native boundary. No LOD selection or repair.</summary>
    public SkeletalMeshLod(ReadOnlyMemory<byte> export,int propertyEnd,IReadOnlyList<string> names,PackageVersion version) {
        layout727=version is (727,75,false);
        bool layout801=version is (801,30,false);
        shortSections=layout801||version is (740,26,false);
        later=layout727||shortSections||version is (887,41,false);
        layout536=version is (536,43,false);
        layout576=version is (576,21,false);
        if(!later&&!layout536&&!layout576&&version is not (490,9,false))throw new InvalidDataException("Unsupported SkeletalMesh layout "+version);
        RawExport=export;
        var cursor=new Cursor(export,propertyEnd);
        TextureCoordinateCount=layout536?cursor.Int():1;
        if(TextureCoordinateCount is not (1 or 3))throw new InvalidDataException("Unsupported 536 skeletal UV count.");
        if(layout801) {
            int start=cursor.At;
            if((uint)cursor.Int()>=names.Count||cursor.Int()<0)throw new InvalidDataException("Invalid 801 skeleton prefix name.");
            for(int i=0;i<4;i++)cursor.Float();
            SkeletonPrefix=export.Slice(start,24);
        }
        cursor.Take(28); // bounds retained in the export
        if(layout576){
            // The extra scalar and keyed vectors precede the material array in this revision.
            // Keep their exact bytes. They do not replace the reference skeleton or its transforms.
            int begin=cursor.At;
            cursor.Float();
            int count=cursor.Count(28);
            if(count>65536)throw new InvalidDataException("Invalid 576 bound table size.");
            BoundKeys=new int[count];
            for(int n=0;n<count;n++){
                BoundKeys[n]=cursor.Int();
                for(int axis=0;axis<6;axis++)cursor.Float();
            }
            BoundHeader=export.Slice(begin,cursor.At-begin);
        }
        Materials=new int[cursor.Count(4)];
        for(int i=0;i<Materials.Length;i++)Materials[i]=cursor.Int();
        Origin=[cursor.Float(),cursor.Float(),cursor.Float()];
        RotationOrigin=[cursor.Int(),cursor.Int(),cursor.Int()];
        if(layout801) {
            int size=cursor.Int(), start=cursor.At;
            if(size<48 || (size&15)!=0)throw new InvalidDataException("Invalid 801 skeleton descriptor length.");
            var header=cursor.Take(size);
            if(BinaryPrimitives.ReadUInt32LittleEndian(header)!=0x45533033 ||
               BinaryPrimitives.ReadInt32LittleEndian(header[4..])!=size)
                throw new InvalidDataException("Invalid 801 skeleton descriptor header.");
            SkeletonDescriptor=export.Slice(start,size);
        }
        bool boneExtension=later||layout536||layout576;
        int boneCount=cursor.Count(boneExtension?52:48);
        if(boneCount is 0 or >65536)throw new InvalidDataException("Unsupported reference skeleton size.");
        if(layout801 && BinaryPrimitives.ReadInt32LittleEndian(SkeletonDescriptor.Span[16..])!=boneCount)
            throw new InvalidDataException("801 descriptor and reference skeleton counts differ.");
        if(layout576&&(BoundKeys.Any(v=>v<0||v>=boneCount)||BoundKeys.Distinct().Count()!=BoundKeys.Length))
            throw new InvalidDataException("Invalid 576 bound key.");
        Bones=new SkeletonBone[boneCount];
        BoneExtraWords=boneExtension?new uint[boneCount]:[];
        for(int i=0;i<boneCount;i++) {
            int name=cursor.Int(),suffix=cursor.Int(),flags=cursor.Int();
            if((uint)name>=names.Count || suffix<0)throw new InvalidDataException("Invalid bone FName.");
            var id=new NativeName(name,suffix,names[name]+(suffix==0?"":"_"+(suffix-1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Quaternion q=new(cursor.Float(),cursor.Float(),cursor.Float(),cursor.Float());
            Vector3 t=new(cursor.Float(),cursor.Float(),cursor.Float());
            int children=cursor.Int(),parent=cursor.Int();
            if(i==0 ? parent is not (0 or -1) : (uint)parent>=i)throw new InvalidDataException("Invalid parent in reference skeleton.");
            if(children<0)throw new InvalidDataException("Negative declared child count.");
            if(boneExtension) {
                if(!float.IsFinite(q.LengthSquared())||Math.Abs(q.LengthSquared()-1)>.001f)throw new InvalidDataException("Invalid reference rotation.");
                BoneExtraWords[i]=unchecked((uint)cursor.Int());
            }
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
        // 727/75 has 32-bit triangle counts without the extra section byte of 740/887.
        int sections=cursor.Count(later?(layout727?12:shortSections?11:13):10);
        if(sections is 0 or >65536)throw new InvalidDataException("Invalid skeletal section count.");
        Sections=new SkinSection[sections];
        SectionBytes=later&&!layout727?new byte[sections]:[];
        for(int i=0;i<sections;i++) {
            int material=cursor.Short(),chunk=cursor.Short(),first=cursor.Int();
            int faces=later&&!shortSections?cursor.Int():cursor.Short();
            if(faces<0)throw new InvalidDataException("Negative face count.");
            Sections[i]=new(material,chunk,first,faces);
            if(later&&!layout727)SectionBytes[i]=cursor.Take(1)[0];
        }
        if(later&&!shortSections&&!layout727&&(cursor.Int()!=1||cursor.Take(1)[0]!=2))
            throw new InvalidDataException("Unsupported skeletal index header.");
        int width=cursor.Int(),indices=cursor.Count(2);
        if(width!=2 || indices==0 || indices%3!=0)throw new InvalidDataException("Unsupported skeletal index buffer.");
        IndexOffset=cursor.At;
        Indices=new ushort[indices];
        for(int i=0;i<indices;i++)Indices[i]=cursor.Short();
        if(!later)cursor.SkipArray(2); // shadow indices
        int active=cursor.Count(2);
        ActiveBones=new ushort[active];
        for(int i=0;i<active;i++) {
            ActiveBones[i]=cursor.Short();
            if(ActiveBones[i]>=boneCount)throw new InvalidDataException("Invalid active bone index.");
        }
        if(!later)cursor.SkipArray(1); // shadow sidedness
        int chunkCount=cursor.Count(28);
        if(chunkCount is 0 or >65536)throw new InvalidDataException("Invalid chunk count.");
        Chunks=new SkinChunk[chunkCount];
        long cpuCount=0;
        cpuStarts=later||layout576?[]:new (int Rigid,int Soft)[chunkCount];
        int rigidSize=layout536?49:33;
        for(int i=0;i<chunkCount;i++) {
            int first=cursor.Int(),rigid=cursor.Count(rigidSize),rigidStart=cursor.At;
            cursor.Take(rigid*rigidSize);
            int soft=cursor.Count(rigidSize+7),softStart=cursor.At;
            cursor.Take(soft*(rigidSize+7));
            if(!later&&!layout576)cpuStarts[i]=(rigidStart,softStart);
            int paletteSize=cursor.Count(2);
            if(paletteSize>256)throw new InvalidDataException("Invalid chunk palette length.");
            var palette=new int[paletteSize];
            for(int b=0;b<palette.Length;b++) {
                palette[b]=cursor.Short();
                if(palette[b]>=boneCount)throw new InvalidDataException("Invalid palette entry.");
            }
            int nr=cursor.Int(),ns=cursor.Int(),influences=cursor.Int();
            if(first<0||nr<0||ns<0||influences is <0 or >4||
               (later||layout576?(rigid!=0||soft!=0):(nr!=rigid||ns!=soft)))
                throw new InvalidDataException("Invalid CPU chunk.");
            cpuCount+=(long)nr+ns;
            Chunks[i]=new(first,nr,ns,influences,palette);
        }
        cursor.Int();Vertices=cursor.Int();
        if(Vertices<=0 || cpuCount!=Vertices)throw new InvalidDataException("CPU and GPU vertex counts differ.");
        if(!later)cursor.SkipArray(layout576?8:16); // adjacency
        int required=cursor.Count(1);
        RequiredBones=cursor.Take(required).ToArray();
        foreach(byte bone in RequiredBones)if(bone>=boneCount)
            throw new InvalidDataException("Invalid required bone index.");
        int flagsBulk=cursor.Int(),points=cursor.Int(),stored=cursor.Int();cursor.Int();
        if(flagsBulk!=0 || points<0 || stored!=2L*points)throw new InvalidDataException("Unsupported raw point data.");
        if((later||layout576)&&stored!=0)throw new InvalidDataException("Unexpected source point data.");
        cursor.Take(stored);
        if(layout727){StreamPrefixWords=[cursor.Int()];if(StreamPrefixWords[0]!=0)throw new InvalidDataException("Unverified 727 stream prefix.");}
        StreamFlags=later?[cursor.Int(),cursor.Int(),cursor.Int(),cursor.Int()]:layout536?[cursor.Int(),cursor.Int()]:layout576?[cursor.Int()]:[];
        if(shortSections||layout727){
            if(StreamFlags[0] is not (1 or 2)||StreamFlags[1]!=StreamFlags[0]||StreamFlags[2]!=0||StreamFlags[3]!=1)
                throw new InvalidDataException("Unverified skeletal UV header: "+string.Join(',',StreamFlags));
            TextureCoordinateCount=StreamFlags[0];
        }
        if(layout576&&StreamFlags[0]!=0)throw new InvalidDataException("Unverified 576 vertex flags.");
        if(layout536&&(StreamFlags[0]!=TextureCoordinateCount||StreamFlags[1]!=0))throw new InvalidDataException("Unsupported skin flags "+string.Join(",",StreamFlags));
        StreamBounds=later?[cursor.Float(),cursor.Float(),cursor.Float(),cursor.Float(),cursor.Float(),cursor.Float()]:[];
        if(later&&((!shortSections&&!layout727&&StreamFlags is not [1,1,0,1])||StreamBounds is not [1,1,1,0,0,0]))
            throw new InvalidDataException("Unverified skeletal vertex header: "+string.Join(',',StreamFlags)+" / "+string.Join(',',StreamBounds));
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
                _=Position(v);
                for(int set=0;set<TextureCoordinateCount;set++)_=UV(v,set);
                if(layout536)Validate536(v);
                int weight=0;
                for(int j=0;j<4;j++){_=Joint(v,j);weight+=Weight(v,j);}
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
        if(PackageVersion.Read(bytes) is not ((490,9,false) or (536,43,false) or (576,21,false) or (727,75,false) or (740,26,false) or (801,30,false) or (887,41,false)))throw new InvalidDataException("Unsupported skeletal package version.");
        Package=new(file,bytes);
    }
    public SkeletalMeshLod Read(int id) {
        if(id<=0 || id>Package.Table.Exports.Length || Package.Table.Exports[id-1] is not {Kind:"SkeletalMesh"} row)
            throw new InvalidDataException("Expected a SkeletalMesh export.");
        var fields=Package.ReadTagged(id,4);
        var mesh=new SkeletalMeshLod(Package.ExportBytes(id),fields.End-row.Offset,Package.Names,Package.Version);
        if(Package.Version is (536,43,false)){
            var channels=fields.Items.Where(t=>t.Name.Text=="NumUVSets").ToArray();
            if(channels is not [{ArrayIndex:0,Type.Text:"IntProperty",Value:int sets}]||sets!=mesh.TextureCoordinateCount)
                throw new InvalidDataException("536 UV metadata differs from the native stream.");
        }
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
