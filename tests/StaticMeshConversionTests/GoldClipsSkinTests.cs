#if HELENGINE_SCENE_COOK
using helengine;
using helengine.animation.runtime;
using helengine.demake.windows;
using helengine.directx11;
using helengine.files;
using helengine.events.runtime;
using helengine.skinning.runtime;
using System.Text.Json;

internal static class GoldClipsSkinTests
{
    const string Stem = "studio/sample/triangle";

    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidDataException("Animated mesh test failed at " + detail);
    }

    static void Reject<T>(Action operation, string detail) where T : Exception
    {
        try { operation(); }
        catch (T) { return; }
        throw new InvalidDataException("Animated mesh accepted " + detail);
    }

    /// <summary>Produces a HELE clip, binding and mesh from synthetic input.</summary>
    static HierarchyAnimationClipAsset Prepare(string root)
    {
        var (model,group) = GoldClipsTests.Fixture();
        string file = Path.Combine(root,"sample.mdl");
        File.WriteAllBytes(file,model);
        File.WriteAllBytes(Path.Combine(root,"sample01.mdl"),group);
        BindJoint[] joints=[new("Root",-1,BonePose.Identity),new("Root/Hand%20L",0,BonePose.Identity)];
        var library=GoldClips.Convert(file,root,joints,model,"studio/sample/");
        var metadata = new TextAsset
        {
            Id="studio/sample/studio.htext",
            Text=JsonSerializer.Serialize(new
            {
                textures=Array.Empty<object>(), families=new int[][] { [] }, models=Array.Empty<object>(),
                clips=library with { Clips=library.Clips.Reverse().ToArray() }
            })
        };
        using (var output=File.Open(Path.Combine(root,metadata.Id),FileMode.CreateNew,FileAccess.Write))
            EditorAssetBinarySerializer.Serialize(output,metadata);
        using var mesh=new ModelAsset
        {
            Id=Stem+".hmodel",
            Positions=[float3.Zero,float3.UnitX,float3.UnitY],
            Normals=[float3.UnitZ,float3.UnitZ,float3.UnitZ],
            TexCoords=[new(0,0),new(1,0),new(0,1)],
            Submeshes=[new() {MaterialSlotName="cloth",IndexStart=0,IndexCount=3}],
            Indices16=[],Indices32=[0,1,2]
        };
        using(var output=File.Open(Path.Combine(root,mesh.Id),FileMode.CreateNew,FileAccess.Write))
            EditorAssetBinarySerializer.Serialize(output,mesh);
        using var binding=new SkinBinding(mesh.Id,joints,[0,1,2,3],
            [new(0,1,float3.Zero),new(0,1,float3.UnitX),new(0,1,float3.UnitY)]);
        using(var output=File.Open(Path.Combine(root,Stem+".hskin"),FileMode.CreateNew,FileAccess.Write))
            BspSceneSkinSerializer.Serialize(output,binding);
        using var input=File.OpenRead(Path.Combine(root,library.Clips[0].Asset.Id));
        return HierarchyAnimationClipReader.Deserialize(input);
    }

    static void Blend(Core core, IContentStreamSource content, SkinnedMeshInstance instance)
    {
        var definition=new AnimatedModelDefinition(core.ContentManager,"studio/sample/studio.htext");
        var sequence=definition[1];
        var range=sequence.BlendRange ?? throw new InvalidDataException("Missing blend range.");
        Check(definition[0].BlendRange==null && definition[1,1].BlendRange==null &&
            range.Angular && range.Start==-45 && range.End==45 && range.Alternate==definition[1,1],"paired metadata");
        Check(range.Weight(-90)==0 && range.Weight(0)==127/255f && range.Weight(90)==1 &&
            range.Weight(315)==0 && range.Weight(-315)==1,"angular wrap, truncation and limits");
        var linear=range with { Angular=false };
        Check(linear.Weight(315)==1 && linear.Weight(-315)==0,"linear clamp");
        Reject<ArgumentOutOfRangeException>(()=>range.Weight(float.NaN),"non-finite controller");
        Reject<InvalidDataException>(()=>(range with { End=range.Start }).Weight(1),"zero span");
        using var lowFile=content.OpenRead(sequence.Asset);
        using var highFile=content.OpenRead(range.Alternate.Asset);
        using var low=HierarchyAnimationClipReader.Deserialize(lowFile);
        using var high=HierarchyAnimationClipReader.Deserialize(highFile);
        // The fixture moves the root from 11 to 13 authored units. Keep the original, borrowed material.
        instance.Pose(low,0,[new JointLayer(high,0,[0,1],.25f)]);
        Check(Math.Abs((double)instance.Mesh.Model.BoundsMin.X-11.5*.0254)<1e-6,"synchronized local translation");
        low.Tracks[0].RotationValues[0]=float4.Identity;
        float4.CreateFromAxisAngle(float3.UnitZ,MathF.PI/2,out var quarterTurn);
        high.Tracks[0].RotationValues[0]=quarterTurn;
        instance.Pose(low,0,[new JointLayer(high,0,[0,1],.25f)]);
        Check(Math.Abs((double)instance.Mesh.Model.BoundsMin.X-(11.5*.0254-Math.Sin(Math.PI/8)))<1e-6 &&
            Math.Abs((double)instance.Mesh.Model.BoundsMax.X-(11.5*.0254+Math.Cos(Math.PI/8)))<1e-6,
            "quarter weight of a 90 degree turn must be 22.5 degrees");
        using var clock=new EventTimeline<Action>();
        clock.Fired+=(_,fire)=>fire();
        using var playback=new AnimationPlayback(clock,100);
        int marks=0;
        playback.Marked+=_=>marks++;
        Reject<InvalidOperationException>(()=>playback.SetBlend(0),"blend before Play");
        playback.Play(sequence with { Events=[new AnimationMark(0,7,0,"",0)] });
        playback.SetBlend(-45);
        playback.SetBlend(0);
        playback.SetBlend(45);
        clock.AdvanceTo(0);
        Check(marks==1 && clock.Count==0,"one timeline for paired takes");
        playback.Play(definition[0]);
        Reject<InvalidOperationException>(()=>playback.SetBlend(0),"unpaired sequence");
        playback.Stop();
        Reject<InvalidOperationException>(()=>playback.SetBlend(0),"stopped playback");
    }

    /// <summary>Exercises the engine renderer with no window, input backend, game logic or installed game.</summary>
    public static void Run(string root)
    {
        Check(Path.IsPathFullyQualified(root) && !Path.Exists(root),"fresh absolute output path");
        BspSceneSkinTests.Run();
        Directory.CreateDirectory(root);
        using var clip=Prepare(root);
        var content=new HostFileSystemContentStreamSource(root);
        using var core=new Core(new CoreInitializationOptions { ContentStreamSource=content });
        var renderer=new DirectX11Renderer3D();
        core.Initialize(renderer,renderer.Render2D,null,new PlatformInfo("windows","1"));
        using var material=new RuntimeMaterial { LightingModel=RuntimeMaterialLightingModel.Unlit };
        Reject<ArgumentException>(()=>SkinnedMeshInstance.Open(core,content,Stem,[]),"missing material slot");
        RuntimeMaterial[] slots=[material];
        using var a=SkinnedMeshInstance.Open(core,content,Stem,slots);
        using var b=SkinnedMeshInstance.Open(core,content,Stem,slots);
        Check(a.Entity.Components.Single()==a.Mesh && a.Mesh.Model!=b.Mesh.Model,"two private models");
        Check(a.Mesh.Materials!=slots && a.Mesh.Materials[0]==material,"borrowed material");
        var resource=(DirectX11ModelResource)a.Mesh.Model;
        var buffer=resource.VertexBuffer;
        var indices=resource.IndexBuffer;
        a.Entity.LocalPosition=new float3(4,5,6);
        Blend(core,content,a);
        a.Pose(clip,.125);
        Check(a.Mesh.Model==resource && resource.VertexBuffer==buffer && resource.IndexBuffer==indices,"stable GPU allocation");
        Check(Math.Abs((double)resource.BoundsMin.X-9.75*.0254)<1e-6,"interpolated bounds");
        Check(a.Entity.LocalPosition.Equals(new float3(4,5,6)) && b.Mesh.Model.BoundsMin.X==0,"independent placement");
        using var invalid=new HierarchyAnimationClipAsset();
        Reject<ArgumentException>(()=>a.Pose(invalid,0),"incompatible clip");
        a.Dispose();
        Check(buffer.IsDisposed && indices.IsDisposed,"GPU disposal");
        Reject<ObjectDisposedException>(()=>a.Pose(clip,.5),"disposed update");
        b.Pose(clip,1);
        Check(Math.Abs((double)b.Mesh.Model.BoundsMin.X-12*.0254)<1e-6 && b.Mesh.Materials[0]==material,
            "independent lifetime and final frame");
        Console.WriteLine($"GOLD_SKIN_OK renderer={renderer.GetType().Name} instances=2 pose=OK lifetime=OK blend=OK");
    }
}
#endif
