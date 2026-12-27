#if HELENGINE_CAMERA_TESTS
using System.Globalization;
using System.Text.Json;
using helengine;
using helengine.character.runtime;
using helengine.desktop.runtime;
using helengine.skinning.runtime;

/// <summary>Read back actual DX11 camera targets for authored first-person geometry. No game or window is opened.</summary>
internal static class GoldViewModelTests
{
    const int Width = 480, Height = 270, Hz = 100;

    static void Check(bool valid, string label)
    {
        if (!valid) throw new InvalidDataException("First-person model check failed at " + label);
    }

    static int Changed(byte[] left,byte[] right)
    {
        int count = 0;
        for (int i=0;i<left.Length;i+=4)
            if (left[i]!=right[i] || left[i+1]!=right[i+1] || left[i+2]!=right[i+2]) count++;
        return count;
    }

    static byte[] Render(Core core,HelengineFrameProbe renderer)
    {
        core.Update(0);
        return renderer.ReadPixels(core,Width,Height);
    }

    static ViewModelMotion Motion() => new(metresPerUnit:.0254f,cycleSeconds:.8,riseFraction:.5f,
        amplitude:.01f,steadyFraction:.3f,minimum:-7,maximum:4,forward:.4f,height:-1,
        degreesPerUnit:new float3(-.5f,-.3f,1));

    static void CheckOverlay(Core core, HelengineFrameProbe renderer, CameraComponent[] cameras, byte[] blank, byte[] rest)
    {
        var world = cameras[0].ClearSettings;
        var layer = cameras[1].ClearSettings;
        try
        {
            // Fill every world depth sample at the near plane, a stronger occluder than even a wall touching the eye.
            cameras[0].ClearSettings = new(true,new float4(.16f,.24f,.38f,1),true,0,false,0);
            byte[] combined = Render(core,renderer);
            // Negative control. Keeping this depth must hide the complete attachment.
            cameras[1].ClearSettings = new(false,float4.Zero,false,1,false,0);
            byte[] behind = Render(core,renderer);
            int visible = Changed(combined,behind);
            Console.WriteLine($"depth visible={visible} background={Changed(blank,behind)}");
            Check(Changed(blank,behind)==Width*Height && visible>100,"clear-depth control");
            for (int i=0;i<rest.Length;i+=4)
            {
                bool wasEmpty = rest.AsSpan(i,3).SequenceEqual(blank.AsSpan(i,3));
                Check(behind.AsSpan(i,3).SequenceEqual(behind.AsSpan(0,3)),"occlusion control");
                Check(combined.AsSpan(i,3).SequenceEqual((wasEmpty ? behind : rest).AsSpan(i,3)),"background and foreground composition");
            }
        }
        finally
        {
            cameras[0].ClearSettings = world;
            cameras[1].ClearSettings = layer;
        }
    }

    static void CheckScene(Core core, string name, CharacterSimulation player, FirstPersonView view,
        AnimatedViewModel model, HelengineFrameProbe renderer, byte[] blank)
    {
        var gameplay = core.ContentManager.Load<TextAsset>(name+"/gameplay.htext",RuntimeContentProcessorIds.TextAsset);
        using var parsed = JsonDocument.Parse(gameplay.Text);
        var root=parsed.RootElement;
        var layout = new SceneLayout(core.ContentManager,root.GetProperty("geometry"));
        var rows = root.GetProperty("entities").Deserialize<KeyValuePair<string,string>[][]>()!;
        int index=Array.FindIndex(rows,fields=>fields.Any(pair=>pair is {Key:"classname",Value:"info_player_start"}));
        Check(index>=0,"no start anchor in "+name);
        var angle = rows[index].FirstOrDefault(pair=>pair.Key=="angle").Value ?? "0";
        player.Frame=new PlatformPose(layout.Anchor(index).RequirePosition()-player.Actor.Center,0);
        player.Yaw=float.Parse(angle,CultureInfo.InvariantCulture)*MathF.PI/180;
        player.Pitch=0;
        view.Update();
        model.Hide();
        model.Apply(view.Pose,FirstPersonView.ForegroundLayer,0,0,0);
        var weapon=Render(core,renderer);
        var scenes=core.SceneManager;
        scenes.LoadScene(name,SceneLoadMode.Single);
        scenes.CommitPendingOperationsAtFrameBoundary();
        Check(scenes.LoadedScenes.Count==1 && scenes.LoadedScenes[0].SceneId==name &&
            core.ObjectManager.Cameras.Count==2,"both cameras survived scene replacement");
        ((CameraComponent)core.ObjectManager.Cameras[0]).LayerMask=1;
        var composed=Render(core,renderer);
        int foreground=Changed(blank,weapon);
        model.Hide();
        view.SetForeground(false);
        var world=Render(core,renderer);
        int map=Changed(blank,world);
        Console.WriteLine($"scene={name} camera=spawn world={map} weapon={foreground} difference={Changed(world,composed)}");
        Check(map>Width*Height/4 && foreground>100 && Changed(world,composed)>100,"scene and view model visibility");
        for(int i=0;i<blank.Length;i+=4)
        {
            bool empty=weapon.AsSpan(i,3).SequenceEqual(blank.AsSpan(i,3));
            Check(composed.AsSpan(i,3).SequenceEqual((empty ? world : weapon).AsSpan(i,3)),"scene and attachment projection");
        }
        scenes.UnloadScene(name);
        scenes.CommitPendingOperationsAtFrameBoundary();
        Check(scenes.LoadedScenes.Count==0 && scenes.ActiveOwnedModelReferenceCount==0 &&
            scenes.ActiveOwnedMaterialReferenceCount==0,"scene release");
    }

