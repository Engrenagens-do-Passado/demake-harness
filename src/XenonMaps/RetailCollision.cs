using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Numerics;

namespace helengine.demake.xenon;

/// <summary>
/// Decodes a retail big-endian BSP collision resource from a local deflate page.
/// The caller identifies tags by cache version and supplies their file offsets.
/// Output is in map coordinates. Engine transforms and filtering belong to the caller.
/// </summary>
internal sealed class RetailCollision(byte[] data,int play,int zone,int bias)
{
    public sealed record Report(int WorldSurfaces,int WorldTriangles,int Models,int Instances,
        int SolidInstances,int Triangles,float MaxPlaneError);

    static void Require(bool condition,string what)
    {
        if (!condition) throw new InvalidDataException("Collision resource " + what);
    }
    static int I(byte[] bytes,int offset) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset,4));
    static int U(byte[] bytes,int offset) => BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(offset,2));
    static float F(byte[] bytes,int offset) => BitConverter.Int32BitsToSingle(I(bytes,offset));
    static Vector3 V(byte[] bytes,int offset) => new(F(bytes,offset),F(bytes,offset+4),F(bytes,offset+8));
    int Count(int p) => I(data,p);
    int Pointer(int p) => unchecked(Count(p)+bias);

    int Item(int pointer,int index,int stride)
    {
        Require((uint)index < Count(pointer-4),"index");
        int offset=checked(Pointer(pointer)+stride*index);
        Require(offset>=0 && offset<=data.Length-stride,"block");
        return offset;
    }

    byte[] LocalPage(int page)
    {
        Require(U(data,page+4)==65535,"external page unsupported");
        int offset=checked(Count(0x470)+Count(page+8));
        int compressed=Count(page+12), length=Count(page+16);
        Require(length is >0 and <=268435456 && compressed>0,"page length");
        Require(data[page+3]==0,"unsupported codec");
        using var stream=new MemoryStream(data,offset,compressed,false);
        using var codec=new DeflateStream(stream,CompressionMode.Decompress);
        var bytes=new byte[length];
        codec.ReadExactly(bytes);
        Require(codec.ReadByte()==-1,"page exceeds declared length");
        return bytes;
    }

    readonly record struct Triangle(Vector3 A,Vector3 B,Vector3 C,int Material,int Flags);

    /// <summary>Checks the surfaces against their planes and follows both orientations of shared edges.</summary>
    public Report Read(int bsp,Action<Vector3,Vector3,Vector3,int,int> add,
        int resourceOffset=0x37c,int placementsOffset=0x1b4,bool wideRoot=false)
    {
        ArgumentNullException.ThrowIfNull(add);
        Require(data.AsSpan(0,4).SequenceEqual("head"u8) && Count(4)==11,"header");
        int id=Count(bsp+resourceOffset);
        int resource=Item(zone+0x5c,id&65535,64);
        Require(U(data,resource+16)==(id>>>16) && data.AsSpan(resource,4).SequenceEqual("sbsp"u8)
            && data[resource+18]==5,"identity");
        int segment=Item(play+0x34,U(data,resource+34),16);
        var page=LocalPage(Item(play+0x1c,U(data,segment),88));
        int start=Count(segment+4);
        int meta=checked(Pointer(zone+0x148)+Count(resource+20)),length=Count(resource+24);
        Require(start>=0 && start<page.Length && length>=24 && meta>=0 && meta<=data.Length-length,"bounds");
        var fixups=new Dictionary<int,int>();
        for (int i=0;i<Count(resource+40);i++)
        {
            int fix=Item(resource+44,i,8);
            Require(fixups.TryAdd(Count(fix),Count(fix+4)),"duplicate fixup");
        }
        int Address(int address,int kind)
        {
            Require((address>>>29)==kind,"address kind");
            return address&0x1fffffff;
        }
        int Block(int q,int kind,int stride,out int count)
        {
            Require(q>=0 && q<=length-12,"definition");
            count=Count(meta+q);
            if (count==0) return 0;
            Require(count>0 && fixups.ContainsKey(q+4),"fixup");
            int offset=Address(fixups[q+4],kind);
            Require(offset+(long)count*stride<=(kind==1 ? length : page.Length-start),"array size");
            return kind==1 ? offset : start+offset;
        }
        float maxError=0;
        int worldSurfaces=0;
        Triangle[] Hull(int q,bool wide=false)
        {
            int width=wide ? 4 : 2;
            int Index(int offset) => wide ? I(page,offset) : U(page,offset);
            int surfaces=Block(q+60,2,8+width*2,out int n);
            if (n==0) return [];
            int planes=Block(q+12,2,16,out int planeCount);
            int edges=Block(q+72,2,6*width,out int edgeCount);
            int vertices=Block(q+84,2,wide ? 20 : 16,out int vertexCount);
            var triangles=new List<Triangle>(n);
            for (int i=0;i<n;i++)
            {
                int s=surfaces+(8+width*2)*i;
                int plane=Index(s)&(wide ? int.MaxValue : 32767), first=Index(s+width), edge=first;
                int material=U(page,s+2*width),flags=U(page,s+2*width+6);
                Require(plane<planeCount,"plane index");
                var normal=V(page,planes+16*plane);
                float distance=F(page,planes+16*plane+12);
                int count=0,expected=-1,initial=-1;
                Vector3 a=default,b=default;
                do
                {
                    Require(count<edgeCount && (uint)edge<edgeCount,"open edge ring");
                    int e=edges+6*width*edge;
                    int side=Index(e+4*width)==i ? 0 : width;
                    Require(Index(e+4*width+side)==i,"edge ownership");
                    int index=Index(e+side);
                    Require((uint)index<vertexCount && (count==0 || expected==index),"vertex continuity");
                    expected=Index(e+width-side);
                    edge=Index(e+2*width+side);
                    var point=V(page,vertices+(wide ? 20 : 16)*index);
                    float error=MathF.Abs(Vector3.Dot(normal,point)-distance);
                    Require(error<.001f,"surface plane disagreement");
                    maxError=Math.Max(maxError,error);
                    if (count==0) { a=point;initial=index; }
                    if (count>=2) triangles.Add(new Triangle(a,b,point,material,flags));
                    b=point;
                    count++;
                } while(edge!=first);
                Require(expected==initial && count>=3,"surface closure");
            }
            return triangles.ToArray();
        }

        int triangles=0,solidInstances=0;
        void Emit(Triangle[] hull,Matrix4x4 matrix)
        {
            foreach (var t in hull)
                add(Vector3.Transform(t.A,matrix),Vector3.Transform(t.B,matrix),Vector3.Transform(t.C,matrix),
                    t.Material,t.Flags);
            triangles+=hull.Length;
        }

        int root=Address(Count(resource+36),1);
        void EmitSections(int block,bool wide)
        {
            int world=Block(block,1,96,out int sections);
            for(int i=0;i<sections;i++)
            {
                int q=world+96*i;
                worldSurfaces+=Count(meta+q+60);
                Emit(Hull(q,wide),Matrix4x4.Identity);
            }
        }
        EmitSections(root,false);
        if (wideRoot) EmitSections(root+12,true);
        int definitions=Block(root+(wideRoot ? 24 : 12),1,184,out int models);
        int worldTriangles=triangles;
        var meshes=new Triangle[models][];
        for(int i=0;i<models;i++) meshes[i]=Hull(definitions+184*i+20);
        int instances=Count(bsp+placementsOffset-4);
        for(int i=0;i<instances;i++)
        {
            int row=Item(bsp+placementsOffset,i,120);
            int model=U(data,row+52);
            Require(model<models,"instance model");
            if (meshes[model].Length==0) continue;
            var scale=F(data,row);
            var x=V(data,row+4)*scale;
            var y=V(data,row+16)*scale;
            var z=V(data,row+28)*scale;
            var o=V(data,row+40);
            Emit(meshes[model],new Matrix4x4(x.X,x.Y,x.Z,0, y.X,y.Y,y.Z,0, z.X,z.Y,z.Z,0, o.X,o.Y,o.Z,1));
            solidInstances++;
        }
        return new Report(worldSurfaces,worldTriangles,models,instances,solidInstances,triangles,maxError);
    }
}
