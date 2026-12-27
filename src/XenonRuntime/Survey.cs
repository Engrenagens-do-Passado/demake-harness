using System.Numerics;
using System.Text.Json;
using helengine;

namespace XenonRuntime;

sealed class Survey : ILevel
{
    record Manifest(Resource[] Assets);
    record Placement(string Model,string Region,float[] Matrix);
    record Binding(string Model,int Part,int? Bitmap,float U,float V);
    record World(Placement[] Placements,Binding[] Bindings);
    readonly Stage stage;
    readonly Game game;
    readonly Vector3[] stations;
    Vector3 position;
    float yaw, pitch;
    int station;
    public string Status => $"{game.Source}    •    {station+1}/{stations.Length}    •    WASD mover    Q/E altura    Setas olhar    Tab avançar    R voltar";

    static Matrix4x4 Transform(float[] a) => new(a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7],
        a[8],a[9],a[10],a[11],a[12],a[13],a[14],a[15]);

    public Survey(Stage stage,Game game,string root)
    {
        this.stage=stage;
        this.game=game;
        string folder=Path.Combine(root,"worlds",game.Source);
        var assets=JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(folder,"assets.json")),Program.Json)!
            .Assets.ToDictionary(r=>r.Id);
        var world=JsonSerializer.Deserialize<World>(File.ReadAllText(Path.Combine(folder,"world.json")),Program.Json)!;
        var links=world.Bindings.ToDictionary(b=>(b.Model,b.Part));
        var colors=new Dictionary<int,RuntimeMaterial>();
        var missing=stage.Material(.56f,.58f,.60f);
        List<Vector3> floors=[];
        int textured=0;
        // Bake the source Z-up to engine Y-up rotation after each source instance transform.
        var basis=Matrix4x4.CreateRotationX(-MathF.PI/2);
        foreach(var group in world.Placements.GroupBy(p=>p.Model))
        {
            using var raw=assets[group.Key+".model"].Load<ModelAsset>(folder);
            var materials=new RuntimeMaterial[raw.Submeshes.Length];
            for(int i=0;i<materials.Length;i++)
            {
                var link=links[(group.Key,i)];
                materials[i]=missing;
                if(link.Bitmap is not int id || !assets.TryGetValue($"bitm-{id}.texture",out var entry)) continue;
                if(!colors.TryGetValue(id,out var color))
                {
                    using var bitmap=entry.Load<TextureAsset>(folder);
                    colors.Add(id,color=stage.Material(1,1,1,bitmap));
                }
                materials[i]=color;
                textured++;
            }
            // Duplicate vertices only across different UV scales, never scale a shared vertex twice.
            ApplyTiling(raw,Enumerable.Range(0,materials.Length).Select(i=>links[(group.Key,i)]).ToArray());
            var gpu=stage.Mesh(raw);
            foreach(var item in group)
            {
                var transform=Transform(item.Matrix)*basis;
                stage.Place(item.Model,gpu,materials,transform);
                if(!item.Region.Contains("cluster",StringComparison.OrdinalIgnoreCase)) continue;
                Vector3 Point(int k)=>Vector3.Transform(Stage.V(raw.Positions[raw.Indices32[k]]),transform);
                float best=.01f;
                Vector3? candidate=null;
                for(int i=0;i<raw.Indices32.Length;i+=3)
                {
                    var a=Point(i);var b=Point(i+1);var c=Point(i+2);
                    var cross=Vector3.Cross(b-a,c-a);
                    float area=Math.Abs(cross.Y);
                    if(area<=best || area<.94f*cross.Length()) continue;
                    best=area;
                    candidate=(a+b+c)/3;
                }
                if(candidate.HasValue) floors.Add(candidate.Value+new Vector3(0,.68f,0));
            }
        }
        if(floors.Count==0) throw new InvalidDataException("No horizontal cluster surface.");
        var center=floors.Aggregate(Vector3.Zero,(sum,v)=>sum+v)/floors.Count;
        stations=floors.OrderBy(v=>Vector3.DistanceSquared(v,center)).ToArray();
        if ((uint)game.Start >= stations.Length) throw new InvalidDataException("Starting point outside scene.");
        (stations[0],stations[game.Start])=(stations[game.Start],stations[0]);
        Console.WriteLine($"instances={world.Placements.Length} diffuse={textured}/{links.Count} textures={colors.Count} stations={stations.Length} start={stations[0]}");
        Reset();
    }

    static void ApplyTiling(ModelAsset mesh,Binding[] links)
    {
        var uv=mesh.TexCoords;
        var pos=mesh.Positions.ToList();
        var normal=mesh.Normals?.ToList();
        var scaled=uv.ToList();
        Dictionary<(uint,float,float),uint> seen=[];
        foreach(var link in links)
        {
            var part=mesh.Submeshes[link.Part];
            if(link.Bitmap==null || (link.U==1 && link.V==1)) continue;
            for(int k=part.IndexStart;k<part.IndexStart+part.IndexCount;k++)
            {
                uint index=mesh.Indices32[k];
                var key=(index,link.U,link.V);
                if(!seen.TryGetValue(key,out uint replacement))
                {
                    replacement=(uint)pos.Count;
                    seen.Add(key,replacement);
                    pos.Add(mesh.Positions[index]);
                    normal?.Add(mesh.Normals![index]);
                    scaled.Add(new float2((float)uv[index].X*link.U,(float)uv[index].Y*link.V));
                }
                mesh.Indices32[k]=replacement;
            }
        }
        mesh.Positions=pos.ToArray(); mesh.Normals=normal?.ToArray(); mesh.TexCoords=scaled.ToArray();
    }

    void Reset() { position=stations[station]; yaw=game.Heading*MathF.PI/180f; pitch=-.12f; }
    public void Step(float seconds,Controls keys)
    {
        if(keys.Pressed(Keys.Tab)) {station=(station+1)%stations.Length;Reset();}
        if(keys.Pressed(Keys.R)) Reset();
        yaw+=keys.Axis(Keys.Left,Keys.Right)*seconds*1.8f;
        pitch=Math.Clamp(pitch+keys.Axis(Keys.Up,Keys.Down)*seconds*1.5f,-1.5f,1.5f);
        var motion=new Vector3(keys.Axis(Keys.D,Keys.A),keys.Axis(Keys.E,Keys.Q),keys.Axis(Keys.S,Keys.W));
        if(motion!=Vector3.Zero) position+=Vector3.Transform(Vector3.Normalize(motion),Quaternion.CreateFromYawPitchRoll(yaw,pitch,0))
            *seconds*game.CameraSpeed*(keys.Down(Keys.ShiftKey)?3:1);
        stage.Camera(position,yaw,pitch);
    }
    public void Check()
    {
        var keys=new Controls();
        keys.Push(Keys.W); Step(.1f,keys);
        if(Vector3.Distance(position,stations[0])<.01f) throw new Exception("Movement failed.");
        keys.Clear(); keys.Push(Keys.R); Step(0,keys);
        if(position!=stations[0]) throw new Exception("Reset failed.");
    }
}
