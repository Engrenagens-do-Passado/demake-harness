using helengine.demake.unreal3;

namespace helengine.demake.play;

/// <summary>
/// Match two orderings of the same hierarchy. No tolerance, nearest-neighbour
/// guesses or rescaling. A non-identical ordering must resolve unambiguously.
/// </summary>
static class GardenMotionMap
{
    public static int[] SourceJoints(RareAnimation.Joint[] target,RareAnimation.Joint[] source)
    {
        if(target.Length!=source.Length)throw new InvalidDataException("Rig size mismatch.");
        int[] result=Enumerable.Range(0,source.Length).ToArray();
        if(target.SequenceEqual(source))return result;
        var used=new bool[source.Length];
        for(int j=0;j<target.Length;j++)
        {
            int parent=target[j].Parent;
            if(parent>=j || parent< -1)throw new InvalidDataException("Unknown parent order.");
            var expected=target[j] with {Parent=parent<0?-1:result[parent]};
            int slot=-1;
            for(int k=0;k<source.Length;k++)
            {
                if(used[k] || !source[k].Equals(expected))continue;
                if(slot!=-1)throw new InvalidDataException($"Ambiguous source joint {j}.");
                slot=k;
            }
            if(slot<0)throw new InvalidDataException($"Missing source joint {j}.");
            result[j]=slot;
            used[slot]=true;
        }
        return result;
    }
}
