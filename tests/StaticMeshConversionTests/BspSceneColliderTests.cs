using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using helengine;
using helengine.demake.windows;
#if HELENGINE_CAMERA_TESTS
using helengine.character.runtime;
#endif

internal static class BspSceneColliderTests
{
    static void Check(bool valid,string message)
    {
        if (!valid) throw new InvalidDataException("Hidden collision test failed: "+message);
    }

    public static void Run(string scratch,string sample)
    {
        // Keep the original textured triangle. Each independent group also uses
        // that local triangle, but has its own origin and a tool material instead.
        string[] owners=["func_wall","func_breakable","func_button","func_door",
            "trigger_once","func_illusionary","func_door","func_door"];
        var poses=new WindowsLibrary.BrushPose[owners.Length];
        var entities=new StringBuilder("{\"classname\" \"worldspawn\"}\n");
        for(int i=1;i<=owners.Length;i++)
        {
            entities.Append($"{{\"classname\" \"{owners[i-1]}\" \"model\" \"*{i}\" \"origin\" \"{i*32} 0 0\"");
            if(i==2)entities.Append(" \"spawnflags\" \"1\"");
            if(i==7)entities.Append(" \"spawnflags\" \"8\"");
            if(i==8)entities.Append(" \"skin\" \"-3\"");
            entities.Append("}\n");
            poses[i-1]=new(i,0,0,0,true);
        }
        byte[] text=Encoding.ASCII.GetBytes(entities.Append('\0').ToString());
        byte[] source=File.ReadAllBytes(sample);
        int Read(int at)=>BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(at));
        int originalTexture=Read(20)+8, length=Read(24)-8;
        int textures=source.Length, axes=textures+12+length+40, faces=axes+80;
        int models=faces+20*(owners.Length+2), strings=models+64*(owners.Length+1);
        var bytes=new byte[strings+text.Length];
        source.CopyTo(bytes,0);
        void Put(int at,int value)=>BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at),value);
        void Lump(int id,int start,int size){Put(4+8*id,start);Put(8+8*id,size);}
        Lump(0,strings,text.Length);
        text.CopyTo(bytes,strings);
        Lump(2,textures,axes-textures);
        Put(textures,2);
        Put(textures+4,12);
        Put(textures+8,12+length);
        source.AsSpan(originalTexture,length).CopyTo(bytes.AsSpan(textures+12));
        // This material deliberately has no pixel data or WAD dependency.
        "AAATRIGGER"u8.CopyTo(bytes.AsSpan(axes-40));
        Put(axes-24,16);
        Put(axes-20,16);
        Lump(6,axes,80);
        source.AsSpan(Read(52),40).CopyTo(bytes.AsSpan(axes));
        source.AsSpan(Read(52),40).CopyTo(bytes.AsSpan(axes+40));
        Put(axes+72,1);
        Lump(7,faces,models-faces);
        Lump(14,models,strings-models);
        for(int i=0;i<owners.Length+2;i++)
        {
            source.AsSpan(Read(60),20).CopyTo(bytes.AsSpan(faces+i*20));
            if(i>0)bytes[faces+i*20+10]=1;
            if(i==0)continue;
            int model=models+(i-1)*64;
            Put(model+12,BitConverter.SingleToInt32Bits(16));
            Put(model+16,BitConverter.SingleToInt32Bits(16));
            Put(model+56,i==1 ? 0 : i);
            Put(model+60,i==1 ? 2 : 1);
        }
        string path=Path.Combine(Path.GetDirectoryName(sample)!,"hidden.bsp");
        string export=Path.Combine(scratch,"hidden-export"), package=Path.Combine(scratch,"hidden-content");
        File.WriteAllBytes(path,bytes);
        WindowsLibrary.ConvertBsp(path,export,poses);
        WindowsLibrary.WriteScene(export,package,.25f);
        using var input=File.OpenRead(Path.Combine(package,"hidden","gameplay.htext"));
        var data=(TextAsset)PackagedAssetBinarySerializer.Deserialize(input);
        using var parsed=JsonDocument.Parse(data.Text);
        var geometry=parsed.RootElement.GetProperty("geometry");
        var visible=geometry.GetProperty("surfaces").EnumerateArray().Single();
        Check(visible.GetProperty("group").GetInt32()==0 && visible.GetProperty("triangles").GetInt32()==1,
            "world tool surface must remain excluded");
        Check(geometry.GetProperty("colliders").EnumerateArray().Select(c=>c.GetProperty("group").GetInt32())
            .Order().SequenceEqual(new[]{1,2,3,4}),"only independently selected solid owners");
        Check(Directory.GetFiles(Path.Combine(package,"hidden","hmodel"),"*.hmodel").Length==5,
            "unexpected geometry in packaged content");
        BspSceneTests.Load(package);
#if HELENGINE_CAMERA_TESTS
        using var core=new Core(new CoreInitializationOptions {
            ContentStreamSource=new HostFileSystemContentStreamSource(package)
        });
        core.Initialize(null,null,null,new PlatformInfo("windows","1"));
        var layout=new SceneLayout(core.ContentManager,geometry);
        var scene=layout.Geometry;
        bool Hit(int group,int x=1,int z=1)=>scene.Raycast(new float3(group*8+x,1,-z),-float3.UnitY,2,out var hit)
            && hit.Group==group && hit.Normal.Y>.99;
        for(int i=0;i<=owners.Length;i++)
        {
            Check(Hit(i)==(i<=4),"local placement of "+i);
            Check(!Hit(i,3,3),"triangle outside diagonal must remain empty");
        }
        scene[1].SetVisible(false);
        Check(Hit(1),"collision must survive visibility changes");
        scene[1].SetCollisionEnabled(false);
        Check(!Hit(1),"collision toggle");
        layout.Restore();
        Check(Hit(1),"restored collision");
        var old=JsonSerializer.SerializeToElement(geometry.EnumerateObject()
            .Where(p=>p.Name!="colliders").ToDictionary(p=>p.Name,p=>p.Value));
        var legacy=new SceneLayout(core.ContentManager,old);
        Check(legacy.Geometry.World.Count==1,"legacy v2 without mesh colliders");
#endif
        Console.WriteLine("BSP_COLLIDERS_OK");
    }
}
