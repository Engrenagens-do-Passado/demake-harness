using System.Text;
using helengine.files;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    /// <summary>Inline rigid XModel LOD0 in a decompressed IWffu100 v5 PC zone.
    /// The caller must validate the zone revision and supply its known name offset.
    /// Vertex streams are already in the bind position. There is no animated pose.</summary>
    public static ModelAsset ReadIw3Rigid(byte[] zone,int nameOffset,string name,string id)
    {
        ArgumentNullException.ThrowIfNull(zone);
        Check(nameOffset>=220 && nameOffset<zone.Length && !string.IsNullOrEmpty(name) &&
            name.Length<128 && name.All(c=>c is >' ' and <'\x7f'),"Invalid XModel name");
        int header=nameOffset-220;
        byte[] encoded=Encoding.ASCII.GetBytes(name+"\0");
        Check(zone.AsSpan(nameOffset).StartsWith(encoded) && I(zone,header)==-1,"Mismatched XModel");
        int bones=zone[header+4],roots=zone[header+5],count=zone[header+6],lod0=U(zone,header+44);
        Check(bones>=roots && roots>0 && count>0 && lod0>0 && lod0<=count && U(zone,header+46)==0
            && zone[header+196] is >=1 and <=4 && I(zone,header+32)==-1,"Unsupported XModel header");
        int cursor=nameOffset;
        int Take(int bytes)
        {
            Check(bytes>=0 && bytes<=zone.Length-cursor,"Truncated XModel");
            cursor+=bytes;
            return cursor-bytes;
        }
        Take(encoded.Length);
        // Bone names, relative parents, compressed quaternions, translations, classifications and rest poses.
        int children=bones-roots;
        int[] sizes=[2*bones,children,8*children,16*children,bones,32*bones];
        for(int i=0;i<sizes.Length;i++)
        {
            int token=I(zone,header+8+i*4);
            Check(token==(sizes[i]==0?0:-1),"Shared or missing XModel bone block");
            Take(sizes[i]);
        }
        int surfaces=Take(count*56);
        var mesh=new Mesh();
        for(int part=0;part<lod0;part++)
        {
            int s=surfaces+part*56;
            int nv=U(zone,s+2),nt=U(zone,s+4),lists=I(zone,s+32);
            Check(nv>=3 && nt>0 && lists>0 && lists<=bones && I(zone,s+12)==-1 &&
                I(zone,s+16)==0 && I(zone,s+20)==0 && I(zone,s+24)==0 &&
                I(zone,s+28)==-1 && I(zone,s+36)==-1,"Weighted or shared XSurface");
            int data=Take(32*nv);
            uint first=(uint)mesh.positions.Count;
            for(int j=0;j<nv;j++)
            {
                int v=data+j*32;
                for(int axis=0;axis<3;axis++)
                {
                    float x=F(zone,v+axis*4);
                    Check(x>=F(zone,header+172+axis*4)-.01f && x<=F(zone,header+184+axis*4)+.01f,
                        "Vertex outside XModel bounds");
                }
                mesh.positions.Add(new(F(zone,v),F(zone,v+4),F(zone,v+8)));
                float u=(float)BitConverter.ToHalf(zone,v+20),w=(float)BitConverter.ToHalf(zone,v+22);
                Check(float.IsFinite(u) && float.IsFinite(w),"Invalid XSurface UV");
                mesh.uv.Add(new(u,w));
                float multiplier=(zone[v+27]+192f)/(255f*127f);
                mesh.normals.Add(new((zone[v+24]-127)*multiplier,(zone[v+25]-127)*multiplier,
                    (zone[v+26]-127)*multiplier));
            }
            int refs=Take(lists*12),covered=0;
            for(int j=0;j<lists;j++)
            {
                int item=refs+12*j;
                covered+=U(zone,item+2);
                Check(U(zone,item)%64==0 && U(zone,item)/64<bones && U(zone,item+4)+U(zone,item+6)<=nt,
                    "Bad rigid vertex list");
                int tree=I(zone,item+8);
                if(tree==0)continue;
                Check(tree==-1,"Shared collision tree");
                int block=Take(40),nodes=I(zone,block+24),leaves=I(zone,block+32);
                Check(nodes>=0 && leaves>=0 && nodes<=zone.Length/16 && leaves<=zone.Length/2 &&
                    (nodes==0 || I(zone,block+28)==-1) && (leaves==0 || I(zone,block+36)==-1),
                    "Bad collision tree");
                Take(16*nodes);
                Take(2*leaves);
            }
            Check(covered==nv,"Incomplete XModel rigid lists");
            int start=mesh.indices.Count;
            int indices=Take(6*nt);
            for(int j=0;j<nt*3;j++)
            {
                int index=U(zone,indices+2*j);
                Check(index<nv,"XSurface index outside vertex stream");
                mesh.indices.Add(first+(uint)index);
            }
            mesh.Part(name+"_"+part,start);
        }
        return new ModelAsset {
            Id=id, RuntimeAssetId=RuntimeAssetIdGenerator.Generate(id),
            Positions=mesh.positions.ToArray(), Normals=mesh.normals.ToArray(),
            TexCoords=mesh.uv.ToArray(), Indices16=[], Indices32=mesh.indices.ToArray(),
            Submeshes=mesh.slots.ToArray(), BoundsMin=mesh.positions.Aggregate(float3.Min),
            BoundsMax=mesh.positions.Aggregate(float3.Max)
        };
    }
}
