#if LONGPLAY
using System.Numerics;
using System.Runtime.CompilerServices;

namespace helengine.demake.unreal3.ReferenceWindow;

// A small deterministic vocabulary for unit-normalized 128 component descriptors.
// Keep the original point order as a tie breaker, including repeated textures.
internal sealed class DescriptorIndex
{
    const int Size=128,Branch=14,Depth=6,Leaves=96;
    sealed record Node(float[] Centers,Node[] Children,int[] Indices);
    readonly float[] values;
    readonly Node root;

    public DescriptorIndex(float[] descriptors)
    {
        if(descriptors.Length==0 || descriptors.Length%Size!=0)throw new ArgumentException("Invalid descriptors");
        values=descriptors;
        root=Build(Enumerable.Range(0,values.Length/Size).ToArray(),0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float Similarity(float[] a,int offset,float[] b,int start)
    {
        Vector<float> s=default,t=default;
        for(int j=0;j<Size;j+=2*Vector<float>.Count)
        {
            s+=new Vector<float>(a,offset+j)*new Vector<float>(b,start+j);
            t+=new Vector<float>(a,offset+j+Vector<float>.Count)*new Vector<float>(b,start+j+Vector<float>.Count);
        }
        return Vector.Sum(s+t);
    }

    Node Build(int[] ids,int depth)
    {
        if(ids.Length<=Leaves || depth==Depth)return new([],[],ids);
        var centers=new float[Branch*Size];
        var next=new float[centers.Length];
        var bins=Enumerable.Range(0,Branch).Select(_=>new List<int>()).ToArray();
        for(int k=0;k<Branch;k++)Array.Copy(values,ids[ids.Length*k/Branch]*Size,centers,k*Size,Size);
        for(int pass=0;pass<5;pass++)
        {
            Array.Clear(next);
            foreach(var bin in bins)bin.Clear();
            foreach(int id in ids)
            {
                float score=-1;
                int best=0;
                for(int k=0;k<Branch;k++)
                {
                    float d=Similarity(values,id*Size,centers,k*Size);
                    if(d>score){score=d;best=k;}
                }
                bins[best].Add(id);
                for(int i=0;i<Size;i++)next[best*Size+i]+=values[id*Size+i];
            }
            for(int k=0;k<Branch;k++)
            {
                float length=MathF.Sqrt(Similarity(next,k*Size,next,k*Size));
                if(length>0)for(int i=0;i<Size;i++)centers[k*Size+i]=next[k*Size+i]/length;
            }
        }
        if(bins.Any(b=>b.Count==ids.Length))return new([],[],ids);
        return new(centers,bins.Select(b=>Build(b.ToArray(),depth+1)).ToArray(),[]);
    }

    public void Find(float[] descriptors,int offset,Span<int> nearest,Span<float> distances)
    {
        if(nearest.Length==0 || nearest.Length!=distances.Length)throw new ArgumentException("Invalid neighbour count");
        distances.Fill(float.PositiveInfinity);
        Search(root,descriptors,offset,nearest,distances,12);
    }

    void Search(Node node,float[] query,int offset,Span<int> nearest,Span<float> distance,int budget)
    {
        if(node.Children.Length==0)
        {
            foreach(int id in node.Indices)
            {
                float d=Math.Max(0,2-2*Similarity(query,offset,values,id*Size));
                if(d>=distance[^1])continue;
                int n=distance.Length-1;
                while(n>0 && d<distance[n-1])
                {
                    nearest[n]=nearest[n-1];distance[n]=distance[n-1];n--;
                }
                nearest[n]=id;
                distance[n]=d;
            }
            return;
        }
        Span<float> scores=stackalloc float[Branch];
        int branches=budget>=5?3:budget>1?2:1;
        for(int i=0;i<Branch;i++)scores[i]=Similarity(query,offset,node.Centers,i*Size);
        for(int k=0;k<branches;k++)
        {
            int top=0;
            for(int i=1;i<Branch;i++)if(scores[i]>scores[top])top=i;
            scores[top]=-1;
            int share=k==0?(budget+1)/2:(budget/2+branches-2)/(branches-1);
            Search(node.Children[top],query,offset,nearest,distance,share);
        }
    }
}
#endif
