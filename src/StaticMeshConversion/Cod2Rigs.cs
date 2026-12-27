using System.IO.Compression;
using System.Text;
using System.Text.Json;
using helengine.skinning.runtime;
using helengine.files;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    // Version 20. Index all three tables before resolving any LOD, including cross-IWD references.
    public static string ConvertRigs(string path,string output)
    {
        Check(Path.IsPathFullyQualified(path)&&Path.IsPathFullyQualified(output)&&!Path.Exists(output),"Expected absolute paths and a new library");
        var lib=new WindowsLibrary(output);
        var files=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach(string source in Directory.GetFiles(path,"*.iwd").Order())
        {
            using var zip=ZipFile.OpenRead(source);
            bool used=false;
            foreach(var e in zip.Entries)
            {
                if(e.Name.Length==0 || e.FullName.Split('/')[0].ToLowerInvariant() is not ("xmodel" or "xmodelparts" or "xmodelsurfs"))continue;
                Check(e.Length is >=4 and <=67108864,"Invalid XModel entry size");
                byte[] data=new byte[e.Length];
                using var s=e.Open();
                s.ReadExactly(data);
                Check(s.ReadByte()==-1 && U(data,0)==20,"Expected a complete version 20 entry");
                Check(files.TryAdd(e.FullName,data),"Duplicate XModel path "+e.FullName);
                used=true;
            }
            if(used)lib.Source(source);
        }
        Directory.CreateDirectory(Path.Combine(output,"hmodel"));
        foreach(var name in files.Keys.Where(x=>x.StartsWith("xmodel/",StringComparison.OrdinalIgnoreCase)).Order())
        {
            try{lib.RigLods(name,files);}
            catch(Exception ex){throw new InvalidDataException("Failed to resolve "+name,ex);}
        }
        Check(lib.records.Count>0,"No XModels");
        using var report=File.Open(Path.Combine(output,"library.json"),FileMode.CreateNew,FileAccess.Write);
        JsonSerializer.Serialize(report,new {lib.inputs,lib.counts,lib.records},new JsonSerializerOptions{WriteIndented=true});
        return JsonSerializer.Serialize(lib.counts);
    }

    static string ReadName(byte[] data,ref int at)
    {
        Range(data,at,1,1);
        int end=Array.IndexOf(data,(byte)0,at,Math.Min(data.Length-at,1024));
        Check(end>=at,"Missing string terminator");
        string value=Encoding.Latin1.GetString(data,at,end-at);
        at=end+1;
        return value;
    }

    // CoD2MP_s.exe 48E3A0 calls 48DFB0 (LOD names), 48E0D0 (collision) and 48E330 (parts).
    void RigLods(string name,Dictionary<string,byte[]> files)
    {
        byte[] b=files[name];
        int p=27;
        var names=new string[4];
        var distances=new float[4];
        for(int i=0;i<4;i++)
        {
            Range(b,p,1,4);
            distances[i]=F(b,p);
            p+=4;
            names[i]=ReadName(b,ref p).ToLowerInvariant();
        }
        string parts="xmodelparts/"+names[0];
        BindJoint[] joints=Joints(files[parts]);
        Range(b,p,1,8);
        int collisions=I(b,p+4);
        p+=8;
        Range(b,p,collisions,40);
        for(int j=0;j<collisions;j++)
        {
            Range(b,p,1,40);
            int n=I(b,p);
            Range(b,p+40,n,48);
            p+=40+48*n;
        }
        for(int lod=0;lod<4;lod++)
        {
            if(names[lod].Length==0)continue;
            string surface="xmodelsurfs/"+names[lod];
            byte[] raw=files[surface];
            Range(b,p,1,2);
            int count=U(b,p);
            p+=2;
            Check(count>0 && count==U(raw,2),"Surface and material counts differ");
            var slots=new string[count];
            for(int i=0;i<count;i++)
            {
                slots[i]=ReadName(b,ref p);
                Check(slots[i].Length>0,"Empty material");
            }
            string key=name+"/lod"+lod+"/"+names[lod];
            RiggedSurface(raw,key,joints,slots,parts,surface,distances[lod]);
        }
        Check(b.Length-p==joints.Length*24,"Unexpected joint bounds tail");
    }

    // Native 48DC70 -> 48D910 (recover W) -> 48D9A0 (accumulate transforms).
    static BindJoint[] Joints(byte[] b)
    {
        Range(b,0,1,6);
        int children=U(b,2),roots=U(b,4),n=children+roots;
        Check(roots>0 && n<=127,"Invalid hierarchy");
        Range(b,6,children,19);
        int text=6+19*children;
        var joints=new BindJoint[n];
        for(int i=0;i<n;i++)
        {
            string name=ReadName(b,ref text);
            Check(name.Length>0 || n==1,"Unnamed joint in a hierarchy");
            // Single-bone static assets often store the root as the empty string.
            string segment=name.Length==0?"$unnamed_root":Uri.EscapeDataString(name);
            if(i<roots){joints[i]=new(segment,-1,BonePose.Identity);continue;}
            int a=6+(i-roots)*19,parent=b[a];
            Check(parent<i,"Parent must precede child");
            float x=BitConverter.ToInt16(b,a+13),y=BitConverter.ToInt16(b,a+15),z=BitConverter.ToInt16(b,a+17);
            long remaining=32767L*32767-(long)x*(long)x-(long)y*(long)y-(long)z*(long)z;
            float w=remaining>0?(float)Math.Floor(Math.Sqrt(remaining)+.5):0;
            var rotation=new float4(x,y,z,w);
            rotation.Normalize();
            var pose=joints[parent].Bind.Compose(new BonePose(Point(b,a+1),rotation));
            pose.Rotation.Normalize();
            joints[i]=new(joints[parent].Path+"/"+segment,parent,pose);
        }
        Check(b.Length-text==n,"Unexpected joint classification length");
        // HSKN writes single precision. Use the stored transforms to construct the matching mesh.
        for(int i=0;i<n;i++)
        {
            var pose=joints[i].Bind;
            var r=pose.Rotation;
            joints[i]=joints[i] with {Bind=new BonePose(Stored(pose.Translation),new float4((float)r.X,(float)r.Y,(float)r.Z,(float)r.W))};
        }
        return joints;
    }
    static float3 Stored(float3 value) => new((float)value.X,(float)value.Y,(float)value.Z);
    static float3 Point(byte[] data,int offset) => new(F(data,offset),F(data,offset+4),F(data,offset+8));

    void RiggedSurface(byte[] b,string key,BindJoint[] joints,string[] slots,string parts,string surface,float distance)
    {
        int p=4,blended=0;
        var mesh=new Mesh();
        var offsets=new List<int>{0};
        var points=new List<SkinPoint>();
        float maxSpread=0;
        for(int s=0;s<slots.Length;s++)
        {
            Range(b,p,1,7);
            int nv=U(b,p+1),nt=U(b,p+3),bone=U(b,p+5),pending=0;
            Check(b[p]<=2 && nv>0 && nt>0,"Invalid surface");
            p+=7;
            bool multi=bone==65535;
            if(multi){Range(b,p,1,2);pending=U(b,p);p+=2;}
            int first=mesh.positions.Count,start=mesh.indices.Count;
            for(int v=0;v<nv;v++)
            {
                Range(b,p,1,multi?63:60);
                mesh.normals.Add(Point(b,p));
                mesh.uv.Add(new(F(b,p+16),F(b,p+20)));
                p+=48;
                int extra=multi?b[p++]:0;
                int primary=multi?U(b,p):bone;
                if(multi)p+=2;
                Check(extra<=3 && primary<joints.Length && extra<=pending,"Invalid influences");
                pending-=extra;
                float3 local=Point(b,p);
                p+=12;
                Range(b,p,1,extra>0?1+extra*16:0);
                int units=extra==0?65536:b[p++]*256;
                float3 reference=joints[primary].Bind.TransformPoint(local);
                points.Add(new(primary,units/65536f,local));
                float3 position=reference*(units/65536f);
                if(extra>0)blended++;
                for(int k=0;k<extra;k++,p+=16)
                {
                    int j=U(b,p),amount=U(b,p+14);
                    Check(j<joints.Length,"Influence outside rig");
                    local=Point(b,p+2);
                    points.Add(new(j,amount/65536f,local));
                    float3 current=joints[j].Bind.TransformPoint(local);
                    maxSpread=Math.Max(maxSpread,MathF.Sqrt((float)(current-reference).LengthSquared()));
                    position+=current*(amount/65536f);
                    units+=amount;
                }
                Check(units==65536 && float.IsFinite((float)position.LengthSquared()),"Invalid weight sum or bind position");
                mesh.positions.Add(Stored(position));
                offsets.Add(points.Count);
            }
            Check(pending==0,"Unexpected influence count");
            Range(b,p,nt,6);
            for(int j=0;j<nt*3;j++,p+=2)
            {
                int index=U(b,p);
                Check(index<nv,"Index outside surface");
                mesh.indices.Add((uint)(first+index));
            }
            mesh.Part(slots[s],start);
        }
        Check(p==b.Length,"Trailing surface bytes");
        Model(key,mesh);
        string id=Key(key,"hmodel"),skin=Path.ChangeExtension(id,".hskin");
        using var source=File.OpenRead(Path.Combine(root,id));
        using var decoded=(ModelAsset)PackagedAssetBinarySerializer.Deserialize(source);
        var binding=new SkinBinding(id,joints.ToArray(),offsets.ToArray(),points.ToArray());
        // Some published Doom 3 builds predate IDisposable on SkinBinding.
        using var releaseBinding=(object)binding as IDisposable;
        using var buffer=new MemoryStream();
#if HELENGINE_SCENE_COOK
        BspSceneSkinSerializer.Serialize(buffer,binding);
#else
        binding.Write(buffer);
#endif
        buffer.Position=0;
        var test=SkinBinding.Read(buffer,decoded);
        using var releaseTest=(object)test as IDisposable;
        Check(test.Joints.SequenceEqual(binding.Joints),"Joint roundtrip mismatch");
        Check(test.Offsets.SequenceEqual(binding.Offsets) && test.Points.SequenceEqual(binding.Points),"Skin point roundtrip mismatch");
        for(int v=0;v<decoded.Positions.Length;v++)
        {
            float3 actual=default;
            for(int k=test.Offsets[v];k<test.Offsets[v+1];k++)
            {
                var point=test.Points[k];
                actual+=test.Joints[point.Joint].Bind.TransformPoint(point.Offset)*point.Weight;
            }
            Check(Stored(actual).Equals(decoded.Positions[v]),"Bind pose mismatch");
        }
        buffer.Position=0;
        var sha256=Hash(buffer);
        using var output=File.Open(Path.Combine(root,skin),FileMode.CreateNew,FileAccess.Write);
        buffer.WriteTo(output);
        Record(key,"skin",new {Id=skin,sha256,parts,surface,distance,slots,joints=joints.Length,points=points.Count,blended,maxSpread});
    }
}
