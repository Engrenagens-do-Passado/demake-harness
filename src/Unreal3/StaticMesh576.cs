using System.Buffers.Binary;

namespace helengine.demake.unreal3;

public sealed partial class StaticMeshLod {
    /// <summary>Verified576/21 subset: internal18, bounded collision arrays and empty raw triangles, one LOD, fragmented sections, CPU-access marker1 and interleaved color/UV12 streams. Unknown layouts reject.</summary>
    internal static StaticMeshLod Read576(ReadOnlyMemory<byte> data,int expandedNativeOffset,Predicate<int>? verifiedBody=null) {
        var reader=new StaticMesh576Cursor(data);
        reader.Require(expandedNativeOffset>=0,"negative native origin");
        for(int i=0;i<7;i++) {
            float value=BitConverter.Int32BitsToSingle(reader.Integer());
            reader.Require(float.IsFinite(value)&&(i<3||value>=0),"invalid source bounds");
        }
        int body=reader.Integer();
        reader.Require(body==0 || body>0 && verifiedBody?.Invoke(body)==true,"invalid or unbound body setup");
        // Preserve the collision arrays without interpreting them as render geometry.
        foreach(int width in new[]{32,8}){
            reader.Require(reader.Integer()==width,"collision element width");
            int count=reader.Count(16_777_215,"collision element");
            reader.Skip((long)width*count);
        }
        reader.Require(reader.Integer()==18,"internal revision outside verified subset");
        reader.Require(reader.Integer()==0,"nonzero source-header field outside verified subset");
        reader.Require(reader.Integer()==1,"only one LOD verified");
        reader.Require(reader.Integer()==0&&reader.Integer()==0&&reader.Integer()==0,"nonempty raw triangle bulk outside verified subset");
        int rawOffset=reader.Integer();
        reader.Require((long)rawOffset==(long)expandedNativeOffset+reader.Position,"raw bulk absolute offset");
        int sectionCount=reader.Count(256,"section"); reader.Require(sectionCount>0,"empty section list");
        var sections=new StaticMeshSection[sectionCount]; var minima=new int[sectionCount]; var maxima=new int[sectionCount];
        for(int section=0;section<sectionCount;section++) {
            int start=reader.Position,material=reader.Integer(),collision=reader.Integer(),oldCollision=reader.Integer(),shadow=reader.Integer();
            int first=reader.Integer(),triangles=reader.Integer(),min=reader.Integer(),max=reader.Integer();
            reader.Require(collision is 0 or 1&&oldCollision is 0 or 1&&shadow is 0 or 1,"section boolean fields");
            reader.Require(first>=0&&triangles>=0&&min>=0&&max>=min,"section ranges");
            // Keep this field opaque. References and render ranges come from the earlier section fields.
            int marker=reader.Integer();
            reader.Require(marker is 0 or 1 or 2,"section marker outside observed range");
            int fragments=reader.Count(4096,"fragment");
            for(int fragment=0;fragment<fragments;fragment++) {
                int firstFragment=reader.Integer(),fragmentTriangles=reader.Integer();
                reader.Require(firstFragment>=first&&fragmentTriangles>=0&&(long)firstFragment+3L*fragmentTriangles<=(long)first+3L*triangles,"fragment range");
            }
            minima[section]=min; maxima[section]=max;
            sections[section]=new(material,first,triangles,data.Slice(start,reader.Position-start));
        }
        reader.Require(reader.Integer()==12,"position stride");int vertices=reader.Count(65536,"position vertex");reader.Require(vertices>0,"empty positions");
        reader.Require(reader.Integer()==1,"position access marker outside verified subset");int positions=reader.Bulk(12,vertices);
        for(int i=0;i<vertices*3;i++)reader.Require(float.IsFinite(BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.Span[(positions+4*i)..]))),"nonfinite position");
        int sets=reader.Integer(),stride=reader.Integer(),attributesCount=reader.Integer(),full=reader.Integer();
        reader.Require(sets is >=1 and <=3&&full==0&&stride==12+sets*4&&attributesCount==vertices,$"unverified UV {sets} stride {stride} precision {full}, vertices {attributesCount}/{vertices}");
        int attributes=reader.Bulk(stride,vertices);
        for(int vertex=0;vertex<vertices;vertex++)
            for(int c=0;c<2*sets;c++){
                int offset=attributes+vertex*stride+12+2*c;
                ushort bits=BinaryPrimitives.ReadUInt16LittleEndian(data.Span[offset..]);
                reader.Require(Half.IsFinite(BitConverter.UInt16BitsToHalf(bits)),"nonfinite UV");
            }
        reader.Require(reader.Integer()==4,"auxiliary vertex stride");reader.Require(reader.Integer()==vertices,"auxiliary vertex count");reader.Bulk(4,vertices);
        int declaredRenderVertices=reader.Integer();reader.Require(declaredRenderVertices>0&&declaredRenderVertices<=vertices,"declared render vertex prefix");
        reader.Require(reader.Integer()==2,"primary index width");int indexCount=reader.Count(16_777_215,"primary index");reader.Require(indexCount>0&&indexCount%3==0,"primary triangle count");
        int indicesOffset=reader.Position;reader.Skip((long)indexCount*2);var indices=new ushort[indexCount];int prefix=0;
        for(int i=0;i<indices.Length;i++) {ushort value=BinaryPrimitives.ReadUInt16LittleEndian(data.Span[(indicesOffset+2*i)..]);reader.Require(value<declaredRenderVertices,"primary index outside declared render vertices");indices[i]=value;prefix=Math.Max(prefix,value+1);}
        int covered=0;
        foreach(int index in Enumerable.Range(0,sectionCount).OrderBy(i=>sections[i].FirstIndex)) {
            var section=sections[index];reader.Require(section.FirstIndex==covered&&section.Triangles<=(indexCount-covered)/3,"section overlap, gap or overflow");
            reader.Require(maxima[index]<declaredRenderVertices,"section vertex bounds");int end=checked(covered+3*section.Triangles);
            for(int i=covered;i<end;i++)reader.Require(indices[i]>=minima[index]&&indices[i]<=maxima[index],"index outside section vertex bounds");covered=end;
        }
        reader.Require(covered==indexCount,"sections omit primary indices");
        return new(data,vertices,prefix,sets,stride,false,sections,indices,positions,attributes,indicesOffset,reader.Position);
    }
}
