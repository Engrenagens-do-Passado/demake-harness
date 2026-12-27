using helengine;
using helengine.directx9;
using System.Numerics;
using System.Security.Cryptography;

namespace XenonRuntime;

record Resource(string Id,string File,string HeleSha256)
{
    public T Load<T>(string folder) where T : Asset, IDisposable
    {
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(File,root);
        if (!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(File);
        using var f = System.IO.File.OpenRead(path);
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(f)),HeleSha256,StringComparison.Ordinal))
            throw new InvalidDataException("HELE checksum: " + Id);
        f.Position = 0;
        if (PackagedAssetBinarySerializer.Deserialize(f,NumericPrecisionPolicy.Default) is not T raw)
            throw new InvalidDataException("HELE type: " + Id);
        if (raw.Id == Id && raw.RuntimeAssetId == RuntimeAssetIdGenerator.Generate(Id) && f.Position == f.Length) return raw;
        raw.Dispose();
        throw new InvalidDataException("HELE identity: " + Id);
    }
}

sealed class Stage : IDisposable
{
    readonly Core core;
    readonly DirectX9Renderer3D renderer;
    readonly Stack<Action> release = new();
    readonly Entity eye;
    public static float3 V(Vector3 p) => new(p.X,p.Y,p.Z);
    public static Vector3 V(float3 p) => new((float)p.X,(float)p.Y,(float)p.Z);
    public Stage(Core core, DirectX9Renderer3D renderer)
    {
        this.core = core;
        this.renderer = renderer;
        eye = Node("Camera");
        eye.AddComponent(new CameraComponent {
            LayerMask=1,Viewport=new float4(0,0,1,1),NearPlaneDistance=.035f,FarPlaneDistance=1800,
            FieldOfView=1.14f,ClearSettings=new CameraClearSettings(true,new float4(.31f,.54f,.68f,1),true,1,false,0)
        });
        eye.InitializeHierarchy();
        foreach(float yaw in new[]{-.65f,2.5f})
        {
            var light = Node("Sun");
            float4.CreateFromYawPitchRoll(yaw,-.85f,0,out var q);
            light.LocalOrientation=q;
            light.AddComponent(new DirectionalLightComponent { Intensity=1.6f,ShadowsEnabled=false });
            light.InitializeHierarchy();
        }
    }
    Entity Node(string label)
    {
        var n = core.EntityFactory.Create(label);
        release.Push(n.Dispose);
        n.LayerMask=1;
        n.InitComponents(); n.InitChildren();
        n.LocalScale=float3.One;
        n.LocalOrientation=float4.Identity;
        return n;
    }
    public void Camera(Vector3 position,float yaw,float pitch)
    {
        eye.LocalPosition = V(position);
        float4.CreateFromYawPitchRoll(yaw,pitch,0,out var q);
        eye.LocalOrientation = q;
    }
    public RuntimeMaterial Material(float r,float g,float b,TextureAsset? pixels = null)
    {
        var material = new RuntimeMaterial();
        material.RenderState.CullMode=MaterialCullMode.None;
        if (pixels != null)
        {
            var texture = core.RenderManager2D.BuildTextureFromRaw(pixels);
            release.Push(()=>core.RenderManager2D.ReleaseTexture(texture));
            material.SetPrimaryTexture(texture);
        }
        release.Push(material.Dispose);
        renderer.SetBaseColor(material,new(r,g,b,1));
        return material;
    }
    public RuntimeModel Mesh(ModelAsset raw)
    {
        var lo = raw.Positions[0]; var hi = lo;
        foreach(var v in raw.Positions) { lo=float3.Min(lo,v); hi=float3.Max(hi,v); }
        raw.BoundsMin=lo; raw.BoundsMax=hi;
        raw.Normals ??= Enumerable.Repeat(new float3(0,1,0),raw.Positions.Length).ToArray();
        raw.TexCoords ??= new float2[raw.Positions.Length];
        var mesh = renderer.BuildModelFromRaw(raw);
        release.Push(()=>renderer.ReleaseModel(mesh));
        return mesh;
    }
    public Entity Place(string label,RuntimeModel mesh,RuntimeMaterial[] materials,Matrix4x4 transform)
    {
        if (!Matrix4x4.Decompose(transform,out var scale,out var rotation,out var position))
            throw new InvalidDataException("Unsupported transform " + label);
        var n = Node(label);
        n.LocalPosition=V(position);
        n.LocalScale=V(scale);
        n.LocalOrientation=new(rotation.X,rotation.Y,rotation.Z,rotation.W);
        n.AddComponent(new MeshComponent { Model=mesh,Materials=materials });
        n.InitializeHierarchy();
        return n;
    }
    public void Dispose() { while(release.TryPop(out var action)) action(); }
}
