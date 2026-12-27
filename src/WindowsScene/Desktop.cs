using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.RegularExpressions;
using helengine.directx9;
using helengine.character.runtime;
using helengine.files;
using SharpDX.Direct3D9;

namespace helengine.demake.desktop;
using Keys=System.Windows.Forms.Keys;

// Desktop integration test and free camera. All scene rendering goes through Helengine Core.
internal static class Desktop
{
    const int Width=1280,Height=720;

    sealed class Renderer : DirectX9Renderer3D
    {
        internal string? Capture;
        internal int Frames;
        internal int Signature;
        protected override void OnUnpresentedFrame(DirectX9Surface surface)
        {
            Frames++;
            using var target=surface.Device.GetRenderTarget(0);
            var d=target.Description;
            if(d.Width!=Width || d.Height!=Height || d.Format is not (Format.X8R8G8B8 or Format.A8R8G8B8))
                throw new InvalidDataException("Unsupported frame format");
            using var sys=Surface.CreateOffscreenPlain(surface.Device,Width,Height,d.Format,Pool.SystemMemory);
            surface.Device.GetRenderTargetData(target,sys);
            var data=sys.LockRectangle(LockFlags.ReadOnly);
            try
            {
                using var bitmap=new Bitmap(Width,Height,data.Pitch,PixelFormat.Format32bppRgb,data.DataPointer);
                var colors=new HashSet<int>();
                int hash=17;
                for(int y=0;y<Height;y+=12)
                    for(int x=0;x<Width;x+=12)
                    {
                        int pixel=bitmap.GetPixel(x,y).ToArgb();
                        colors.Add(pixel);
                        hash=unchecked(hash*31+pixel);
                    }
                Signature=hash;
                if(colors.Count<30)throw new InvalidDataException("Empty or untextured frame");
                if(Capture is null)return;
                using var file=File.Open(Capture,FileMode.CreateNew,FileAccess.Write);
                bitmap.Save(file,ImageFormat.Png);
                Console.WriteLine($"adapter={surface.AdapterName} samples={colors.Count} frame={Frames}");
            }
            finally { sys.UnlockRectangle(); }
        }
    }

    sealed record SceneProfile(string Title,float Scale,float X,float Y,float Z,float Yaw,float Pitch,
        string[] Hidden,bool HideMissing,string Alpha,string NonSolid,CapsuleSettings Physics,
        MotionTargets Motion,float JumpInterval);

