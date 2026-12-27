using System.Buffers.Binary;
using System.Text.Json;
using helengine;
using helengine.demake.windows;
using helengine.files;

internal static class GoldCollisionHullChecks
{
    static void Check(bool condition,string label)
    {
        if (!condition) throw new InvalidDataException("Collision hull test failed: "+label);
    }

    static JsonElement Read(string directory)
    {
        using var file = File.OpenRead(Path.Combine(directory,"gameplay.htext"));
        var text = (TextAsset)PackagedAssetBinarySerializer.Deserialize(file);
        using var data = JsonDocument.Parse(text.Text);
        return data.RootElement.GetProperty("collisionHulls").Clone();
    }

    static void Verify(string directory,float scale)
    {
        var hulls = Read(directory);
        Check(hulls.EnumerateObject().Count()==5 && hulls.GetProperty("version").GetInt32()==1,"schema");
        Check(hulls.GetProperty("roots").Deserialize<int[]>()!.SequenceEqual(new[] {0,3,-2,4,1,-1}),
            "world and unselected model heads");
        Check(hulls.GetProperty("children").Deserialize<int[]>()!.SequenceEqual(
            new[] {1,3, 2,-1, -2,-1, 2,-1, -1,-2}),"shared nodes, signed contents and front/back order");
        float[] p = hulls.GetProperty("planes").Deserialize<float[]>()!;
        Check(p.Length==20 && p.AsSpan(0,4).SequenceEqual(new[] {.6f,0,.8f,-12*scale}),"slope and distance");
        for (int i=4; i<p.Length; i+=4)
            Check(p.AsSpan(i,4).SequenceEqual(new[] {0,1f,0,4*scale}),"vertical and negative offset");
        int[] expected = [-16,-36,-16,16,36,16, -32,-32,-32,32,32,32, -16,-18,-16,16,18,16];
        Check(hulls.GetProperty("bounds").Deserialize<float[]>()!.SequenceEqual(expected.Select(x=>x*scale)),
            "three reference boxes in Y-up coordinates");
    }

    public static void Run(string scratch)
    {
        string folder = Path.Combine(scratch,"gold","maps");
        string map = Path.Combine(folder,"clip.bsp");
        var sample = File.ReadAllBytes(Path.Combine(folder,"sample.bsp"));
        int model = BinaryPrimitives.ReadInt32LittleEndian(sample.AsSpan(4+14*8));
        int planes = sample.Length, clips = planes+40;
        byte[] b = new byte[clips+6*8];
        sample.CopyTo(b,0);
        void Put(int at,int value) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at),value);
        void Float(int at,float value) => Put(at,BitConverter.SingleToInt32Bits(value));
        void Lump(int id,int start,int size) { Put(4+id*8,start); Put(8+id*8,size); }
        void Roots(int id,int first,int second,int third)
        {
            int start = model + id*64 + 40;
            Put(start,first); Put(start+4,second); Put(start+8,third);
        }
        void Node(int id,int plane,short front,short back)
        {
            int start = clips + id*8;
            Put(start,plane);
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(start+4),front);
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(start+6),back);
        }
        string Convert(string name)
        {
            File.WriteAllBytes(map,b);
            string root = Path.Combine(scratch,"clips-"+name);
            WindowsLibrary.ConvertBsp(map,root,[]);
            return root;
        }
        Lump(1,planes,40);
        Float(planes+8,1); Float(planes+12,-4); Put(planes+16,2);
        Float(planes+20,.6f); Float(planes+24,-.8f); Float(planes+32,12); Put(planes+36,4);
        Lump(9,clips,48);
        Roots(0,3,0,-2);
        Roots(1,5,4,-3);
        Node(0,0,2,-6);
        Node(1,72,1,1); // Unreachable garbage cannot enter the exported graph.
        Node(2,0,-2,-4);
        Node(3,1,4,0);
        Node(4,0,2,-3);
        Node(5,0,-5,-2);
        string root = Convert("valid");
        Check(File.ReadAllBytes(map).SequenceEqual(b),"changed source map");
        Verify(root,1);
#if HELENGINE_SCENE_COOK
        string target = Path.Combine(scratch,"clip-content");
        WindowsLibrary.WriteScene(root,target,.0254f);
        Verify(Path.Combine(target,"clip"),.0254f);
        Verify(root,1);
#endif
        var valid = b;
        void Reject(string label,Action change)
        {
            b = (byte[])valid.Clone();
            change();
            try { Convert(label); }
            catch (InvalidDataException) { return; }
            throw new InvalidDataException("Accepted invalid BSP clipnodes: "+label);
        }
        Reject("stride",()=>Lump(9,clips,47));
        Reject("world-root",()=>Roots(0,3,6,-1));
        Reject("brush-root",()=>Roots(1,6,6,6));
        Reject("negative-plane",()=>Node(2,-1,-1,-1));
        Reject("plane",()=>Node(5,2,-1,-1));
        Reject("normal",()=>Float(planes+20,0));
        Reject("distance",()=>Float(planes+32,float.NaN));
        Reject("cycle",()=>Node(2,0,-2,3));
        Reject("self",()=>Node(0,0,0,-1));
        Reject("front",()=>Node(2,0,6,-2));
        Reject("back",()=>Node(4,0,2,6));

        // Non-solid water at the end of a map can have three identical end offsets.
        var entities = "{\"classname\" \"worldspawn\"}\n{\"classname\" \"func_water\" \"model\" \"*1\" \"skin\" \"-3\"}\0"u8.ToArray();
        b = new byte[valid.Length+entities.Length];
        valid.CopyTo(b,0);
        entities.CopyTo(b,valid.Length);
        Lump(0,valid.Length,entities.Length);
        Roots(1,6,6,6);
        var water = Read(Convert("empty-water"));
        Check(water.GetProperty("roots").Deserialize<int[]>()!.SequenceEqual(new[] {0,3,-2,-1,-1,-1}) &&
            water.GetProperty("planes").GetArrayLength()==16,"empty water and orphan removal");

        // The same empty range ahead of another model must not acquire that model's hull.
        int originalModel = model;
        model = b.Length;
        Array.Resize(ref b,model+3*64);
        valid.AsSpan(originalModel,2*64).CopyTo(b.AsSpan(model));
        Lump(14,model,3*64);
        Roots(1,5,5,5);
        Roots(2,5,-1,-2);
        var adjacent = Read(Convert("adjacent-water"));
        Check(adjacent.GetProperty("roots").Deserialize<int[]>()!.SequenceEqual(
            new[] {0,3,-2,-1,-1,-1,4,-1,-2}),"water does not borrow the next brush");
        model = originalModel;

        // Exercise the largest nonnegative signed child and avoid recursive stack growth.
        const int count = 32768;
        b = new byte[clips+count*8];
        valid.CopyTo(b,0);
        Lump(9,clips,count*8);
        Roots(0,0,0,0);
        Roots(1,-1,-1,-1);
        for (int i=0; i<count-1; i++) Node(i,0,(short)(i+1),-1);
        Node(count-1,0,-2,-1);
        var deep = Read(Convert("deep"));
        Check(deep.GetProperty("children").GetArrayLength()==2*count &&
            deep.GetProperty("children")[2*count-4].GetInt32()==32767,"deep signed chain");
        Console.WriteLine("GOLD_COLLISION_HULLS_OK");
    }
}
