#if LONGPLAY
using System.Numerics;
using System.Text.Json;

namespace helengine.demake.unreal3.ReferenceWindow;

internal readonly record struct CameraPose(double X,double Y,double Z,double Yaw,double Pitch)
{
    public Vector3 Center=>new((float)X,(float)Y,(float)Z);
    public (Vector3 Right,Vector3 Down,Vector3 Forward) Basis()
    {
        var (s,c)=MathF.SinCos((float)(Yaw*Math.PI/180));
        var (a,b)=MathF.SinCos((float)(Pitch*Math.PI/180));
        return (new(s,-c,0),new(c*a,s*a,-b),new(c*b,s*b,a));
    }
}

// Evaluate the visibility, depth and luminance expected at feature locations.
// This is a measurement model only. No pixels or poses from here are supplied
// to a gameplay renderer. Actual footage is recorded from the engine.
internal sealed class SurfaceProjection
{
    readonly record struct Vertex(Vector3 Point,Vector2 Uv);
    readonly record struct Face(Vertex A,Vertex B,Vertex C,int Texture);
    readonly record struct Texture(int Width,int Height,byte[] Luma);
    readonly Texture[] textures;
    readonly Face[] faces;
    const float Near=1;
    public readonly int Width,Height;
    public readonly double Focal;
    public readonly float[] InverseDepth;
    public readonly byte[] Values;
    public readonly string Revision;

    public SurfaceProjection(string path,string selection,int width,int height,double focal)
    {
        var groups=selection.Split(',').Select(x=>int.Parse(x,System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.ChangeExtension(path,".json")));
        var manifest=doc.RootElement;
        if(Program.Hash(path)!=manifest.GetProperty("hash").GetString() ||
           width<64 || height<64 || width>2048 || height>2048 || focal<10 || !double.IsFinite(focal))
            throw new InvalidDataException("Incompatible surface or camera");
        Revision=manifest.GetProperty("revision").GetString()!;
        Width=width;Height=height;Focal=focal;
        InverseDepth=new float[width*height];
        Values=new byte[width*height];
        using var stream=File.OpenRead(path);
        using var reader=new BinaryReader(stream);
        if(!reader.ReadBytes(4).SequenceEqual("HFM1"u8.ToArray()))
            throw new InvalidDataException("Expected a matching cache");
        int images=reader.ReadInt32(),surfaces=reader.ReadInt32();
        if(images is <1 or >65536 || surfaces is <1 or >131072)
            throw new InvalidDataException("Bad surface count");
        textures=new Texture[images];
        for(int i=0;i<images;i++)
        {
            int w=reader.ReadInt32(),h=reader.ReadInt32();
            if(w is <1 or >8192 || h is <1 or >8192)throw new InvalidDataException("Bad texture");
            var luma=reader.ReadBytes(checked(w*h));
            if(luma.Length!=w*h)throw new EndOfStreamException();
            textures[i]=new(w,h,luma);
        }
        Vertex Read()=>new(new(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle()),new(reader.ReadSingle(),reader.ReadSingle()));
        var result=new List<Face>();
        for(int i=0;i<surfaces;i++)
        {
            int owner=reader.ReadInt32(),texture=reader.ReadInt32(),count=reader.ReadInt32();
            float opacity=reader.ReadSingle();
            if((uint)texture>=images || count<1 || count>5000000)throw new InvalidDataException("Bad triangles");
            if(groups.Contains(owner) && opacity>96)
                for(int k=0;k<count;k++)result.Add(new(Read(),Read(),Read(),texture));
            else stream.Seek(count*60L,SeekOrigin.Current);
        }
        if(stream.Position!=stream.Length || result.Count==0)throw new InvalidDataException("No matching geometry");
        faces=result.ToArray();
    }

    static Vertex Clip(Vertex a,Vertex b)
    {
        float t=(Near-a.Point.Z)/(b.Point.Z-a.Point.Z);
        return new(Vector3.Lerp(a.Point,b.Point,t),Vector2.Lerp(a.Uv,b.Uv,t));
    }

