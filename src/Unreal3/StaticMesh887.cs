using System.Buffers.Binary;

namespace helengine.demake.unreal3;

public sealed partial class StaticMeshLod {
    /// <summary>Verified 887/41 cooked subset: compact collision, absent source/optimization data, one LOD, empty raw triangles, one to four half-precision UV sets. Other profiles fail closed.</summary>
    internal static StaticMeshLod Read887(ReadOnlyMemory<byte> data, Predicate<int>? verifiedBody = null) {
        int pos=0;
        void Need(long n){if(n<0||pos<0||n>data.Length-pos)throw new InvalidDataException("887 StaticMesh boundary at "+pos);}
        int I(){Need(4);int n=BinaryPrimitives.ReadInt32LittleEndian(data.Span[pos..]);pos+=4;return n;}
        byte B(){Need(1);return data.Span[pos++];}
        void Skip(long n){Need(n);pos=checked(pos+(int)n);}
        void Require(bool ok,string reason){if(!ok)throw new InvalidDataException("887 StaticMesh "+reason+" at "+pos);}
        (int Offset,int Count) Bulk(int width,int? expected=null){Require(I()==width,"bulk width");int n=I();Require(n>=0&&(!expected.HasValue||n==expected),"bulk count");int start=pos;Skip((long)n*width);return(start,n);}
        int Count(int max,string name){int n=I();Require(n>=0&&n<=max,name+" count");return n;}
        // Only accept a nonzero reference after the owning export has been checked.
        // The collision payload stays in NativeBytes, separate from render geometry.
        Skip(28);
        int body=I();
        Require(body==0 || (body>0 && verifiedBody?.Invoke(body)==true),"invalid or unbound BodySetup reference");
        Skip(24);Bulk(6);Bulk(8);int internalVersion=I();Require(internalVersion==20,"internal version subset");
        Require(I()==0,"source render data unsupported");Require(I()==0,"optimization rows unsupported");Require(I() is 0 or 1,"simplification flag");Require(I() is 0 or 1,"proxy flag");Require(I()==1,"only one LOD verified");
        int rawFlags=I(),rawCount=I(),rawSize=I();I();Require(rawFlags==0&&rawCount==0&&rawSize==0,"nonempty raw triangle bulk unsupported");
        int sectionsCount=Count(256,"section");Require(sectionsCount>0,"empty sections");var sections=new StaticMeshSection[sectionsCount];var ranges=new (int Min,int Max)[sectionsCount];
        for(int s=0;s<sectionsCount;s++){
            int start=pos,material=I(),collision=I(),oldCollision=I(),shadow=I(),first=I(),triangles=I(),min=I(),max=I();I();
            Require(collision is 0 or 1&&oldCollision is 0 or 1&&shadow is 0 or 1,"section flags");int fragments=Count(4096,"fragment");
            for(int f=0;f<fragments;f++){int startIndex=I(),primitives=I();Require(startIndex>=first&&primitives>=0&&(long)startIndex+3L*primitives<=(long)first+3L*triangles,"fragment range");}
            Require(B()==0,"platform section data unsupported");
            Require(first>=0&&triangles>=0&&min>=0&&max>=min,"section ranges");ranges[s]=(min,max);sections[s]=new(material,first,triangles,data.Slice(start,pos-start));
        }
        Require(I()==12,"position stride");int vertices=Count(65536,"vertex");Require(vertices>0,"empty vertices");var positions=Bulk(12,vertices);
        int sets=I(),stride=I(),attributesCount=I(),full=I();
        Require(sets is >=1 and <=4 && stride==8+4*sets && attributesCount==vertices && full==0,
            $"unverified vertex stream (UVs {sets}, stride {stride}, count {attributesCount}/{vertices}, precision {full})");
        var attributes=Bulk(stride,vertices);
        int colorStride=I(),colorsCount=I();ReadOnlyMemory<byte> colors=ReadOnlyMemory<byte>.Empty;
        if(colorsCount!=0){Require(colorStride==4&&colorsCount==vertices,"color stream extent");var color=Bulk(4,vertices);colors=data.Slice(color.Offset,checked(color.Count*4));}
        else Require(colorStride is 0 or 4,"empty color stride");
        Require(I()==vertices,"LOD vertex count");var primary=Bulk(2);Require(primary.Count>0&&primary.Count%3==0,"primary triangles");var indices=new ushort[primary.Count];int prefix=0;
        for(int i=0;i<indices.Length;i++){ushort index=BinaryPrimitives.ReadUInt16LittleEndian(data.Span[(primary.Offset+2*i)..]);Require(index<vertices,"index outside vertices");indices[i]=index;prefix=Math.Max(prefix,index+1);}
        int covered=0;foreach(var pair in sections.Select((section,index)=>(section,index)).OrderBy(p=>p.section.FirstIndex)){
            var section=pair.section;Require(section.FirstIndex==covered&&section.Triangles<=(primary.Count-covered)/3,"section coverage");int end=checked(covered+section.Triangles*3);var range=ranges[pair.index];Require(range.Max<vertices,"section vertex bounds");
            for(int i=covered;i<end;i++)Require(indices[i]>=range.Min&&indices[i]<=range.Max,"section index outside declared bounds");covered=end;
        }
        Require(covered==primary.Count,"sections omit primary indices");return new(data,vertices,prefix,sets,stride,false,sections,indices,positions.Offset,attributes.Offset,primary.Offset,pos,8,colors);
    }
}
