#if HELENGINE_SCENE_COOK
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    // A single default body part, model, skin and LOD zero. Vertex positions are
    // already in the model's reference pose. Bone animation is not inferred here.
    static Mesh SourceMesh(byte[] mdl,byte[] vvd,byte[] vtx,float scale,out string[][] materials)
    {
        static int SpanAt(byte[] bytes,int start,int count,int stride)
        {
            Check(start>=0 && count>=0 && start+(long)count*stride<=bytes.Length,"Invalid Source model span");
            return start;
        }
        static int Ptr(byte[] b,int start,int at,int count,int stride) =>
            SpanAt(b,checked(start+I(b,at)),count,stride);
        static string StringAt(byte[] data,int offset)
        {
            SpanAt(data,offset,1,1);
            int end=Array.IndexOf(data,(byte)0,offset);
            Check(end>=offset && end-offset<512,"Unterminated Source model name");
            return Encoding.UTF8.GetString(data,offset,end-offset).Replace('\\','/');
        }
        Check(scale>0 && float.IsFinite(scale) && mdl.Length>=240 && mdl.AsSpan(0,4).SequenceEqual("IDST"u8) &&
            I(mdl,4) is 44 or 46 or 48 && I(mdl,76)==mdl.Length && I(mdl,232)==1,"Unsupported Source model header");
        Check(vvd.Length>=64 && vvd.AsSpan(0,4).SequenceEqual("IDSV"u8) && I(vvd,4)==4 && I(vvd,8)==I(mdl,8) &&
            I(vvd,12) is >=1 and <=8 && vtx.Length>=36 && I(vtx,0)==7 && I(vtx,16)==I(mdl,8) &&
            I(vtx,20)==I(vvd,12) && I(vtx,28)==1,"Source MDL/VVD/VTX revisions disagree");
        int body=SpanAt(mdl,I(mdl,236),1,16);
        Check(I(mdl,body+4)==1,"Multiple Source submodels are not supported");
        int model=Ptr(mdl,body,body+12,1,148);
        int meshes=I(mdl,model+72),count=I(mdl,model+80);
        Check(meshes is >=1 and <=4096 && count is >=3 and <=1000000 && count==I(vvd,16) && I(mdl,model+84)==0,
            "Source model vertex table mismatch");
        int parts=Ptr(mdl,model,model+76,meshes,116);
        int vertexData=SpanAt(vvd,I(vvd,56),count,48);
        Check(vertexData>=64 && I(vvd,60)==vertexData+count*48,"Unsupported Source vertex stride");
        int fixups=I(vvd,48);
        int fixup=SpanAt(vvd,I(vvd,52),fixups,12);
        Check(fixups<=count && fixup>=64 && fixup+12*fixups<=vertexData,"Invalid Source fixup table");
        var mesh=new Mesh();
        var seen=new bool[count];
        for(int i=0;i<Math.Max(1,fixups);i++)
        {
            int p=fixup+i*12;
            int start=fixups==0?0:I(vvd,p+4),length=fixups==0?count:I(vvd,p+8);
            Check(start>=0 && length>0 && start<=count-length &&
                (fixups==0 || (uint)I(vvd,p)<I(vvd,12)),"Unsupported Source vertex remap");
            for(int j=start;j<start+length;j++)
            {
                Check(!seen[j],"Overlapping Source fixups");
                seen[j]=true;
                int v=vertexData+j*48;
                mesh.positions.Add(new float3(F(vvd,v+16)*scale,F(vvd,v+24)*scale,-F(vvd,v+20)*scale));
                mesh.normals.Add(new float3(F(vvd,v+28),F(vvd,v+36),-F(vvd,v+32)));
                mesh.uv.Add(new float2(F(vvd,v+40),F(vvd,v+44)));
            }
        }
        Check(mesh.positions.Count==count,"Incomplete LOD zero fixups");
        int textures=I(mdl,204),dirs=I(mdl,212),refs=I(mdl,220);
        Check(textures is >=1 and <=4096 && dirs is >=1 and <=64 && refs is >=1 and <=4096 && I(mdl,224)>0,
            "Invalid Source material counts");
        int names=SpanAt(mdl,I(mdl,208),textures,64),roots=SpanAt(mdl,I(mdl,216),dirs,4);
        int skin=SpanAt(mdl,I(mdl,228),refs,2);
        materials=new string[meshes][];
        int vb=SpanAt(vtx,I(vtx,32),1,8);
        Check(I(vtx,vb)==1,"Mismatched VTX submodels");
        int vm=Ptr(vtx,vb,vb+4,1,8);
        Check(I(vtx,vm)==I(vvd,12),"Mismatched LOD count");
        int lod=Ptr(vtx,vm,vm+4,I(vtx,vm),12);
        Check(I(vtx,lod)==meshes,"Source LOD zero slot count changed");
        int slots=Ptr(vtx,lod,lod+4,meshes,9);
        for(int i=0;i<meshes;i++)
        {
            int part=parts+i*116,slot=slots+i*9;
            int material=I(mdl,part),vertices=I(mdl,part+8),first=I(mdl,part+12);
            Check((uint)material<refs && vertices>0 && first>=0 && first<=count-vertices &&
                I(mdl,part+4)==model-part,"Invalid Source mesh");
            int texture=U(mdl,skin+material*2);
            Check(texture<textures,"Missing Source skin material");
            int record=names+texture*64;
            string name=StringAt(mdl,checked(record+I(mdl,record)));
            materials[i]=Enumerable.Range(0,dirs).Select(j=>
                StringAt(mdl,I(mdl,roots+4*j)).TrimEnd('/')+"/"+name).ToArray();
            int begin=mesh.indices.Count;
            int groups=I(vtx,slot);
            Check(groups is >=1 and <=4096,"Invalid strip group count");
            int group=Ptr(vtx,slot,slot+4,groups,25);
            for(int g=0;g<groups;g++,group+=25)
            {
                int nv=I(vtx,group),ni=I(vtx,group+8),ns=I(vtx,group+16);
                Check(nv is >=1 and <=65536 && ni>0 && ni%3==0 && ns is >=1 and <=65536,
                    "Invalid Source strip group");
                int mapping=Ptr(vtx,group,group+4,nv,9);
                int indices=Ptr(vtx,group,group+12,ni,2);
                int strip=Ptr(vtx,group,group+20,ns,27);
                int used=0;
                for(int k=0;k<ns;k++,strip+=27)
                {
                    int length=I(vtx,strip);
                    Check(vtx[strip+18]==1 && I(vtx,strip+4)==used && length>0 && length%3==0 && used<=ni-length,
                        "Expected a contiguous Source triangle list");
                    used+=length;
                }
                Check(used==ni && ni<=12000000-mesh.indices.Count,"Incomplete or oversized Source triangle table");
                for(int j=0;j<ni;j++)
                {
                    int index=U(vtx,indices+j*2);
                    Check(index<nv,"Source VTX index out of range");
                    int vertex=U(vtx,mapping+9*index+4);
                    Check(vertex<vertices,"Source VVD index out of range");
                    mesh.indices.Add((uint)(first+vertex));
                }
            }
            mesh.Part(name,begin);
        }
        return mesh;
    }

    /// <summary>Read PC VPK model triples and base colour maps into a fresh HELE content overlay.
    /// The caller supplies model paths relative to models/ with no extension.</summary>
    public static string SourceProps(string gameRoot,string output,float scale,string[] sources)
    {
        Check(Path.IsPathFullyQualified(gameRoot) && Path.IsPathFullyQualified(output) &&
            Directory.Exists(gameRoot) && !Path.Exists(output) && sources.Length>0,"Expected game folder and new overlay");
        var paths=sources.Select(x=>x.ToLowerInvariant().Replace('\\','/')).ToArray();
        Check(paths.All(x=>Regex.IsMatch(x,@"\A[a-z0-9_-]+(?:/[a-z0-9_-]+)*\z") && x.Length<=200) &&
            paths.Distinct(StringComparer.Ordinal).Count()==paths.Length,"Invalid prop selection");
        using var archive=new SourceTextures(gameRoot);
        var models=new WindowsLibrary(output);
        var images=new WindowsLibrary(Path.Combine(output,"cooked","imported"));
        var report=new List<object>();
        int triangles=0;
        foreach(string id in paths)
        {
            byte[] mdl=archive.ModelPart(id,".mdl"),vvd=archive.ModelPart(id,".vvd"),vtx=archive.ModelPart(id,".dx90.vtx");
            var mesh=SourceMesh(mdl,vvd,vtx,scale,out var materials);
            Directory.CreateDirectory(Path.Combine(output,id));
            Directory.CreateDirectory(Path.Combine(images.root,id));
            string modelPath=id+"/model.hmodel";
            using var model=new ModelAsset {
                Id=modelPath,RuntimeAssetId=RuntimeAssetIdGenerator.Generate(modelPath),
                Positions=mesh.positions.ToArray(),Normals=mesh.normals.ToArray(),TexCoords=mesh.uv.ToArray(),
                Indices32=mesh.indices.ToArray(),Indices16=[],Submeshes=mesh.slots.ToArray()
            };
            var lo=model.Positions[0];var hi=lo;
            foreach(var p in model.Positions){lo=float3.Min(lo,p);hi=float3.Max(hi,p);}
            model.BoundsMin=lo;model.BoundsMax=hi;
            models.Write(model,id);
            string[] slots=new string[materials.Length],resolved=new string[materials.Length];
            for(int i=0;i<slots.Length;i++)
            {
                (int Width,int Height,byte[] Rgba)? found=null;
                foreach(string candidate in materials[i])
                {
                    found=archive.Read(candidate);
                    if(found.HasValue){resolved[i]=candidate;break;}
                }
                if(found is not {} pixels)
                    throw new InvalidDataException("Unresolved base colour on "+id+" "+string.Join(", ",materials[i]));
                string texture=$"{id}/slot-{i}.htex";
                using var image=new TextureAsset {
                    Id=texture,RuntimeAssetId=RuntimeAssetIdGenerator.Generate(texture),
                    Width=checked((ushort)pixels.Width),Height=checked((ushort)pixels.Height),
                    ColorFormat=TextureAssetColorFormat.Rgba32,AlphaPrecision=TextureAssetAlphaPrecision.A8,Colors=pixels.Rgba
                };
                images.Write(image,resolved[i]);
                slots[i]=$"{id}/slot-{i}.hasset";
                models.StudioMaterial(slots[i],texture,false,resolved[i]);
            }
            SpriteText(output,id+"/materials.htext",JsonSerializer.Serialize(slots));
            int total=model.Indices32.Length/3;
            triangles+=total;
            static string Digest(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
            static double[] Components(float3 v)=>[(double)v.X,(double)v.Y,(double)v.Z];
            report.Add(new {id,revision=I(mdl,4),bones=I(mdl,156),lod=0,skin=0,referencePose=true,vertices=mesh.positions.Count,
                triangles=total,materials=resolved,min=Components(lo),max=Components(hi),
                mdl=Digest(mdl),vvd=Digest(vvd),vtx=Digest(vtx)});
            Console.WriteLine($"PROP_OK {id} triangles={total} materials={slots.Length} bounds={lo} .. {hi}");
        }
        SpriteText(output,"prop-set.htext",JsonSerializer.Serialize(new {scale,models=report}));
        return $"SOURCE_PROPS_OK models={paths.Length} triangles={triangles} baseMaps={images.records.Count} pose=reference";
    }
}
#endif