    public static void Run(string package, string? sceneId=null)
    {
        if (!Path.IsPathFullyQualified(package)) throw new ArgumentException("Expected an absolute HELE package root.");
        var content = new HostFileSystemContentStreamSource(package);
        string first=sceneId=="c0a0" ? "c1a0" : "c0a0";
        using var catalog = new RuntimeSceneCatalog(sceneId == null ? [] :
            [new RuntimeSceneCatalogEntry(first,first+"/scene.helen"),
            new RuntimeSceneCatalogEntry(sceneId,CanonicalPackagedAssetPath.ValidateCanonical(sceneId+"/scene.helen"))]);
        using var core = new Core(new CoreInitializationOptions {
            ContentStreamSource = content, SceneCatalog = catalog,
            RuntimeComponentDeserializerFactory = new AutomaticRuntimeComponentDeserializerFactory()
        });
        var renderer = new HelengineFrameProbe();
        core.Initialize(renderer,renderer.Render2D,null,new PlatformInfo("windows","1"));
        if (sceneId!=null)
        {
            // Match HelengineHost. The engine's initial Single load releases pre-existing untracked roots.
            core.SceneManager.LoadScene(first,SceneLoadMode.Single);
            core.SceneManager.CommitPendingOperationsAtFrameBoundary();
        }
        var scene = new StaticTriangleScene();
        scene.Add([new(-10,0,-10),new(0,0,10),new(10,0,-10)],[0,1,2]);
        var shape = new CapsuleSettings { Height=2,Radius=.3f,Gravity=10,Frequency=Hz,CrouchHeight=1,CrouchSpeedScale=.5f };
        var targets = new MotionTargets { Forward=3,Backward=3,Lateral=3,LaunchSpeed=4 };
        using var actor = new CapsuleMotor(core,scene,shape,new(0,2,0));
        using var player = new CharacterSimulation(actor,targets);
        using var view = new FirstPersonView(core,player,28*.0254f,1.23f,12*.0254f);
        if (sceneId!=null)
        {
            // Measure the attachment in isolation before enabling the world layer on the destination map.
            ((CameraComponent)core.ObjectManager.Cameras[0]).LayerMask=0;
        }
        // A rigid mount must stay fixed in screen space. The separate motion check below tests world-height offsets.
        using var model = new AnimatedViewModel(core,Hz,AnimatedViewModel.PositiveXForward);
        var blank = Render(core,renderer);
        Check(core.ObjectManager.Cameras.Count==1,"single world camera");
        view.SetForeground(true);
        var cameras = core.ObjectManager.Cameras.Cast<CameraComponent>().ToArray();
        Check(cameras.Length==2 && cameras[0].CameraDrawOrder<cameras[1].CameraDrawOrder &&
            (cameras[0].LayerMask&cameras[1].LayerMask)==0 && cameras[1].ClearSettings.ClearDepthEnabled &&
            !cameras[1].ClearSettings.ClearColorEnabled,"separate layers and depth");
        int sequences = 0;
        foreach (var sample in new[] { ("v_crowbar",0,3,11),("v_9mmhandgun",0,3,10),("v_9mmar",1,5,8),
            ("v_shotgun",0,1,10),("v_grenade",0,2,8) })
        {
            var (name,idle,action,takes) = sample;
            player.Yaw = player.Pitch = 0;
            view.Update();
            model.Bind($"studio/{name}/studio.htext");
            // Index the installed base models' full sequence tables, including the three takes named "shoot".
            for (int take=0;take<takes;take++)
            {
                model.Apply(view.Pose,FirstPersonView.ForegroundLayer,take,0,8);
                sequences++;
            }
            model.Apply(view.Pose,FirstPersonView.ForegroundLayer,idle,0,0);
            byte[] rest = Render(core,renderer);
            int count = Changed(blank,rest);
            long x=0,y=0;
            for (int i=0;i<rest.Length;i+=4)
                if (rest[i]!=blank[i] || rest[i+1]!=blank[i+1] || rest[i+2]!=blank[i+2])
                {
                    x+=i/4%Width;
                    y+=i/4/Width;
                }
            Console.WriteLine($"model={name} pixels={count} center=({x/Math.Max(count,1)},{y/Math.Max(count,1)}) draws={renderer.Submitted}");
            Check(count>100 && renderer.Submitted>0,"visible idle "+name);
            Check(cameras[0].RenderQueue3D.Count==0 && cameras[1].RenderQueue3D.Count>0,"camera routing");
            player.Yaw=1.17f;
            player.Pitch=.63f;
            player.Frame=new PlatformPose(new(8,1,-12),-.4f);
            view.Update();
            model.Apply(view.Pose,FirstPersonView.ForegroundLayer,idle,0,0);
            int drift=Changed(rest,Render(core,renderer));
            model.Apply(view.Pose,FirstPersonView.ForegroundLayer,action,0,8);
            var active=Render(core,renderer);
            int change=Changed(rest,active);
            model.Apply(view.Pose,FirstPersonView.ForegroundLayer,action,270,278);
            Check(Changed(active,Render(core,renderer))==0,"start tick relative to player clock "+name);
            Console.WriteLine($"model={name} drift={drift} animated={change}");
            Check(drift<Math.Max(100,count/20),"camera-relative pose "+name);
            Check(change>100,"authored action "+name);
            player.Frame=default;
        }
        model.Hide();
        view.SetForeground(false);
        Check(core.ObjectManager.Cameras.Count==1 && Changed(blank,Render(core,renderer))==0,"hide");
        view.SetForeground(true);
        model.Apply(view.Pose,FirstPersonView.ForegroundLayer,0,0,0);
        Check(Changed(blank,Render(core,renderer))>100,"resume");
        var motion = Motion();
        var still = motion.Sample(BonePose.Identity,0,Hz,float3.Zero,true);
        var walk = motion.Sample(BonePose.Identity,20,Hz,new(5,30,0),true);
        var air = motion.Sample(BonePose.Identity,60,Hz,new(0,12,0),false);
        Check(Math.Abs((double)walk.Translation.Z+.02)<.00001 && still.Translation!=walk.Translation &&
            walk.Translation==air.Translation && walk.Rotation.Equals(air.Rotation),"movement and airborne hold");
        model.Dispose();
        using var moving = new AnimatedViewModel(core,Hz,AnimatedViewModel.PositiveXForward,Motion());
        moving.Bind("studio/v_crowbar/studio.htext");
        moving.Apply(view.Pose,FirstPersonView.ForegroundLayer,0,0,0,default,true);
        var stationary = Render(core,renderer);
        CheckOverlay(core,renderer,cameras,blank,stationary);
        moving.Apply(view.Pose,FirstPersonView.ForegroundLayer,0,20,20,new(5,0,0),true);
        var swinging = Render(core,renderer);
        moving.Apply(view.Pose,FirstPersonView.ForegroundLayer,0,60,60,new(0,12,0),false);
        Check(Changed(stationary,swinging)>100 && Changed(swinging,Render(core,renderer))==0,"visible movement and airborne hold");
        if (sceneId!=null) CheckScene(core,sceneId,player,view,moving,renderer,blank);
        moving.Dispose();
        view.Dispose();
        Check(core.ObjectManager.Cameras.Count==0 && core.ObjectManager.Drawables3D.Count==0,"camera and model disposal");
        Console.WriteLine($"GOLD_VIEWMODEL_OK views=5 sequences={sequences} camera=OK motion=OK release=OK");
    }
}
#endif
