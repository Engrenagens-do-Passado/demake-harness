using System.Numerics;
using helengine.animation.runtime;
using helengine.demake.unreal3;
using helengine.skinning.runtime;

namespace helengine.demake.play;

/// <summary>One independently posed UE3 instance. The world owns the model, rig and materials.</summary>
public sealed class PlaySkin
{
    public Entity Entity {get;}
    readonly SkinnedModel rig;
    readonly RuntimeModel mesh;
    readonly HierarchyAnimationClipAsset bind;
    readonly float scale;
    readonly bool yRight;
    readonly (int Joint,BonePose Local)[] overrides;
    NativeName[]? active;
    int[] mapping=[];
    public BonePose Joint(int index)=>rig.Pose[index];

    internal PlaySkin(Entity entity,SkinnedModel rig,RuntimeModel mesh,HierarchyAnimationClipAsset bind,float scale,bool yRight)
    {
        Entity=entity;this.rig=rig;this.mesh=mesh;this.bind=bind;this.scale=scale;this.yRight=yRight;
        overrides=new (int,BonePose)[rig.Pose.Length];
    }

    /// <summary>Match by FName. Unmatched bones keep the local bind pose. Tracks must be immutable.</summary>
    public void Animate(AnimSequence clip,NativeName[] tracks,float seconds,bool loop=false,bool conjugateChildren=false)
    {
        if(tracks.Length!=clip.TrackCount)throw new InvalidDataException("Track count does not match animation.");
        if(!ReferenceEquals(tracks,active))
        {
            var lookup=tracks.Select((t,i)=>(t.Text,i)).ToDictionary(t=>t.Text,t=>t.i,StringComparer.OrdinalIgnoreCase);
            mapping=rig.Binding.Joints.Select(j=>lookup.GetValueOrDefault(j.Path,-1)).ToArray();
            if(mapping.All(t=>t<0))throw new InvalidDataException("No animation tracks match the skeleton.");
            active=tracks;
        }
        int n=0;
        for(int i=0;i<mapping.Length;i++)
        {
            if(mapping[i]<0)continue;
            var sample=clip.Sample(mapping[i],seconds,loop);
            if(conjugateChildren && i>0)sample.Rotation=Quaternion.Conjugate(sample.Rotation);
            overrides[n++]=(i,Local(sample.Translation,sample.Rotation,scale,yRight));
        }
        Pose(overrides.AsSpan(0,n));
    }

    /// <summary>Apply selected local joints in engine coordinates over the reference pose.</summary>
    public void Pose(ReadOnlySpan<(int Joint,BonePose Local)> locals)
    {
        rig.Sample(bind,0,locals);
        if(!mesh.TryUpdateSkinnedVertices(rig.Model))throw new NotSupportedException("Renderer rejected skin pose.");
    }

    internal static float3 Point(Vector3 p,bool right)=>new(p.X,p.Z,right?p.Y:-p.Y);
    internal static BonePose Local(Vector3 p,Quaternion q,float scale,bool right)
    {
        q=Quaternion.Normalize(q);
        float sign=right?-1:1;
        return new(Point(p*scale,right),new(q.X*sign,q.Z*sign,-q.Y,q.W));
    }
}

public sealed partial class PlayWorld
{
    /// <summary>Source local mesh coordinates. Apply component origin and rotation via the returned Entity.
    /// The material callback receives the slot index in the SkeletalMesh material table.</summary>
    public PlaySkin Skin(string label,SkeletalMeshLod mesh,Func<int,RuntimeMaterial> material,float scale=1,bool yRight=true)
    {
        if(!float.IsFinite(scale)||scale<=0)throw new ArgumentOutOfRangeException(nameof(scale));
        var joints=new BindJoint[mesh.Bones.Length];
        var bind=new HierarchyAnimationClipAsset { Tracks=new HierarchyAnimationTrack[joints.Length] };
        for(int i=0;i<joints.Length;i++)
        {
            var b=mesh.Bones[i];
            int parent=i==0?-1:b.Parent;
            var pose=PlaySkin.Local(b.Translation,b.Rotation,scale,yRight);
            joints[i]=new(b.Name.Text,parent,parent<0?pose:joints[parent].Bind.Compose(pose));
            bind.Tracks[i]=new() { TargetPath=b.Name.Text,PositionTimes=[0],PositionValues=[pose.Translation],
                RotationTimes=[0],RotationValues=[pose.Rotation] };
        }
        release.Push(bind.Dispose);
        string id="play/skin"+meshes+".hmodel";
        var sections=mesh.Sections.Where(s=>s.Triangles!=0).OrderBy(s=>s.FirstIndex).ToArray();
        var model=new ModelAsset {
            Id=id,RuntimeAssetId=RuntimeAssetIdGenerator.Generate(id),
            Positions=new float3[mesh.Vertices],Normals=new float3[mesh.Vertices],TexCoords=new float2[mesh.Vertices],
            Indices16=mesh.Indices.ToArray(),Indices32=[],
            Submeshes=sections.Select(s=>new ModelSubmeshAsset {
                MaterialSlotName="m"+s.Material,IndexStart=s.FirstIndex,IndexCount=s.Triangles*3
            }).ToArray()
        };
        release.Push(model.Dispose);
        var offsets=new int[mesh.Vertices+1];
        var points=new List<SkinPoint>();
        for(int i=0;i<mesh.Vertices;i++)
        {
            var pos=model.Positions[i]=PlaySkin.Point(mesh.Position(i)*scale,yRight);
            var normal=mesh.PackedNormal(i);
            model.Normals[i]=PlaySkin.Point(Vector3.Normalize(new Vector3(normal[0],normal[1],normal[2])-new Vector3(127.5f)),yRight);
            var uv=mesh.UV(i);
            model.TexCoords[i]=new(uv.X,uv.Y);
            int sum=0;
            for(int j=0;j<4;j++)sum+=mesh.Weight(i,j);
            if(Math.Abs(sum-255)>2)throw new InvalidDataException("Invalid packed influences.");
            for(int j=0;j<4;j++)
            {
                int weight=mesh.Weight(i,j);
                if(weight==0)continue;
                int joint=mesh.Joint(i,j);
                var basis=joints[joint].Bind;
                points.Add(new(joint,(float)weight/sum,float4.RotateVector(pos-basis.Translation,float4.Inverse(basis.Rotation))));
            }
            offsets[i+1]=points.Count;
        }
        var rig=new SkinnedModel(core,model,new SkinBinding(id,joints,offsets,points.ToArray()));
        release.Push(rig.Dispose);
        var resource=Mesh(model);
        var entity=Place(label,resource,sections.Select(s=>material(s.Material)).ToArray(),Matrix4x4.Identity);
        return new(entity,rig,resource,bind,scale,yRight);
    }
}
