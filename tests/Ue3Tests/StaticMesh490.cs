using System.Text;
using helengine.demake.unreal3;

internal static partial class Program {
    sealed record MeshFixture(byte[] Raw,int Body,int Native,int Attributes,int Indices);
    static MeshFixture Static490Fixture(bool full=false,bool nan=false,string kind="StaticMesh") {
        string[] names=["Core","Class",kind,"Object","None","Marker","IntProperty"];
        byte[] folder=Encoding.Latin1.GetBytes("None\0");int s=20+folder.Length,start=s+80;
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);w.Write(new byte[start]);
        foreach(string name in names){byte[] b=Encoding.Latin1.GetBytes(name+"\0");w.Write(b.Length);w.Write(b);w.Write(0L);}
        int imports=(int)stream.Position;foreach(int n in new[]{0,0,1,0,0,2,0})w.Write(n);
        int exports=(int)stream.Position,body=exports+72;w.Write(new byte[72]);
        w.Write(42);foreach(int n in new[]{5,0,6,0,4,0,19,4,0})w.Write(n);int native=(int)stream.Position;
        w.Write(new byte[40]);w.Write(8);w.Write(0);
        w.Write(new byte[24]);w.Write(1); // opaque first-LOD header, element count
        foreach(int n in new[]{1,17,18,19,0,1,0,2})w.Write(n);
        w.Write(12);w.Write(4);w.Write(12);w.Write(4);
        foreach(float v in new float[]{0,0,0,1,0,0,0,1,0,8,9,10})w.Write(v);
        int stride=full?28:20;foreach(int n in new[]{2,stride,4,full?1:0,stride,4})w.Write(n);
        int attributes=(int)stream.Position;
        for(int vertex=0;vertex<4;vertex++) {
            w.Write(new byte[]{255,128,127,33,128,128,255,44,(byte)(10+vertex),(byte)(20+vertex),(byte)(30+vertex),(byte)(40+vertex)});
            if(full){w.Write(70000.25f+vertex);w.Write(-2.25f);w.Write(.5f);w.Write(.75f);}
            else{w.Write(vertex==0&&nan?(ushort)0x7e31:BitConverter.HalfToUInt16Bits((Half).25f));w.Write(BitConverter.HalfToUInt16Bits((Half)(-2.25f)));w.Write(BitConverter.HalfToUInt16Bits((Half).5f));w.Write(BitConverter.HalfToUInt16Bits((Half).75f));}
        }
        w.Write(Enumerable.Repeat((byte)0x5a,16+4*4).ToArray());w.Write(0);w.Write(2);w.Write(3);int indices=(int)stream.Position;
        w.Write((ushort)0);w.Write((ushort)1);w.Write((ushort)2);w.Write(new byte[]{0xde,0xad,0xbe,0xef,1,2,3,4});
        int bytes=(int)stream.Position-body;stream.Position=exports;
        foreach(int n in new[]{-1,0,0,3,0,0,0,0,bytes,body,0,0,0,0,0,0,0,0})w.Write(n);
        stream.Position=0;w.Write(PackageVersion.Tag);w.Write(9<<16|490);w.Write(body);w.Write(folder.Length);w.Write(folder);w.Write(0);
        foreach(int n in new[]{names.Length,start,1,exports,1,imports,body})w.Write(n);
        stream.Position=s+44;foreach(int n in new[]{1,1,names.Length,0})w.Write(n);
        return new(stream.ToArray(),body,native,attributes,indices);
    }

    static void MeshQueries(string root) {
        var directory=Directory.CreateDirectory(Path.Combine(root,"mesh-check")).FullName;
        string path=Path.Combine(directory,"Sample.pkg"),output=Path.Combine(root,"mesh.json");
        var fixture=Static490Fixture();
        File.WriteAllBytes(path,fixture.Raw);
        string[] args=["malha","--raiz",directory,"--arquivo","*.pkg"];
        Require(Check(0,[..args,"--id","1","--saida",output]).Contains("vertices=4 triangles=1"),"Preserve the unreferenced vertex in CLI");
        using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(output));
        var result=doc.RootElement.GetProperty("matches")[0];
        Require(result.GetProperty("opaqueTailBytes").GetInt32()==8 && result.GetProperty("renderPrefixVertices").GetInt32()==3 &&
            result.GetProperty("sections")[0].GetProperty("material").GetInt32()==1,"CLI coverage, raw tail and material");
        Require(result.GetProperty("unreferencedVertices").GetInt32()==1 &&
                result.GetProperty("vertexColors").GetString()=="interleaved" &&
                result.GetProperty("separateColorBytes").GetInt32()==0 &&
                result.GetProperty("separateColorSha256").ValueKind==System.Text.Json.JsonValueKind.Null,
            "CLI distinguishes interleaved colors from separate data");
        Check(3,[..args,"--nome","absent"]);
        Check(1,[..args,"--id","0"]);
        Check(3,[..args,"--id","20"]);
        File.WriteAllBytes(path,Change(fixture.Raw,fixture.Indices-8,4));
        Check(2,args);
    }

    static void StaticMeshes490() {
        var f=Static490Fixture();byte[] before=f.Raw.ToArray();var package=new StaticMeshPackage("DifferentProject.upk",f.Raw);var mesh=package.Read(1);var lod=mesh.RenderLod0;
        Require(package.Version is {Version:490,Licensee:9,BigEndian:false} && mesh.Path=="DifferentProject.Object","StaticMesh exact variant and ancestry");
        Require(mesh.Properties.Items is [{Name.Text:"Marker",Value:19}] && mesh.Properties.End==f.Native &&
            mesh.RawExport.Span.SequenceEqual(f.Raw.AsSpan(f.Body)),"Shared tagged reader and immutable full export");
        Require(lod.Index==0 && lod.Vertices==4 && lod.RenderPrefixVertices==3 && lod.Triangles==1 &&
            lod.Indices.Span.SequenceEqual(new ushort[]{0,1,2}),"All source vertices and unchanged primary indices");
        Require(lod.Position(3)==new System.Numerics.Vector3(8,9,10) && lod.Uv(0).X==.25f && lod.Uv(0,1).Y==.75f,
            "Source coordinates/UV sets have no game-axis conversion");
        Require(lod.Sections is [{Material:1,FirstIndex:0,Triangles:1}] && lod.Sections[0].RawRecord.Length==32,
            "All eight source section fields retained");
        Require(lod.VertexChannels(0).Span[8]==10 && lod.VertexChannels(0).Span[11]==40 && lod.PackedNormalZ(0).Z==1,
            "Packed tangent/normal/color bytes preserved");
        Require(lod.UnparsedNativeTail.Span.SequenceEqual(new byte[]{0xde,0xad,0xbe,0xef,1,2,3,4}) &&
            lod.NativeBytes.Span.SequenceEqual(f.Raw.AsSpan(f.Native)) && f.Raw.SequenceEqual(before),"All unknown native data and input immutable");
        var high=new StaticMeshPackage("Full.upk",Static490Fixture(full:true).Raw).Read(1).RenderLod0;
        Require(high.FullPrecisionUv && high.VertexStride==28 && high.Uv(0).X==70000.25f,"Float32 UV is never narrowed");
        var invalid=new StaticMeshPackage("NaN.upk",Static490Fixture(nan:true).Raw).Read(1).RenderLod0;
        Require(float.IsNaN(invalid.Uv(0).X) && invalid.AttributeBytes.Span[12]==0x31 && invalid.AttributeBytes.Span[13]==0x7e &&
            invalid.Indices.Length==3,"Nonfinite source UV remains native evidence, no replacement or triangle omission");
        Reject(()=>new StaticMeshPackage("wrong",Change(f.Raw,4,10<<16|490)),"Unverified490 licensee not inferred");
        Reject(()=>new StaticMeshPackage("wrong",Change(f.Raw,4,9<<16|491)),"Nearby StaticMesh version rejected");
        Reject(()=>new StaticMeshPackage("wrong",Static490Fixture(kind:"Texture2D").Raw).Read(1),"Wrong export class");
        Reject(()=>package.Read(0),"Zero mesh ID");
        Reject(()=>new StaticMeshPackage("bad",Change(f.Raw,f.Indices-8,4)).Read(1),"Unsupported32-bit native index layout");
        byte[] bad=f.Raw.ToArray();bad[f.Indices]=4;
        Reject(()=>new StaticMeshPackage("bad",bad).Read(1),"Index outside source vertices");
        Reject(()=>new StaticMeshPackage("bad",Change(f.Raw,f.Attributes-20,16)).Read(1),"Inconsistent attribute stride");
        Reject(()=>new StaticMeshPackage("bad",f.Raw[..^1]),"Truncated mesh export");
        var outer=PackageChunks.UnwrapLzo(OuterChunk(f.Raw));
        Require(new StaticMeshPackage("Outer.pkg",outer).Read(1).RenderLod0.NativeBytes.Span.SequenceEqual(lod.NativeBytes.Span),
            "Reuse existing outer LZO contract without changing source geometry");
    }
}
