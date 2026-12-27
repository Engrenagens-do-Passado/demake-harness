using System.IO.Compression;
using helengine.demake.windows;

internal static class WindowsFixtures
{
    internal static void Run(string scratch)
    {
        if(!Path.IsPathFullyQualified(scratch)||Path.Exists(scratch)) throw new ArgumentException("Fresh test path required");
        Directory.CreateDirectory(scratch);
        HaloScriptFixtures.Run();
        byte[] data=new byte[197];
        data[0]=20; data[2]=1; data[5]=3; data[7]=1;
        data[193]=1; data[195]=2;
        for(int i=0;i<3;i++) BitConverter.GetBytes(1f).CopyTo(data,11+60*i+8);
        BitConverter.GetBytes(1f).CopyTo(data,11+60+48);
        BitConverter.GetBytes(1f).CopyTo(data,11+120+52);
        void Case(string name,bool reject)
        {
            string dir=Directory.CreateDirectory(Path.Combine(scratch,name)).FullName;
            using(var zip=ZipFile.Open(Path.Combine(dir,"iw_00.iwd"),ZipArchiveMode.Create))
            using(var stream=zip.CreateEntry("xmodelsurfs/example").Open())stream.Write(data);
            try
            {
                string result=WindowsLibrary.ConvertDirectory(dir,Path.Combine(scratch,name+"-out"));
                if(!reject && result=="{\"model\":1}")return;
            }
            catch(InvalidDataException) when(reject){return;}
            throw new Exception("Unexpected result: "+name);
        }
        Case("triangle",false);
        data[195]=3;
        Case("index",true);
        data[195]=2;
        data[5]=4;
        Case("extent",true);
        data[5]=3;
        data[0]=21;
        Case("version",true);
        Rig(scratch,"weighted");
        Rig(scratch,"invalid-weight");
        Rig(scratch,"invalid-parent");
        Rig(scratch,"invalid-count");
        Level(scratch,"world");
        Level(scratch,"bad-world-index");
        Level(scratch,"bad-world-lump");
        Level(scratch,"moscow","iw_02.iwd");
        Level(scratch,"demolition","iw_01.iwd");
        Level(scratch,"tankhunt","iw_03.iwd");
        Level(scratch,"trainyard","iw_03.iwd");
        Console.WriteLine("WINDOWS_FIXTURES_OK");
    }

    static void Level(string root,string test,string? campaignPackage=null)
    {
        string dir=Directory.CreateDirectory(Path.Combine(root,test)).FullName;
        void Entry(string file,string name,byte[] data)
        {
            using var zip=ZipFile.Open(Path.Combine(dir,file),ZipArchiveMode.Create);
            using var output=zip.CreateEntry(name).Open();
            output.Write(data);
        }
        var b=new byte[618];
        void Put(int at,int value)=>BitConverter.GetBytes(value).CopyTo(b,at);
        "IBSP"u8.CopyTo(b);
        Put(4,4);Put(8,72);Put(12,320);
        Put(64,16);Put(68,392);
        Put(72,204);Put(76,test=="bad-world-lump"?500:408);
        Put(80,6);Put(84,612);
        "mat"u8.CopyTo(b.AsSpan(320));
        b[400]=3;b[402]=3;
        b[614]=1;b[616]=(byte)(test=="bad-world-index"?3:2);
        for(int i=0;i<3;i++)Put(408+68*i+20,0x3f800000);
        Put(476,0x3f800000);Put(548,0x3f800000);
        Entry(campaignPackage??"iw_03.iwd",campaignPackage==null ? "maps/mp/mp_carentan.d3dbsp" : $"maps/{test}.d3dbsp",b);
        b=new byte[100];
        Put(0,80);b[52]=1;Put(60,68);Put(68,84);Put(76,93);
        "mat\0colorMap\0brick\0"u8.CopyTo(b.AsSpan(80));
        Entry("iw_13.iwd","materials/mat",b);
        b=new byte[32];
        "IWi"u8.CopyTo(b);b[3]=5;b[4]=1;b[6]=1;b[8]=1;b[10]=1;b[12]=32;
        Entry("iw_08.iwd","images/brick.iwi",b);
        string textures=Path.Combine(dir,"hele"),output=Path.Combine(dir,"level");
        WindowsLibrary.ConvertDirectory(dir,textures);
        try
        {
            string profile=campaignPackage==null ? "cod2" : "cod2-"+test;
            string result=WindowsLibrary.ConvertLevel(profile,dir,textures,output);
            if((test=="world" || campaignPackage!=null) && result.Contains("\"mapped\":1") &&
                result.Contains($"\"game\":\"{profile}\"") && File.Exists(Path.Combine(output,"level.json")))return;
        }
        catch(InvalidDataException) when(campaignPackage==null && test!="world"){return;}
        throw new Exception(test);
    }