    public void Evaluate(CameraPose pose)
    {
        var center=pose.Center;
        var (right,down,front)=pose.Basis();
        Vertex Local(Vertex vertex)
        {
            var d=vertex.Point-center;
            return new(new(Vector3.Dot(d,right),Vector3.Dot(d,down),Vector3.Dot(d,front)),vertex.Uv);
        }
        Array.Clear(Values);Array.Clear(InverseDepth);
        Span<Vertex> tri=stackalloc Vertex[3],polygon=stackalloc Vertex[4];
        float hx=Width*.5f/(float)Focal,hy=Height*.5f/(float)Focal;
        foreach(ref readonly var face in faces.AsSpan())
        {
            var a=Local(face.A);var b=Local(face.B);var c=Local(face.C);
            var p=a.Point;var q=b.Point;var r=c.Point;
            if((p.Z<Near && q.Z<Near && r.Z<Near) ||
               (p.X>hx*p.Z && q.X>hx*q.Z && r.X>hx*r.Z) ||
               (-p.X>hx*p.Z && -q.X>hx*q.Z && -r.X>hx*r.Z) ||
               (p.Y>hy*p.Z && q.Y>hy*q.Z && r.Y>hy*r.Z) ||
               (-p.Y>hy*p.Z && -q.Y>hy*q.Z && -r.Y>hy*r.Z))continue;
            if(p.Z>=Near && q.Z>=Near && r.Z>=Near){Sample(a,b,c,textures[face.Texture]);continue;}
            tri[0]=a;tri[1]=b;tri[2]=c;
            int count=0;
            for(int k=0;k<3;k++)
            {
                var u=tri[k];var v=tri[(k+1)%3];
                if(u.Point.Z>=Near)polygon[count++]=u;
                if((u.Point.Z>=Near)!=(v.Point.Z>=Near))polygon[count++]=Clip(u,v);
            }
            for(int k=2;k<count;k++)Sample(polygon[0],polygon[k-1],polygon[k],textures[face.Texture]);
        }
    }

    void Sample(Vertex a,Vertex b,Vertex c,Texture image)
    {
        float za=1/a.Point.Z,zb=1/b.Point.Z,zc=1/c.Point.Z;
        float f=(float)Focal,cx=(Width-1)*.5f,cy=(Height-1)*.5f;
        float ax=cx+f*za*a.Point.X,ay=cy+f*za*a.Point.Y;
        float bx=cx+f*zb*b.Point.X,by=cy+f*zb*b.Point.Y;
        float dx=cx+f*zc*c.Point.X,dy=cy+f*zc*c.Point.Y;
        int x1=Math.Max(0,(int)MathF.Ceiling(MathF.Min(ax,MathF.Min(bx,dx))));
        int x2=Math.Min(Width-1,(int)MathF.Max(ax,MathF.Max(bx,dx)));
        int y1=Math.Max(0,(int)MathF.Ceiling(MathF.Min(ay,MathF.Min(by,dy))));
        int y2=Math.Min(Height-1,(int)MathF.Max(ay,MathF.Max(by,dy)));
        float det=(bx-ax)*(dy-ay)-(dx-ax)*(by-ay);
        if(x1>x2 || y1>y2 || MathF.Abs(det)<1e-5f)return;
        float dbx=(dy-ay)/det,dby=(ax-dx)/det,dcx=(ay-by)/det,dcy=(bx-ax)/det;
        for(int y=y1;y<=y2;y++)
        {
            float u0=(y-ay)*dby,v0=(y-ay)*dcy;
            int row=y*Width;
            for(int x=x1;x<=x2;x++)
            {
                float u=u0+(x-ax)*dbx,v=v0+(x-ax)*dcx,w=1-u-v;
                if(u<-.00003f || v<-.00003f || w<-.00003f)continue;
                float au=w*za,bu=u*zb,cu=v*zc;
                float inv=au+bu+cu;
                int i=row+x;
                if(inv<=InverseDepth[i])continue;
                InverseDepth[i]=inv;
                var t=(a.Uv*au+b.Uv*bu+c.Uv*cu)/inv;
                float sx=(t.X-MathF.Floor(t.X))*image.Width-.5f;
                float sy=(t.Y-MathF.Floor(t.Y))*image.Height-.5f;
                int tx=(int)MathF.Floor(sx),ty=(int)MathF.Floor(sy);
                float fx=sx-tx,fy=sy-ty;
                if(tx<0)tx=image.Width-1;
                if(ty<0)ty=image.Height-1;
                int left=tx,right=tx==image.Width-1?0:tx+1;
                int upper=ty*image.Width,lower=ty==image.Height-1?0:upper+image.Width;
                var data=image.Luma;
                float top=data[upper+left]*(1-fx)+data[upper+right]*fx;
                float bottom=data[lower+left]*(1-fx)+data[lower+right]*fx;
                Values[i]=(byte)(top*(1-fy)+bottom*fy+.5f);
            }
        }
    }
}
#endif