    internal static int Run(string[] args,string game,Func<MapEntity[],float,SceneActions>? configure=null)
    {
        try
        {
            var settings=Path.Combine(AppContext.BaseDirectory,"scene.json");
            if(args is [.., "--scene", var path])
            {
                settings=path;
                args=args[..^2];
            }
            if(args.Length!=1 && args is not [_, "--capture" or "--test-physics" or "--test-gameplay", _])
                throw new ArgumentException("Expected level-directory [--capture|--test-physics|--test-gameplay new.png] [--scene scene.json]");
            var root=Path.GetFullPath(args[0]);
            var config=JsonSerializer.Deserialize<SceneProfile>(
                File.ReadAllBytes(settings),
                new JsonSerializerOptions{RespectRequiredConstructorParameters=true})
                ?? throw new InvalidDataException("Missing scene settings");
            config.Physics.Validate();
            float launch=config.Motion.VerticalSpeed(config.Physics.Gravity);
            if(!float.IsFinite(config.JumpInterval) || config.JumpInterval<0)
                throw new InvalidDataException("Invalid jump interval");
            var blend=new Regex(config.Alpha,RegexOptions.NonBacktracking);
            var nonSolid=new Regex(config.NonSolid,RegexOptions.NonBacktracking);
            var (title,scale,x,y,z,yaw,pitch)=(config.Title,config.Scale,config.X,config.Y,config.Z,config.Yaw,config.Pitch);
            if(!float.IsFinite(scale)||scale<=0)throw new InvalidDataException("Bad scene scale");
            using var level=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"level.json")));
            var summary=level.RootElement.GetProperty("summary");
            if(summary.GetProperty("game").GetString()!=game)throw new InvalidDataException("Wrong game or edition");
            bool preview=args.Length==1;
            var actions=configure?.Invoke(MapEntity.Read(root),scale);
            using var window=new Form { Text=title,
                ClientSize=new Size(Width,Height),FormBorderStyle=FormBorderStyle.FixedSingle,MaximizeBox=false,
                AutoScaleMode=AutoScaleMode.None,StartPosition=FormStartPosition.CenterScreen };
            using var core=new Core(new CoreInitializationOptions{ContentStreamSource=new HostFileSystemContentStreamSource(root)});
            var dx=new Renderer { Visible=preview };
            dx.AddWindow(window.Handle,Width,Height);
            core.Initialize(dx,dx.Render2D,null,new PlatformInfo("windows","1"));
            var release=new Stack<Action>();
            Entity Create(string name)
            {
                var n=core.EntityFactory.Create(name);
                release.Push(n.Dispose);
                n.LayerMask=1;
                n.InitComponents();
                n.InitChildren();
                n.LocalScale=float3.One;
                n.LocalOrientation=float4.Identity;
                return n;
            }
            T Load<T>(string id,string ext) where T:Asset
            {
                if(!Regex.IsMatch(id,@"\A"+ext+@"/[A-F0-9]{24}\."+ext+@"\z"))throw new InvalidDataException(id);
                using var file=File.OpenRead(Path.Combine(root,id));
                // WindowsLibrary was published with the 64/64 HELE storage profile.
                if(PackagedAssetBinarySerializer.Deserialize(file,new NumericPrecisionPolicy(64,64)) is not T asset || asset.Id!=id)
                    throw new InvalidDataException(id);
                return asset;
            }
            try
            {
                var eye=Create("FreeCamera");
                eye.AddComponent(new CameraComponent{LayerMask=1,Viewport=new float4(0,0,1,1),NearPlaneDistance=.05f,
                    FarPlaneDistance=1000,FieldOfView=1.23f,ClearSettings=new CameraClearSettings(true,new float4(.39f,.59f,.76f,1),true,1,false,0)});
                eye.InitializeHierarchy();
                var textures=new Dictionary<string,RuntimeTexture>();
                var collision=new StaticTriangleScene();
                var carrier=new List<Entity>();
                var openings=new List<Entity>();
                if(actions is Passage pair)
                {
                    void Marker(Gateway g,float4 color)
                    {
                        var normal=new float3(MathF.Cos(g.Yaw),0,-MathF.Sin(g.Yaw));
                        openings.Add(OpeningMesh.Create(dx,Create,release,g.Center+normal*.03f,
                            g.Yaw,g.HalfWidth,g.HalfHeight,color));
                    }
                    Marker(pair.Entry,new(1,.29f,.03f,1));
                    Marker(pair.Exit,new(.05f,.5f,1,1));
                }
                int drawn=0;
                foreach(var row in level.RootElement.GetProperty("surfaces").EnumerateArray())
                {
                    string name=row.GetProperty("name").GetString()!;
                    bool visible=!config.Hidden.Contains(name) &&
                        (!config.HideMissing || row.GetProperty("texture").ValueKind!=JsonValueKind.Null);
                    bool attached=actions is Ride ride && row.TryGetProperty("brush",out var brush) && brush.GetInt32()==ride.Brush;
                    bool solid=!nonSolid.IsMatch(name) && (actions is not Ride || attached);
                    if(!solid && !visible)continue;
                    using var raw=Load<ModelAsset>(row.GetProperty("model").GetString()!,"hmodel");
                    if(raw.Positions.Length==0 || raw.Indices32.Length!=3*row.GetProperty("triangles").GetInt32())
                        throw new InvalidDataException(name);
                    for(int j=0;j<raw.Positions.Length;j++)
                    {
                        var p=raw.Positions[j];
                        var v=raw.Normals[j];
                        raw.Positions[j]=new(p.X*scale,p.Z*scale,-p.Y*scale);
                        raw.Normals[j]=new(v.X,v.Z,-v.Y);
                        raw.BoundsMin=j==0?raw.Positions[j]:float3.Min(raw.BoundsMin,raw.Positions[j]);
                        raw.BoundsMax=j==0?raw.Positions[j]:float3.Max(raw.BoundsMax,raw.Positions[j]);
                    }
                    if(solid)collision.Add(raw.Positions,raw.Indices32);
                    if(!visible)continue;
                    var mat=new RuntimeMaterial{ LightingModel=RuntimeMaterialLightingModel.Unlit };
                    release.Push(mat.Dispose);
                    mat.RenderState.CullMode=MaterialCullMode.None;
                    if(row.GetProperty("texture").GetString() is string id)
                    {
                        if(!textures.TryGetValue(id,out var texture))
                        {
                            using var image=Load<TextureAsset>(id,"htex");
                            texture=core.RenderManager2D.BuildTextureFromRaw(image);
                            textures.Add(id,texture);
                            release.Push(()=>core.RenderManager2D.ReleaseTexture(texture));
                        }
                        mat.SetPrimaryTexture(texture);
                    }
                    else dx.SetBaseColor(mat,new(.48f,.46f,.42f,1));
                    if(blend.IsMatch(name))
                        mat.RenderState.BlendMode=MaterialBlendMode.AlphaBlend;
                    var mesh=dx.BuildModelFromRaw(raw);
                    release.Push(()=>dx.ReleaseModel(mesh));
                    var entity=Create(name);
                    if(attached)carrier.Add(entity);
                    entity.AddComponent(new MeshComponent{Model=mesh,Materials=[mat]});
                    entity.InitializeHierarchy();
                    drawn+=raw.Indices32.Length/3;
                }
                Console.WriteLine($"{game}: triangles={drawn} textures={textures.Count}");
                var keys=new HashSet<Keys>();
                float px=x*scale,py=y*scale,pz=z*scale,heading=yaw,tilt=pitch;
                var eyeOffset=float3.UnitY*(config.Physics.Height*.4f);
                var spawn=new float3(px,pz,-py)-eyeOffset;
                using var motor=new CapsuleMotor(core,collision,config.Physics,spawn);
                if(actions is Ride && carrier.Count==0)throw new InvalidDataException("Missing independent platform brush");
                var session=new PlaySession(motor,config.Motion,actions,spawn,launch,config.JumpInterval);
                bool physical=preview;
                bool jumpRequested=false;
                const float rad=MathF.PI/180;
                void Frame(float dt)
                {
                    int Axis(Keys pos,Keys neg)=>(keys.Contains(pos)?1:0)-(keys.Contains(neg)?1:0);
                    heading+=Axis(Keys.Left,Keys.Right)*95*dt;
                    tilt=Math.Clamp(tilt+Axis(Keys.Up,Keys.Down)*85*dt,-88,88);
                    float forward=Axis(Keys.W,Keys.S),right=Axis(Keys.D,Keys.A);
                    if(keys.Contains(Keys.R))
                    {
                        (px,py,pz,heading,tilt)=(x*scale,y*scale,z*scale,yaw,pitch);
                        session.Reset();
                    }
                    else if(physical)
                    {
                        session.Advance(dt,forward,right,ref heading,jumpRequested);
                        var position=motor.Center+eyeOffset;
                        (px,py,pz)=((float)position.X,-(float)position.Z,(float)position.Y);
                    }
                    else
                    {
                        float speed=keys.Contains(Keys.ShiftKey)?20:5;
                        float cos=MathF.Cos(heading*rad),sin=MathF.Sin(heading*rad);
                        float factor=speed/MathF.Max(1,MathF.Sqrt(forward*forward+right*right));
                        float vx=(cos*forward+sin*right)*factor,vy=(sin*forward-cos*right)*factor;
                        px+=vx*dt;
                        py+=vy*dt;
                        pz+=Axis(Keys.E,Keys.Q)*speed*dt;
                    }
                    jumpRequested=false;
                    foreach(var opening in openings)opening.LayerMask=(ushort)(session.Active?1:0);
                    eye.LocalPosition=session.Place(carrier,new(px,pz,-py),out float turn);
                    float4.CreateFromYawPitchRoll((heading-90)*rad+turn,tilt*rad,0,out var orientation);
                    eye.LocalOrientation=orientation;
                    core.Update(dt);
                    core.Draw();
                }
                if(!preview)
                {
                    if(args[1]=="--test-gameplay")
                    {
                        physical=true;
                        GameplayChecks.Run(actions,session,motor,carrier,ref heading,ref tilt,
                            ()=>{dx.Capture=args[2];Frame(0);dx.Capture=null;});
                        return 0;
                    }
                    Frame(1f/60);
                    int initial=dx.Signature;
                    keys.Add(Keys.W);
                    keys.Add(Keys.Right);
                    Frame(1f/20);
                    if(dx.Signature==initial)throw new InvalidOperationException("Camera did not move");
                    keys.Clear();
                    keys.Add(Keys.R);
                    dx.Capture=args[2];
                    Frame(1f/60);
                    if(dx.Frames!=3 || dx.Signature!=initial || !File.Exists(args[2]))
                        throw new InvalidOperationException("Camera reset or capture failed");
                    if(args[1]=="--capture")return 0;
                    keys.Clear();
                    dx.Capture=null;
                    physical=true;
                    for(int i=0;i<180;i++)motor.Advance(1d/60,float3.Zero);
                    Console.WriteLine($"triangles={collision.Count} nearby={motor.ActiveTriangles} grounded={motor.Grounded} y={(double)motor.Center.Y:F3}");
                    if(!motor.Grounded)throw new InvalidOperationException("No ground at the test pose");
                    var before=motor.Center;
                    keys.Add(Keys.W);
                    Frame(.05f);
                    if((motor.Center-before).Length()<.001)throw new InvalidOperationException("Physics movement failed");
                    keys.Clear();
                    motor.Reset(spawn);
                    for(int i=0;i<180;i++)motor.Advance(1d/60,float3.Zero);
                    var floor=motor.Center.Y;
                    jumpRequested=true;
                    Frame(.05f);
                    if(motor.Grounded || motor.Center.Y<=floor)throw new InvalidOperationException("Launch failed");
                    for(int i=0;i<120;i++)motor.Advance(1d/60,float3.Zero);
                    if(!motor.Grounded)throw new InvalidOperationException("Landing failed");
                    Console.WriteLine("Launch and landing OK");
                    return 0;
                }
                window.KeyDown+=(_,e)=>
                {
                    if(e.KeyCode==Keys.Escape){window.Close();return;}
                    if(!keys.Add(e.KeyCode))return;
                    if(e.KeyCode==Keys.Space && physical)jumpRequested=true;
                    if(e.KeyCode==Keys.E && physical)session.SkipWait();
                    if(e.KeyCode!=Keys.F)return;
                    physical=!physical;
                    jumpRequested=false;
                    if(physical && actions==null)motor.Reset(new float3(px,pz,-py)-eyeOffset);
                    window.Text=title+(physical?"    |    Physics    F: free camera    Space: jump":"    |    Free camera    F: physics    Shift: fast")+"    WASD   Arrows   R   Esc";
                };
                window.KeyUp+=(_,e)=>keys.Remove(e.KeyCode);
                window.Deactivate+=(_,_)=>{keys.Clear();jumpRequested=false;};
                window.Show();
                var timer=Stopwatch.StartNew();
                while(window.Visible)
                {
                    Application.DoEvents();
                    if(!window.Visible)break;
                    if(window.WindowState==FormWindowState.Minimized){Thread.Sleep(50);timer.Restart();continue;}
                    float dt=(float)timer.Elapsed.TotalSeconds;
                    if(dt<1f/120){Thread.Sleep(1);continue;}
                    timer.Restart();
                    Frame(Math.Min(dt,.05f));
                }
                return 0;
            }
            finally { while(release.TryPop(out var dispose))dispose(); }
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
