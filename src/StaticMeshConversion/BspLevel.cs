using System.Text;
using System.Text.Json;
using System.Numerics;
using System.Security.Cryptography;
using helengine.files;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    // Poses are inspection inputs, in map coordinates. Do not start trains or execute entity outputs.
    public sealed record BrushPose(int Model, float X, float Y, float Z, bool Independent = false);

    public static string ConvertBsp(string file, string output, BrushPose[] poses, string? revision = null,
        string? navigationRevision = null)
    {
        Check(Path.IsPathFullyQualified(file) && Path.IsPathFullyQualified(output) && !Path.Exists(output),
              "Use an absolute BSP path and a fresh absolute output");
        string gameRoot = Directory.GetParent(Path.GetDirectoryName(file)!)!.FullName;
        var lib = new WindowsLibrary(output);
        byte[] b = File.ReadAllBytes(file);
        string hash=Convert.ToHexString(SHA256.HashData(b));
        Check(revision == null || hash.Equals(revision,StringComparison.OrdinalIgnoreCase),
            $"Unexpected BSP revision for {Path.GetFileName(file)} ({hash})");
        lib.inputs.Add(Path.GetFileName(file), hash);
        GoldNavigation.Graph? navigation=null;
        if (navigationRevision != null)
        {
            Check(!b.AsSpan().StartsWith("VBSP"u8), "Unsupported navigation format for Source maps");
            string name=Path.GetFileNameWithoutExtension(file)+".nod";
            // The intermediate graph uses Y up in map units. Scene packaging applies the chosen metric scale.
            navigation=GoldNavigation.Read(Path.Combine(Path.GetDirectoryName(file)!,"graphs",name),1);
            Check(navigation.Sha256.Equals(navigationRevision,StringComparison.OrdinalIgnoreCase),
                "Unexpected navigation revision for "+name);
            lib.inputs.Add("graphs/"+name,navigation.Sha256);
        }
        return lib.Bsp(b, gameRoot, poses, navigation);
    }

    readonly record struct Lump(int Offset, int Size, int Stride)
    {
        public int Count => Size / Stride;
        public int At(int index)
        {
            Check((uint)index < Count, "BSP index outside lump");
            return Offset + index * Stride;
        }
    }

    string Bsp(byte[] b, string gameRoot, BrushPose[] poses, GoldNavigation.Graph? navigation)
    {
        bool source = b.AsSpan().StartsWith("VBSP"u8);
        int header = source ? 1036 : 124;
        Check(b.Length >= header && (source ? I(b,4)==20 : I(b,0)==30), "Expected VBSP 20 or BSP 30");
        Lump Section(int id, int stride)
        {
            int p = source ? 8 + 16*id : 4 + 8*id;
            int at = I(b,p), size = I(b,p+4);
            Range(b,at,size,1);
            Check(size%stride==0 && (size==0 || at>=header), $"Bad BSP section {id}");
            if(source) Check(I(b,p+12)==0 && I(b,p+8)==(id==7 ? 1 : 0), $"Unsupported section {id}");
            return new(at,size,stride);
        }
        var text=Section(0,1);
        var entities=BspEntities.Read(b,text.Offset,text.Size);
        var planes=Section(1,20);
        var data=Section(2,source ? 32 : 1);
        var vertices=Section(3,12);
        var axes=Section(6,source ? 72 : 40);
        var faces=Section(7,source ? 56 : 20);
        var edges=Section(12,4);
        var references=Section(13,4);
        var models=Section(14,source ? 48 : 64);
        var visibility=source ? null : GoldVisibility.Read(b,models,planes,Section(4,1),Section(5,24),Section(10,28));
        var collisionHulls=source ? null : GoldCollisionHulls.Read(b,models,planes,Section(9,8),entities);
        // Include trigger volumes even when the author excluded their faces from rendering.
        // Ordered bounds use model-local coordinates. The consuming project owns the pose.
        var bounds=new float[models.Count][];
        for(int i=0;i<models.Count;i++)
        {
            int p=models.At(i);
            float[] box=[F(b,p),F(b,p+4),F(b,p+8),F(b,p+12),F(b,p+16),F(b,p+20)];
            Check(box[0]<=box[3] && box[1]<=box[4] && box[2]<=box[5],"Inverted BSP model bounds");
            bounds[i]=box;
        }
        var names=source ? Section(43,1) : default;
        var offsets=source ? Section(44,4) : default;
        Vector3 V(int p) => new(F(b,p),F(b,p+4),F(b,p+8));
        (string name,int width,int height) MaterialInfo(int axis)
        {
            int pos, max, width, height;
            if(source)
            {
                int t=data.At(I(b,axis+68));
                int relative=I(b,offsets.At(I(b,t+12)));
                pos=names.At(relative);
                max=names.Size-relative;
                width=I(b,t+16);
                height=I(b,t+20);
            }
            else
            {
                int id=I(b,axis+32);
                Check(data.Size>=4 && (uint)id<I(b,data.Offset) && id<(data.Size-4)/4, "Invalid miptex index");
                pos=data.At(I(b,data.Offset+4+id*4));
                Check(pos-data.Offset<=data.Size-40, "Incomplete miptex");
                max=16;
                width=I(b,pos+16);
                height=I(b,pos+20);
            }
            int len=b.AsSpan(pos,Math.Min(512,max)).IndexOf((byte)0);
            Check(len>0 && width>0 && height>0, "Invalid BSP material");
            string name=Encoding.Latin1.GetString(b,pos,len).Replace('\\','/').ToLowerInvariant();
            return (name,width,height);
        }
        var selected=new HashSet<int>();
        int skipped=0, included=0, rejected=0;
        long corners=0;
        var groups=new Dictionary<string,(string Name,int Brush)>();
        void AddModel(int index,Vector3 offset,bool independent=false)
        {
            int end=models.At(index)+models.Stride;
            int first=I(b,end-8), count=I(b,end-4);
            Check(selected.Add(index) && first>=0 && count>=0 && first<=faces.Count-count, "Bad BSP model range");
            for(int j=first;j<first+count;j++)
            {
                int face=faces.At(j);
                int axis=axes.At(U(b,face+10));
                if(source && ((I(b,axis+64)&0x84)!=0 || U(b,face+12)!=65535)) { skipped++; continue; }
                var (name,width,height)=MaterialInfo(axis);
                // Preserve signed-edge polygons for independent hidden brushes. The scene
                // cooker checks the owner's actual collision policy before publishing them.
                if(!source && (name is "sky" or "origin" or "null" || name=="aaatrigger" && !independent))
                { skipped++; continue; }
                int brush=independent ? index : 0;
                string key=brush==0 ? name : $"{brush}\0{name}";
                groups.TryAdd(key,(name,brush));
                var mesh=Material(key).mesh;
                int begin=I(b,face+4), n=U(b,face+8);
                corners+=n;
                Check(n>=3 && n<=4096 && begin>=0 && begin<=references.Count-n && corners<=8000000,"Invalid BSP face");
                Vector3 normal=V(planes.At(U(b,face)));
                if((source ? b[face+2] : U(b,face+2))!=0) normal=-normal;
                var u=V(axis);
                var v=V(axis+16);
                float du=F(b,axis+12), dv=F(b,axis+28);
                int last=-1, start=-1;
                int baseIndex=mesh.positions.Count;
                Vector3 anchor=default, previous=default;
                for(int k=0;k<n;k++)
                {
                    int edge=I(b,references.At(begin+k));
                    Check(edge!=int.MinValue,"Invalid signed BSP edge");
                    int e=edges.At(Math.Abs(edge));
                    int vertex=U(b,e+(edge<0 ? 2 : 0));
                    if(k==0) start=vertex;
                    else Check(vertex==last,"Disconnected BSP face");
                    last=U(b,e+(edge<0 ? 0 : 2));
                    var p=V(vertices.At(vertex));
                    var world=p+offset;
                    float x=(Vector3.Dot(p,u)+du)/width, y=(Vector3.Dot(p,v)+dv)/height;
                    Check(float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(world.LengthSquared()),"Nonfinite BSP vertex");
                    mesh.positions.Add(new(world.X,world.Y,world.Z));
                    mesh.uv.Add(new(x,y));
                    mesh.normals.Add(new(normal.X,normal.Y,normal.Z));
                    if(k==0) anchor=p;
                    if(k>=2)
                    {
                        float area=Vector3.Dot(Vector3.Cross(previous-anchor,p-anchor),normal);
                        if(MathF.Abs(area)<1e-6f) rejected++;
                        else
                        {
                            mesh.indices.Add((uint)baseIndex);
                            mesh.indices.Add((uint)(baseIndex+k-(area>0?1:0)));
                            mesh.indices.Add((uint)(baseIndex+k-(area>0?0:1)));
                        }
                    }
                    previous=p;
                }
                Check(last==start,"Open BSP polygon");
                included++;
            }
        }
        AddModel(0,Vector3.Zero);
        foreach(var pose in poses)
        {
            if(pose is null || !float.IsFinite(pose.X) || !float.IsFinite(pose.Y) || !float.IsFinite(pose.Z))
                throw new InvalidDataException("Invalid brush pose");
            AddModel(pose.Model,new(pose.X,pose.Y,pose.Z),pose.Independent);
        }
        var gold=source ? null : new GoldTextures(gameRoot,b);
        using var valve=source ? new SourceTextures(gameRoot,b) : null;
        Directory.CreateDirectory(Path.Combine(root,"hmodel"));
        Directory.CreateDirectory(Path.Combine(root,"htex"));
        var surfaces=new List<object>();
        var collisionCandidates=new List<object>();
        var images=new Dictionary<(int,int,string),string>();
        int textured=0,mapped=0,triangles=0;
        foreach(var (group,batch) in batches)
        {
            var (name,brush)=groups[group];
            int count=batch.mesh.indices.Count/3;
            if(count==0) continue;
            if(!source && name=="aaatrigger")
            {
                Check(brush>0,"Unowned hidden brush");
                batch.mesh.Part(name,0);
                Model(group,batch.mesh);
                collisionCandidates.Add(new {brush,model=Key(group,"hmodel"),triangles=count});
                continue;
            }
            string? texture=null;
            var pixels=source ? valve!.Read(name) : gold!.Read(name);
            if(pixels is { } image)
            {
                var key=(image.Width,image.Height,Convert.ToHexString(SHA256.HashData(image.Rgba)));
                if(!images.TryGetValue(key,out texture))
                {
                    Texture(name,image.Width,image.Height,image.Rgba);
                    texture=Key(name,"htex");
                    images.Add(key,texture);
                }
                textured++;
                mapped+=count;
            }
            batch.mesh.Part(name,0);
            Model(group,batch.mesh);
            surfaces.Add(new{name,brush,model=Key(group,"hmodel"),texture,triangles=count});
            triangles+=count;
        }
        Check(mapped>0,"No textured BSP triangles");
        var summary=new{game=source?"vbsp20":"bsp30",materials=surfaces.Count,textured,triangles,mapped,
            textures=images.Count,totalFaces=faces.Count,included,skipped,unselected=faces.Count-included-skipped,
            degenerateTriangles=rejected,entities=entities.Count};
        var options=new JsonSerializerOptions{WriteIndented=true};
        const string metadata="gameplay.htext";
        var fields=new Dictionary<string,object?>
        {
            ["version"]=1, ["game"]=summary.game, ["inputs"]=inputs, ["bounds"]=bounds,
            ["entities"]=entities, ["navigation"]=navigation, ["visibility"]=visibility,
            ["liquids"]=source ? Array.Empty<LiquidBox>() : ReadLiquid(b)
        };
        if(collisionHulls!=null) fields.Add("collisionHulls",collisionHulls);
        var payload=new TextAsset { Id=metadata, Text=JsonSerializer.Serialize(fields) };
        using(var file=File.Open(Path.Combine(root,metadata),FileMode.CreateNew,FileAccess.ReadWrite))
        {
            EditorAssetBinarySerializer.Serialize(file,payload);
            file.Position=0;
            Check(PackagedAssetBinarySerializer.Deserialize(file) is TextAsset decoded &&
                decoded.Id==metadata && decoded.Text==payload.Text,"HELE map data mismatch");
            file.Position=0;
            Record(metadata,"gameplay",new {payload.Id,sha256=Hash(file),models=models.Count});
        }
        using(var file=File.Open(Path.Combine(root,"entities.json"),FileMode.CreateNew,FileAccess.Write))
            JsonSerializer.Serialize(file,entities,options);
        using(var file=File.Open(Path.Combine(root,"level.json"),FileMode.CreateNew,FileAccess.Write))
            JsonSerializer.Serialize(file,new{summary,inputs,poses,metadata,surfaces,collisionCandidates,records},options);
        return JsonSerializer.Serialize(summary);
    }
}
