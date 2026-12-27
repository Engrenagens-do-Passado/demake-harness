using System.Text;
using helengine.demake.unreal3;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    static void Range(byte[] data,int at,int count,int stride)
    {
        Check(at>=0 && count>=0 && (long)at+(long)count*stride<=data.Length,"Cache extent outside file");
    }

    void Halo(string path,string resources)
    {
        Source(path);
        if(!inputs.ContainsKey(Path.GetFileName(resources))) Source(resources);
        byte[] b=File.ReadAllBytes(path),r=File.ReadAllBytes(resources);
        Check(b.Length>=2048 && b.AsSpan(0,4).SequenceEqual("daeh"u8) && I(b,4) is 7 or 609 &&
            I(b,8)==b.Length && I(r,0)==1,"Unsupported cache");
        int table=I(b,16);
        Range(b,table,1,40);
        Check(b.AsSpan(table+36,4).SequenceEqual("sgat"u8),"Invalid tag table");
        int bias=checked(I(b,table)-table-40),count=I(b,table+12);
        Range(b,table+40,count,32);
        for(int id=0;id<count;id++)
        {
            int at=table+40+32*id;
            int offset=checked(I(b,at+16)-bias);
            Range(b,offset,1,1);
            int end=Array.IndexOf(b,(byte)0,offset,Math.Min(1024,b.Length-offset));
            Check(end>=offset,"Unterminated tag");
            string source=Path.GetFileName(path)+"/"+id+"/"+Encoding.Latin1.GetString(b,offset,end-offset);
            int ptr=I(b,at+20);
            if(b.AsSpan(at,4).SequenceEqual("2dom"u8))
                Geometry(source,b,checked(ptr-bias),bias,table);
            else if(b.AsSpan(at,4).SequenceEqual("mtib"u8))
            {
                if(I(b,at+24)==0) Bitmaps(source,b,r,checked(ptr-bias),bias);
                else
                {
                    Check(I(b,4)==609 && ptr>=0 && ptr<I(r,12),"Bad resource index");
                    int entry=checked(I(r,8)+12*ptr);
                    Range(r,entry,1,12);
                    int pos=I(r,entry+8),size=I(r,entry+4);
                    Range(r,pos,size,1);
                    int name=checked(I(r,4)+I(r,entry));
                    Range(r,name,1,end-offset+1);
                    Check(b.AsSpan(offset,end-offset+1).SequenceEqual(r.AsSpan(name,end-offset+1)),"Resource name mismatch");
                    Bitmaps(source,r.AsSpan(pos,size).ToArray(),r,0,0);
                }
            }
            else Record(source,"tag-"+Encoding.ASCII.GetString(b,at,4));
        }
    }

    void Bitmaps(string source,byte[] data,byte[] resources,int pos,int bias)
    {
        Range(data,pos,1,108);
        int n=I(data,pos+96),first=checked(I(data,pos+100)-bias);
        if(n==0){Record(source,"empty");return;}
        Range(data,first,n,48);
        for(int j=0;j<n;j++)
        {
            int a=first+j*48;
            string name=source+"/bitmap-"+j;
            Check(data.AsSpan(a,4).SequenceEqual("mtib"u8),"Invalid bitmap tag");
            if(U(data,a+10)!=0 || U(data,a+8)!=1 || (U(data,a+14)&1)==0)
            {Record(name,"bitmap-nonexternal-or-not-2d");continue;}
            int w=U(data,a+4),h=U(data,a+6),code=U(data,a+12);
            string? format=code switch {14=>"PF_DXT1",15=>"PF_DXT3",16=>"PF_DXT5",10 or 11=>"PF_A8R8G8B8",_=>null};
            if(format==null){Record(name,"bitmap-codec-"+code);continue;}
            int length=TexturePixels.StorageBytes(format,w,h),start=I(data,a+24),size=I(data,a+28);
            Range(resources,start,size,1);
            Check(length<=size,"Bitmap mip exceeds record");
            byte[] rgba=TexturePixels.Rgba(format,w,h,resources.AsSpan(start,length));
            if(code==10)for(int k=3;k<rgba.Length;k+=4)rgba[k]=255;
            Texture(name,w,h,rgba);
        }
    }

    void Geometry(string source,byte[] b,int p,int bias,int table)
    {
        Range(b,p,1,232);
        float u=F(b,p+48),v=F(b,p+52);
        if(u==0)u=1;
        if(v==0)v=1;
        int geometries=I(b,p+208),start=checked(I(b,p+212)-bias);
        Range(b,start,geometries,48);
        int vb=I(b,table+20),ib=checked(vb+I(b,table+28)),end=checked(vb+I(b,table+32));
        Check(vb>=0 && vb<=ib && ib<=end && end<=b.Length,"Invalid model buffers");
        for(int g=0;g<geometries;g++)
        {
            int geo=start+48*g,n=I(b,geo+36),parts=checked(I(b,geo+40)-bias);
            Range(b,parts,n,132);
            var mesh=new Mesh();
            for(int j=0;j<n;j++)
            {
                int a=parts+132*j;
                Check(I(b,a+68)==1 && I(b,a+84)==4 && I(b,a+76)==I(b,a+80),"Unknown geometry encoding");
                int vertices=I(b,a+88),indices=checked(I(b,a+72)+2);
                int vo=checked(vb+I(b,a+100)),io=checked(ib+I(b,a+76));
                Range(b,vo,vertices,68);
                Range(b,io,indices,2);
                Check(vo>=vb && vo+68L*vertices<=ib && io>=ib && io+2L*indices<=end,"Geometry overrun");
                int first=mesh.positions.Count,from=mesh.indices.Count;
                for(int k=0;k<vertices;k++)
                {
                    int vertex=vo+68*k;
                    mesh.Vertex(b,vertex,vertex+12,vertex+48,u,v);
                }
                for(int k=2;k<indices;k++)
                {
                    int x=U(b,io+2*k-4),y=U(b,io+2*k-2),z=U(b,io+2*k);
                    Check(x<vertices && y<vertices && z<vertices,"Strip index out of bounds");
                    if(x==y || y==z || x==z)continue;
                    if((k&1)!=0)(x,y)=(y,x);
                    mesh.indices.Add((uint)(first+x));
                    mesh.indices.Add((uint)(first+y));
                    mesh.indices.Add((uint)(first+z));
                }
                mesh.Part($"shader_{U(b,a+4)}_part_{j}",from);
            }
            Model(source+"/geometry-"+g,mesh);
        }
    }
}
