#if HELENGINE_SCENE_COOK
using System.Buffers.Binary;
using System.Text;
using helengine;
using helengine.demake.windows;

internal static class SourcePropChecks
{
    static void Put(byte[] data,int offset,params int[] values)
    {
        foreach(var v in values)
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset),v);
            offset+=4;
        }
    }
    static void Fixture(string root,Action<byte[],byte[],byte[]>? corrupt)
    {
        var m=new byte[720];var v=new byte[280];var t=new byte[158];
        "IDST"u8.CopyTo(m);Put(m,4,44,22);Put(m,76,m.Length);Put(m,156,1);
        Put(m,204,1,528,1,592,1,1,596,1,240);
        Put(m,244,1,1,16);Put(m,256+72,1,148,3,0);
        Put(m,404,0,-148,3,0);
        Put(m,528,72);Put(m,592,620);
        "square\0"u8.CopyTo(m.AsSpan(600));"test/\0"u8.CopyTo(m.AsSpan(620));
        "IDSV"u8.CopyTo(v);Put(v,4,4,22,1,3);Put(v,48,2,64,88,232);
        Put(v,64,0,2,1,0,0,2);
        for(int i=0;i<3;i++)
        {
            int p=88+48*i;
            Put(v,p+16,BitConverter.SingleToInt32Bits(i+1),0,BitConverter.SingleToInt32Bits(3-i));
            Put(v,p+32,BitConverter.SingleToInt32Bits(1));
        }
        Put(t,0,7);Put(t,16,22,1,0,1,36);Put(t,36,1,8,1,8,1,12);
        Put(t,64,1,9);Put(t,73,3,25,3,52,1,58);
        for(byte i=0;i<3;i++)
        {
            t[98+9*i+4]=i;
            t[125+2*i]=(byte)(2-i);
        }
        Put(t,131,3,0,3,0);t[149]=1;
        corrupt?.Invoke(m,v,t);
        string models=Path.Combine(root,"models","test");
        string materials=Path.Combine(root,"materials","test");
        Directory.CreateDirectory(models);Directory.CreateDirectory(materials);
        File.WriteAllBytes(Path.Combine(models,"box.mdl"),m);
        File.WriteAllBytes(Path.Combine(models,"box.vvd"),v);
        File.WriteAllBytes(Path.Combine(models,"box.dx90.vtx"),t);
        File.WriteAllText(Path.Combine(materials,"square.vmt"),"VertexLitGeneric { $basetexture test/paint }",Encoding.ASCII);
        byte[] pixels=new byte[68];
        "VTF\0"u8.CopyTo(pixels);Put(pixels,4,7,1,64);pixels[16]=pixels[18]=pixels[24]=pixels[56]=1;
        Put(pixels,52,12);Put(pixels,64,unchecked((int)0xff345678));
        File.WriteAllBytes(Path.Combine(materials,"paint.vtf"),pixels);
    }

    public static void Run(string dir)
    {
        if(!Path.IsPathFullyQualified(dir)||Path.Exists(dir))throw new ArgumentException("Fresh absolute folder required");
        int count=0;
        void Case(Action<byte[],byte[],byte[]>? corrupt=null)
        {
            string root=Path.Combine(dir,(++count).ToString()),target=Path.Combine(root,"content");
            Fixture(root,corrupt);
            try { WindowsLibrary.SourceProps(root,target,.5f,["test/box"]); }
            catch(InvalidDataException) when(corrupt!=null) { return; }
            if(corrupt!=null)throw new InvalidDataException("Accepted invalid input "+count);
            using var file=File.OpenRead(Path.Combine(target,"test/box/model.hmodel"));
            using var mesh=(ModelAsset)PackagedAssetBinarySerializer.Deserialize(file);
            if(mesh.Id!="test/box/model.hmodel" || !mesh.Indices32.SequenceEqual(new uint[]{2,1,0}) ||
               mesh.Positions[0]!=new float3(1.5f,.5f,0) || mesh.Positions[1]!=new float3(.5f,1.5f,0) ||
               mesh.Normals[0]!=new float3(0,0,-1) || mesh.Submeshes.Single().MaterialSlotName!="square")
                throw new InvalidDataException("Incorrect converted mesh or fixup order");
        }
        Case();
        Case((m,_,_)=>Put(m,4,45));
        Case((_,v,_)=>Put(v,8,23));
        Case((_,_,t)=>Put(t,16,24));
        Case((_,v,_)=>Put(v,80,1));
        Case((_,v,_)=>Put(v,64,3));
        Case((m,_,_)=>Put(m,236,int.MaxValue));
        Case((m,_,_)=>Put(m,404,2));
        Case((_,_,t)=>t[125]=3);
        Case((_,_,t)=>t[102]=3);
        Case((_,_,t)=>t[149]=2);
        Case((_,_,t)=>Put(t,135,1));
        Console.WriteLine($"SOURCE_PROP_TEST_OK cases={count} remap=verified");
    }
}
#endif
