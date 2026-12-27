using System.Buffers.Binary;
using System.Numerics;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    internal readonly record struct RareInfluence(int Joint,float Weight);
    internal sealed record RareSkinStream(float[] Positions,uint[] Indices,RareInfluence[][] Weights,
        int[] DrawLengths,float[]? SecondaryUv);

    /// <summary>Resolve a local byte palette separately for every draw. Skin import is opt-in.
    /// A rigid stream, unknown shader, or different palette on a shared vertex rejects this asset.</summary>
    internal static RareSkinStream[] RareSkin(byte[] metadata,byte[] gpu,int joints,
        RareAnimation.Joint[]? skeleton=null)
    {
        if(joints is <1 or >4096) throw new ArgumentOutOfRangeException(nameof(joints));
        if(skeleton!=null && skeleton.Length!=joints) throw new InvalidDataException("Unexpected pose size.");
        var streams = new Dictionary<int,RareInfluence[][]>();
        var secondary=new Dictionary<int,float[]?>();
        var palettes = new Dictionary<int,int[]>();
        var temporary=new RareInfluence[6];
        var lengths = new Dictionary<int,List<int>>();
        void Draw(RareBuffer buffer,int parent,int first)
        {
            int Read(int p)=>RareValue(metadata,p);
            if(!lengths.TryGetValue(buffer.Number,out var counts))lengths.Add(buffer.Number,counts=[]);
            counts.Add(buffer.Indices.Count-first);
            // Some models put a palette above several vertex streams. Others split a single
            // vertex stream over several palettes. Parent links were verified by RareModels.
            int node=parent;
            while(node!=0 && metadata[node]!=5) node=Read(node+12);
            if(node==0 || node>metadata.Length-24)throw new InvalidDataException("Missing bone palette.");
            if(!palettes.TryGetValue(node,out var palette))
                palettes.Add(node,palette=RarePalette(metadata,node,joints,skeleton));
            var layout=RareWeightLayout(gpu,buffer.Shader,buffer.Stride);
            if(!streams.TryGetValue(buffer.Number,out var output))
            {
                streams.Add(buffer.Number,output=new RareInfluence[buffer.Count][]);
                secondary.Add(buffer.Number,RareSecondaryUv(gpu,buffer,layout.Offset));
            }
            for(int i=first;i<buffer.Indices.Count;i++)
            {
                int vertex=(int)buffer.Indices[i];
                int position=buffer.VertexOffset+buffer.Stride*vertex+layout.Offset;
                float sum=0;
                Span<RareInfluence> values=temporary;
                int used=0;
                for(int j=0;j<layout.Count;j++)
                {
                    float weight=(float)BinaryPrimitives.ReadHalfBigEndian(gpu.AsSpan(position+layout.Bytes+2*j));
                    if(!float.IsFinite(weight) || weight<0 || weight>1)throw new InvalidDataException("Bad vertex weight.");
                    if(weight==0)continue;
                    // The first fetched component is the low byte of a big-endian 32-bit word.
                    int index=gpu[position+(j^3)];
                    if(index>=palette.Length)throw new InvalidDataException("Bad local bone index.");
                    values[used++]=new(palette[index],weight);
                    sum+=weight;
                }
                if(Math.Abs(1-sum)>.002f)throw new InvalidDataException("Unnormalized vertex weights.");
                for(int j=0;j<used;j++)values[j]=values[j] with {Weight=values[j].Weight/sum};
                if(output[vertex]==null)output[vertex]=values[..used].ToArray();
                else if(!values[..used].SequenceEqual(output[vertex]))
                    throw new InvalidDataException("Conflicting palettes at shared vertex.");
            }
        }
        var meshes=RareModels("skin",metadata,gpu,onDraw:Draw);
        return meshes.Select((mesh,i)=>
        {
            var weights=streams[i];
            if(weights.Any(row=>row==null))throw new InvalidDataException("Unreferenced skin vertex.");
            return new RareSkinStream(mesh.Positions,mesh.Indices,weights,lengths[i].ToArray(),secondary[i]);
        }).ToArray();
    }

    // Some shaders read detail UVs first, then a second pair immediately
    // before the bone indices. Keep the choice of diffuse UVs at the call site.
    static float[]? RareSecondaryUv(byte[] gpu,RareBuffer b,int weightOffset)
    {
        if(b.UvOffset<12 || b.UvOffset+8!=weightOffset || weightOffset>b.Stride)return null;
        int start=b.Shader+12*(BinaryPrimitives.ReadUInt16BigEndian(gpu.AsSpan(b.Shader+2))&4095);
        int pairs=0;
        for(int i=0;i<16 && pairs<2;i++)
        {
            int p=start+i*12;
            if(p>gpu.Length-12)return null;
            uint op=BinaryPrimitives.ReadUInt32BigEndian(gpu.AsSpan(p));
            uint fmt=BinaryPrimitives.ReadUInt32BigEndian(gpu.AsSpan(p+4));
            uint field=BinaryPrimitives.ReadUInt32BigEndian(gpu.AsSpan(p+8));
            if((op&0x8001f)!=0x80000 || (field&255)*4!=b.Stride)return null;
            if((field>>8)*4==b.UvOffset+4*pairs && (fmt&0x3f0fff)==0x1f0b01)pairs++;
            else if(pairs>0)return null;
        }
        if(pairs!=2)return null;
        var result=new float[2*b.Count];
        for(int i=0;i<b.Count;i++)
            for(int a=0;a<2;a++)
            {
                int p=b.VertexOffset+b.Stride*i+b.UvOffset+4+2*a;
                float v=(float)BinaryPrimitives.ReadHalfBigEndian(gpu.AsSpan(p));
                if(!float.IsFinite(v))throw new InvalidDataException("Invalid secondary UV.");
                result[2*i+a]=v;
            }
        return result;
    }

    // In the 4.01 variant a palette may include extra, rigid groups. Each entry
    // names its parent joint and a local offset to the group's bind-space AABB
    // center. Collapse only those verified attachments to the parent for skinning.
    static int[] RarePalette(byte[] data,int node,int joints,RareAnimation.Joint[]? skeleton)
    {
        int I(int p)=>RareValue(data,p);
        int counts=I(node+16),total=counts>>16,direct=counts&65535,table=I(node+20);
        if(total is <1 or >256 || direct<1 || direct>total || table>data.Length-total*2)
            throw new InvalidDataException("Invalid bone palette.");
        var palette=new int[total];
        for(int i=0;i<total;i++)
        {
            palette[i]=BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(table+2*i));
            if(i<direct && palette[i]>=joints)throw new InvalidDataException("Bad skeleton joint.");
        }
        if(total==direct)return palette;
        int transforms=I(20);
        if(skeleton==null || transforms==0xb0 || transforms>(data.Length-120)/52)
            throw new InvalidDataException("Missing auxiliary pose.");
        int header=24+52*transforms,start=I(header+84),entries=I(header+88);
        if(I(header+28)!=joints || entries!=total-direct || I(header+92)!=joints+entries ||
            start<header+96 || start>data.Length-entries*72)
            throw new InvalidDataException("Invalid auxiliary joint table.");
        float F(int p)=>BinaryPrimitives.ReadSingleBigEndian(data.AsSpan(p));
        Vector3 V(int p)=>new(F(p),F(p+4),F(p+8));
        for(int i=0;i<entries;i++)
        {
            int p=start+72*i,source=I(p),target=I(p+4);
            if(source>=joints || target!=joints+i || palette[direct+i]!=target)
                throw new InvalidDataException("Invalid auxiliary joint link.");
            var center=V(p+8);
            var local=V(p+20);
            var lo=V(p+32);
            var hi=V(p+44);
            if(lo.X>hi.X || lo.Y>hi.Y || lo.Z>hi.Z ||
                !(Vector3.DistanceSquared(center,(lo+hi)*.5f)<=.000001f) ||
                !(Vector3.DistanceSquared(center,skeleton[source].Bind+local)<=.000001f))
                throw new InvalidDataException("Auxiliary joint does not match its bind pose.");
            palette[direct+i]=source;
        }
        return palette;
    }

    // Share the vfetch layout accepted by RareUvOffset. Only support adjacent byte-index
    // and half-weight fetches, including the observed 4+2 split for six influences.
    static (int Offset,int Bytes,int Count) RareWeightLayout(byte[] gpu,int shader,int stride)
    {
        int start=shader+12*(BinaryPrimitives.ReadUInt16BigEndian(gpu.AsSpan(shader+2))&4095);
        int Format(int instruction,int offset)
        {
            if(instruction>gpu.Length-12)return -1;
            var bytes=gpu.AsSpan(instruction);
            uint op=BinaryPrimitives.ReadUInt32BigEndian(bytes);
            uint field=BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]);
            return (op&0x8001f)==0x80000 && (field&255)*4==stride && (field>>8)*4==offset
                ? (int)(BinaryPrimitives.ReadUInt32BigEndian(bytes[4..])&0x3f0fff) : -1;
        }
        for(int i=0;i<16;i++)
        {
            int p=start+i*12;
            if(p>gpu.Length-12)break;
            int offset=(int)(BinaryPrimitives.ReadUInt32BigEndian(gpu.AsSpan(p+8))>>8)*4;
            int format=Format(p,offset);
            if(format<0)break;
            if(offset<12)continue;
            int next=Format(p+12,offset+4);
            if(format==0x060b08 && next==0x1f0b01 && offset<=stride-8)return (offset,4,2);
            if(format==0x060688 && next==0x2004c1 && offset<=stride-12)return (offset,4,4);
            if(format==0x060688 && next==0x060b08 && offset<=stride-20 &&
                Format(p+24,offset+8)==0x2004c1 && Format(p+36,offset+16)==0x1f0b01)return (offset,8,6);
        }
        throw new InvalidDataException("No supported bone and weight fetch pair.");
    }
}
