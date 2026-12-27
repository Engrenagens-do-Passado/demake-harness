using System.IO.Compression;
using System.Text;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    // Observed IWffu100 v5 records only. A match is a candidate, not an asset-directory entry.
    void FastFile(string path)
    {
        Source(path);
        using var file=File.OpenRead(path);
        byte[] header=new byte[12];
        file.ReadExactly(header);
        Check(header.AsSpan(0,8).SequenceEqual("IWffu100"u8) && I(header,8)==5,"Unsupported fastfile");
        using var compressed=new ZLibStream(file,CompressionMode.Decompress);
        compressed.ReadExactly(header.AsSpan(0,4));
        int length=checked(I(header,0)+44);
        Check(length is >=60 and <=268435456,"Fastfile size out of range");
        byte[] b=new byte[length];
        header.AsSpan(0,4).CopyTo(b);
        compressed.ReadExactly(b.AsSpan(4));
        Check(compressed.ReadByte()==-1 && I(b,48)==-1 && I(b,56)==-1,"Invalid fastfile index");
        int strings=I(b,44),assets=I(b,52);
        Range(b,60,strings,4);
        int pos=60+4*strings;
        for(int i=0;i<strings;i++)
        {
            if(I(b,60+4*i)!=-1)continue;
            pos=Array.IndexOf(b,(byte)0,pos)+1;
            Check(pos!=0,"Missing string terminator");
        }
        Range(b,pos,assets,8);
        var types=new Dictionary<int,int>();
        for(int i=0;i<assets;i++)
        {
            int type=I(b,pos+8*i);
            types[type]=types.GetValueOrDefault(type)+1;
        }
        string source=Path.GetFileName(path);
        Record(source,"ff-index",new {strings,assets,types});
        // The name follows a 220 byte model header, then a NUL, bone ID, flags and bind transform.
        for(int h=pos+assets*8;h<=length-312;h++)
        {
            if(b[h]!=255 || I(b,h)!=-1 || b[h+4]!=1 || b[h+5]!=1 || b[h+6]==0 ||
                I(b,h+8)!=-1 || I(b,h+28)!=-1) continue;
            int text=h+220,end=Array.IndexOf(b,(byte)0,text,Math.Min(125,length-text));
            if(end<=text) continue;
            string name=Encoding.Latin1.GetString(b,text,end-text);
            if(!name.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or '.' or '/')) continue;
            int start=end+36,count=b[h+6];
            if(start+56*count>length || I(b,start+12)!=-1 || I(b,start+28)!=-1)continue;
            string key=$"{source}/0x{h:X}/{name}";
            Mesh mesh;
            try {mesh=Rigid(b,start,count);}
            catch(InvalidDataException ex){Record(key,"ff-rejected",ex.Message);continue;}
            Model(key,mesh);
        }
    }

    static Mesh Rigid(byte[] b,int start,int count)
    {
        var mesh=new Mesh();
        int pos=start+56*count;
        for(int j=0;j<count;j++)
        {
            int at=start+56*j,nv=U(b,at+2),nt=U(b,at+4);
            Check(b[at+1]<=1 && nv>=3 && nt>=1 && I(b,at+12)==-1 && I(b,at+24)==0 &&
                I(b,at+28)==-1 && I(b,at+32)==1 && I(b,at+36)==-1,"Unsupported surface");
            Range(b,pos,nv,32);
            int first=mesh.positions.Count,from=mesh.indices.Count;
            for(int k=0;k<nv;k++,pos+=32)
            {
                Check(Math.Abs(F(b,pos+12))==1,"Invalid tangent sign");
                mesh.positions.Add(new(F(b,pos),F(b,pos+4),F(b,pos+8)));
                float u=(float)BitConverter.ToHalf(b,pos+20),v=(float)BitConverter.ToHalf(b,pos+22);
                Check(float.IsFinite(u)&&float.IsFinite(v),"Nonfinite UV");
                mesh.uv.Add(new(u,v));
                float x=b[pos+24]-127,y=b[pos+25]-127,z=b[pos+26]-127;
                float mag=MathF.Sqrt(x*x+y*y+z*z);
                Check(mag>0,"Zero normal");
                mesh.normals.Add(new(x/mag,y/mag,z/mag));
            }
            Range(b,pos,1,12);
            Check(U(b,pos+2)==nv && U(b,pos+6)==nt,"Rigid group count mismatch");
            int tree=I(b,pos+8);
            pos+=12;
            if(tree==-1)
            {
                Range(b,pos,1,40);
                int nodes=I(b,pos+24),leaves=I(b,pos+32);
                pos+=40;
                Range(b,pos,nodes,16);
                pos+=16*nodes;
                Range(b,pos,leaves,2);
                pos+=2*leaves;
            }
            else Check(tree==0,"Shared tree");
            Range(b,pos,nt,6);
            for(int i=0;i<3*nt;i++,pos+=2)
            {
                int index=U(b,pos);
                Check(index<nv,"Invalid local index");
                mesh.indices.Add((uint)(first+index));
            }
            mesh.Part($"surface_{j}",from);
        }
        return mesh;
    }
}
