using System.Numerics;
using helengine;
using helengine.animation.runtime;
using helengine.demake.unreal3;
using helengine.skinning.runtime;
using Rare = helengine.demake.unreal3.Program;

namespace helengine.demake.play;

/// <summary>HELE topology and UVs remain authoritative. Augment the checked stream with
/// the palette and weights from its matching CAFF, then let Helengine evaluate and deform it.</summary>
sealed class GardenSkin : IDisposable
{
    readonly ModelAsset model;
    readonly SkinnedModel skin;
    readonly RuntimeModel runtime;
    readonly Dictionary<string,HierarchyAnimationClipAsset> clips=[];
    public Entity Node { get; }
    public long Poses { get;private set; }
    static float3 V(Vector3 v)=>new(v.X,v.Y,v.Z);

    public GardenSkin(PlayWorld world,GardenAssets assets,string name,byte[] modelData,byte[] gpuData,
        Dictionary<string,byte[]> motions,
        Func<int,int,RuntimeMaterial?> shade,Matrix4x4 transform,Func<int,bool>? useSecondaryUv=null,
        Func<int,int,bool>? includeDraw=null)
    {
        var definition=new RareAnimation(motions.First().Value);
        var skeleton=definition.Skeleton ?? throw new InvalidDataException("Missing rig pivots.");
        var streams=Rare.RareSkin(modelData,gpuData,definition.JointCount,definition.Skeleton);
        var joints=skeleton.Select((s,j)=>new BindJoint($"bone{j}",s.Parent,
            new BonePose(V(s.Bind),float4.Identity))).ToArray();
        var positions=new List<float3>();
        var uvs=new List<float2>();
        var indices=new List<uint>();
        var slots=new List<ModelSubmeshAsset>();
        var materials=new List<RuntimeMaterial>();
        var points=new List<SkinPoint>();
        var offsets=new List<int>{0};
        var catalog=assets.Entries.Where(a=>a.IsModel && a.Name.Split(',')[0]==name)
            .ToDictionary(a=>int.Parse(Path.GetFileNameWithoutExtension(a.Id).Split('-')[^1]));
        if(catalog.Count!=streams.Length)throw new InvalidDataException("Stream count mismatch "+name);
        for(int i=0;i<streams.Length;i++)
        {
            var stream=streams[i];
            var material=shade(i,0);
            if(material==null)continue;
            using var element=assets.LoadModel(catalog[i].Id);
            if(element.Positions.Length!=stream.Weights.Length ||
                !(element.Indices32 is {Length:>0}?element.Indices32:element.Indices16.Select(x=>(uint)x)).SequenceEqual(stream.Indices))
                throw new InvalidDataException("Skin topology mismatch "+element.Id);
            int start=positions.Count;
            var second=useSecondaryUv?.Invoke(i)==true
                ? stream.SecondaryUv ?? throw new InvalidDataException("Missing secondary UVs "+element.Id)
                : null;
            for(int vertex=0;vertex<element.Positions.Length;vertex++)
            {
                var v=element.Positions[vertex];
                var p=stream.Positions;
                if(v!=new float3(p[vertex*3],p[vertex*3+1],p[vertex*3+2]))
                    throw new InvalidDataException("Skin reference vertex mismatch "+element.Id);
                positions.Add(v);
                uvs.Add(second!=null?new float2(second[2*vertex],second[2*vertex+1]):
                    element.TexCoords is {Length:>0}?element.TexCoords[vertex]:new float2(0,0));
                foreach(var influence in stream.Weights[vertex])
                    points.Add(new(influence.Joint,influence.Weight,v-joints[influence.Joint].Bind.Translation));
                offsets.Add(points.Count);
            }
            int first=0;
            for(int draw=0;draw<stream.DrawLengths.Length;draw++)
            {
                int length=stream.DrawLengths[draw];
                if(includeDraw==null || includeDraw(i,draw))
                {
                    slots.Add(new(){IndexStart=indices.Count,IndexCount=length,MaterialSlotName=$"slot{i}_{draw}"});
                    materials.Add(draw==0?material:shade(i,draw) ?? throw new InvalidDataException("Missing skin surface."));
                    foreach(var ix in stream.Indices.AsSpan(first,length))indices.Add((uint)start+ix);
                }
                first+=length;
            }
            if(first!=stream.Indices.Length)throw new InvalidDataException("Draw ranges do not cover the stream.");
        }
        string id="garden/"+name+".hmodel";
        model=new ModelAsset {Id=id,RuntimeAssetId=RuntimeAssetIdGenerator.Generate(id),
            Positions=positions.ToArray(),Normals=Enumerable.Repeat(float3.UnitY,positions.Count).ToArray(),
            TexCoords=uvs.ToArray(),Indices32=indices.ToArray(),Indices16=[],Submeshes=slots.ToArray()};
        try
        {
            skin=new SkinnedModel(world.Core,model,new SkinBinding(id,joints,offsets.ToArray(),points.ToArray()));
            foreach(var motion in motions)
            {
                var source=new RareAnimation(motion.Value);
                var map=GardenMotionMap.SourceJoints(skeleton,source.Skeleton);
                clips.Add(motion.Key,Bake(source,joints,map));
            }
            runtime=world.Mesh(model);
            Node=world.Place(name,runtime,materials.ToArray(),transform);
        }
        catch
        {
            foreach(var clip in clips.Values)clip.Dispose();
            skin?.Dispose();
            model.Dispose();
            throw;
        }
    }

    static HierarchyAnimationClipAsset Bake(RareAnimation clip,BindJoint[] joints,int[] map)
    {
        int count=clip.FrameCount;
        if(Math.Abs(clip.Duration*60-count)>1.001f)throw new InvalidDataException("Unexpected sample rate.");
        var output=new HierarchyAnimationClipAsset {Duration=clip.Duration,Tracks=new HierarchyAnimationTrack[joints.Length]};
        for(int j=0;j<joints.Length;j++)
            output.Tracks[j]=new(){ TargetPath=joints[j].Path,
                PositionTimes=new double[count],PositionValues=new float3[count],
                RotationTimes=new double[count],RotationValues=new float4[count]};
        var scratch=new RareAnimation.Sample[joints.Length];
        for(int i=0;i<count;i++)
        {
            clip.Decode(i,scratch);
            for(int j=0;j<joints.Length;j++)
            {
                var track=output.Tracks[j];
                int from=map[j];
                var value=scratch[from];
                var q=value.Rotation;
                track.PositionTimes[i]=track.RotationTimes[i]=i/60d;
                track.PositionValues[i]=V(clip.Skeleton[from].Local+value.Translation);
                track.RotationValues[i]=new(q.X,q.Y,q.Z,q.W);
            }
        }
        return output;
    }

    public double Duration(string motion)=>clips[motion].Duration;
    public void Animate(string motion,double seconds,bool loop=false)
    {
        var clip=clips[motion];
        double at=Math.Max(0,seconds);
        skin.Sample(clip,loop?at%clip.Duration:Math.Min(at,clip.Duration));
        if(!runtime.TryUpdateSkinnedVertices(skin.Model))
            throw new InvalidOperationException("Helengine rejected updated skin "+model.Id);
        Poses++;
    }

    public void Dispose()
    {
        foreach(var clip in clips.Values)clip.Dispose();
        skin.Dispose();
        model.Dispose();
    }
}