    static void Rig(string root,string test)
    {
        string dir=Directory.CreateDirectory(Path.Combine(root,test)).FullName;
        using(var zip=ZipFile.Open(Path.Combine(dir,"model.iwd"),ZipArchiveMode.Create))
        {
            using var model=new BinaryWriter(zip.CreateEntry("xmodel/sample").Open());
            model.Write((ushort)20);
            model.Write(new byte[25]);
            model.Write(50f);
            model.Write("Foo\0"u8);
            model.Write(new byte[3*5+8]);
            model.Write((ushort)1);
            model.Write("material\0"u8);
            model.Write(new byte[48]);
            model.Dispose();
            using var parts=new BinaryWriter(zip.CreateEntry("xmodelparts/foo").Open());
            parts.Write(new byte[]{20,0,1,0,1,0,(byte)(test=="invalid-parent"?1:0)});
            parts.Write(2f);
            parts.Write(new byte[12]);
            parts.Write((short)32767); // 180 degrees around Z
            parts.Write("root\0child\0\0\0"u8);
        }
        using(var zip=ZipFile.Open(Path.Combine(dir,"surfaces.iwd"),ZipArchiveMode.Create))
        using(var writer=new BinaryWriter(zip.CreateEntry("xmodelsurfs/foo").Open()))
        {
            writer.Write(new byte[]{20,0,1,0,0,3,0,1,0,255,255,(byte)(test=="invalid-count"?2:1),0});
            for(int i=0;i<3;i++)
            {
                writer.Write(new byte[8]);writer.Write(1f);writer.Write(new byte[36]);
                writer.Write((byte)(i==0?1:0));
                writer.Write((ushort)0);
                writer.Write(i==1?1f:0f);writer.Write(i==2?1f:0f);writer.Write(0f);
                if(i==0)
                {
                    writer.Write((byte)192);writer.Write((ushort)1);
                    writer.Write(1f);writer.Write(new byte[8]);
                    writer.Write((ushort)(test=="invalid-weight"?1:16384));
                }
            }
            writer.Write(new byte[]{0,0,1,0,2,0});
        }
        string output=dir+"-out";
        try{helengine.demake.windows.WindowsLibrary.ConvertRigs(dir,output);}
        catch(InvalidDataException) when(test!="weighted"){return;}
        if(test!="weighted")throw new Exception("Accepted invalid rig: "+test);
        string folder=Path.Combine(output,"hmodel");
        using var input=File.OpenRead(Directory.GetFiles(folder,"*.hmodel").Single());
        using var mesh=(helengine.ModelAsset)helengine.PackagedAssetBinarySerializer.Deserialize(input);
        using var stream=File.OpenRead(Directory.GetFiles(folder,"*.hskin").Single());
        var rig=helengine.skinning.runtime.SkinBinding.Read(stream,mesh);
        using var release=(object)rig as IDisposable;
        if(rig.Joints[1].Path!="root/child" || rig.Points[1].Weight!=0.25f ||
            mesh.Positions[0].X!=0.25f || mesh.Submeshes[0].MaterialSlotName!="material")
            throw new Exception("Rig pose or material changed");
    }
}
