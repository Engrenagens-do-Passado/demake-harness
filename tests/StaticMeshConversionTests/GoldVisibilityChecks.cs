using System.Buffers.Binary;
using System.Text.Json;
using helengine;
using helengine.demake.windows;
using helengine.files;

internal static class GoldVisibilityChecks
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidDataException("BSP visibility test failed: " + label);
    }

    static JsonElement Gameplay(string root)
    {
        using var file = File.OpenRead(Path.Combine(root,"gameplay.htext"));
        var text = (TextAsset)PackagedAssetBinarySerializer.Deserialize(file);
        using var document = JsonDocument.Parse(text.Text);
        return document.RootElement.Clone();
    }

    public static void Run(string scratch)
    {
        string map = Path.Combine(scratch,"gold","maps","visibility.bsp");
        var sample = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(map)!,"sample.bsp"));
        int model = BinaryPrimitives.ReadInt32LittleEndian(sample.AsSpan(4+8*14));
        int planes=sample.Length, nodes=planes+40, leaves=nodes+10*24, vis=leaves+11*28;
        byte[] bytes=new byte[vis+26];
        sample.CopyTo(bytes,0);
        void Put(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at),value);
        void Short(int at, int value) => BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at),checked((short)value));
        void Lump(int id,int start,int size) { Put(4+8*id,start); Put(8+8*id,size); }
        void Float(int at,float value) => Put(at,BitConverter.SingleToInt32Bits(value));
        Lump(1,planes,40);
        Float(planes+8,1);
        Float(planes+12,-4);
        Put(planes+16,2);
        Float(planes+20,.6f);
        Float(planes+24,-.8f);
        Float(planes+32,12);
        Put(planes+36,4);
        Lump(5,nodes,240);
        Lump(10,leaves,308);
        Lump(4,vis,26);
        Put(model+36,2);
        Put(model+52,9);
        Put(model+64+36,1);
        // Node 1 and physical leaf 10 belong to a submodel. World root 2 points to node 0.
        Short(nodes+24+4,~10);
        Short(nodes+24+6,~0);
        Put(leaves,-2);
        Put(leaves+10*28,-1);
        Put(leaves+10*28+4,-1);
        int[] order=[2,0,3,4,5,6,7,8,9];
        int[] frontAreas=[0,1,3,2,4,5,6,7,8];
        int cursor=vis;
        for (int area=0;area<9;area++)
        {
            int node=nodes+24*order[area], leaf=leaves+28*(area+1);
            Put(node,area==0 ? 1 : 0);
            Short(node+4,~(frontAreas[area]+1));
            Short(node+6,area==8 ? ~0 : order[area+1]);
            Put(leaf,-1);
            Put(leaf+4,cursor-vis);
            // Row 0 sees 8, row 8 does not see 0. Runs may start or end a row.
            if (area==8) { bytes[cursor++]=0; bytes[cursor++]=1; }
            bytes[cursor++]=(byte)(1<<(area%8));
            if (area==0) bytes[cursor++]=1;
            else if (area<8) { bytes[cursor++]=0; bytes[cursor++]=1; }
        }
        string root=Path.Combine(scratch,"vis-export");
        File.WriteAllBytes(map,bytes);
        WindowsLibrary.ConvertBsp(map,root,[]);
        Check(File.ReadAllBytes(map).SequenceEqual(bytes),"changed source");
        void Verify(string directory,float scale)
        {
            var data=Gameplay(directory);
            Check(data.TryGetProperty("visibility",out var tree) && tree.ValueKind==JsonValueKind.Object,"missing tree");
            Check(tree.EnumerateObject().Count()==5 && tree.GetProperty("version").GetInt32()==1 &&
                tree.GetProperty("areaCount").GetInt32()==9,"schema");
            var p=tree.GetProperty("planes").Deserialize<float[]>()!;
            var c=tree.GetProperty("children").Deserialize<int[]>()!;
            Check(p.Length==36 && c.Length==18,"world only");
            Check(p.AsSpan(0,8).SequenceEqual(new float[]{.6f,0,.8f,-12*scale,0,1,0,4*scale}),"axes and signed offsets");
            for(int area=0;area<9;area++)
                Check(c[area*2]==~frontAreas[area] && c[area*2+1]==(area==8 ? 0 : area+1),"front/back remap");
            byte[] expected=[1,1,2,0,4,0,8,0,16,0,32,0,64,0,128,0,0,1];
            Check(tree.GetProperty("bits").GetBytesFromBase64().SequenceEqual(expected),"observer rows");
        }
        Verify(root,1);
#if HELENGINE_SCENE_COOK
        string target=Path.Combine(scratch,"vis-content");
        WindowsLibrary.WriteScene(root,target,.25f);
        Verify(Path.Combine(target,"visibility"),.25f);
        Verify(root,1);
#endif
        var original=bytes;
        void Reject(string label, Action damage)
        {
            bytes=(byte[])original.Clone();
            damage();
            File.WriteAllBytes(map,bytes);
            try { WindowsLibrary.ConvertBsp(map,Path.Combine(scratch,"invalid-vis-"+label),[]); }
            catch (InvalidDataException) { return; }
            throw new InvalidDataException("Accepted invalid visibility: "+label);
        }
        Reject("root",()=>Put(model+36,-1));
        Reject("cycle",()=>Short(nodes+6,2));
        Reject("plane",()=>Put(nodes,2));
        Reject("normal",()=>Float(planes+20,0));
        Reject("distance",()=>Float(planes+32,float.NaN));
        Reject("areas",()=>Put(model+52,10));
        Reject("solid",()=>Put(leaves,-1));
        Reject("submodel",()=>Short(nodes+4,~10));
        Reject("duplicate",()=>Short(nodes+4,~1));
        Reject("offset",()=>Put(leaves+28+4,26));
        Reject("signed",()=>Put(leaves+28+4,-2));
        Reject("zero",()=>bytes[vis+4]=0);
        Reject("overshoot",()=>bytes[vis+4]=2);
        Reject("truncated",()=>Lump(4,vis,24));
        Reject("missing",()=>Lump(4,0,0));
        Reject("negative-count",()=>Put(model+52,-1));
        Reject("no-areas",()=>Put(model+52,0));
        Reject("bad-contents",()=>Put(leaves+28,-2));
        Reject("node",()=>Short(nodes+6,10));
        Reject("missing-row",()=>Put(leaves+28+4,-1));
        bytes=(byte[])original.Clone();
        Lump(4,0,0);
        for(int i=1;i<=9;i++) Put(leaves+28*i+4,-1);
        File.WriteAllBytes(map,bytes);
        string absent=Path.Combine(scratch,"no-vis");
        WindowsLibrary.ConvertBsp(map,absent,[]);
        Check(!Gameplay(absent).TryGetProperty("visibility",out var empty) ||
            empty.ValueKind==JsonValueKind.Null,"uncompiled visibility");
        Console.WriteLine("GOLD_VISIBILITY_OK");
    }
}
