using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>Decode a mip to straight 8-bit RGBA in storage order, without scaling or gamma conversion.</summary>
public static class TexturePixels {
    const int MaxPixels=64*1024*1024;

    public static int StorageBytes(string format,int width,int height) {
        if (width<=0 || height<=0 || width>16384 || height>16384 || (long)width*height>MaxPixels)
            throw new InvalidDataException($"Invalid texture dimensions {width} x {height}.");
        int blocks=((width+3)/4)*((height+3)/4);
        return format switch {
            "PF_DXT1" => 8*blocks,
            "PF_DXT3" or "PF_DXT5" or "PF_BC5" => 16*blocks,
            "PF_A8R8G8B8" => width*height*4,
            "PF_V8U8" => width*height*2,
            "PF_G8" => width*height,
            _ => throw new InvalidDataException("Unsupported texture format "+format)
        };
    }

    public static byte[] Rgba(string format,int width,int height,ReadOnlySpan<byte> data) {
        if (data.Length!=StorageBytes(format,width,height)) throw new InvalidDataException("Invalid mip byte count.");
        byte[] result=new byte[width*height*4];
        if (format is "PF_A8R8G8B8" or "PF_G8" or "PF_V8U8") {
            for (int i=0,offset=0;i<result.Length;i+=4) {
                if (format=="PF_G8") {
                    result[i]=result[i+1]=result[i+2]=data[offset++];
                    result[i+3]=255;
                } else if (format=="PF_V8U8") {
                    // Low byte U, high byte V. Preserve both signed bit patterns, including -128.
                    result[i]=data[offset++]; result[i+1]=data[offset++]; result[i+3]=255;
                } else {
                    result[i+2]=data[offset++]; result[i+1]=data[offset++];
                    result[i]=data[offset++]; result[i+3]=data[offset++];
                }
            }
            return result;
        }
        int stride=format=="PF_DXT1"?8:16;
        Span<byte> colors=stackalloc byte[16],alphas=stackalloc byte[8],green=stackalloc byte[8];
        for (int y=0;y<height;y+=4) for (int x=0;x<width;x+=4) {
            var block=data[..stride];
            data=data[stride..];
            if (format=="PF_BC5") {
                // Two independent unsigned channels. Do not infer a normal vector from the texture name.
                ulong r=Channel(block,alphas),g=Channel(block[8..],green);
                for (int py=0;py<4 && y+py<height;py++) for (int px=0;px<4 && x+px<width;px++) {
                    int bit=3*(py*4+px),p=4*((y+py)*width+x+px);
                    result[p]=alphas[(int)(r>>bit&7)];
                    result[p+1]=green[(int)(g>>bit&7)];
                    result[p+3]=255;
                }
                continue;
            }
            var rgb=block[^8..];
            ushort c0=BinaryPrimitives.ReadUInt16LittleEndian(rgb),c1=BinaryPrimitives.ReadUInt16LittleEndian(rgb[2..]);
            Rgb565(c0,colors);
            Rgb565(c1,colors[4..]);
            bool clear=stride==8 && c0<=c1;
            for (int k=0;k<3;k++) {
                int a=colors[k],b=colors[k+4];
                colors[k+8]=(byte)(clear?(a+b)/2:(2*a+b)/3);
                colors[k+12]=(byte)(clear?0:(a+2*b)/3);
            }
            colors[11]=255;
            colors[15]=clear?(byte)0:(byte)255;
            uint indices=BinaryPrimitives.ReadUInt32LittleEndian(rgb[4..]);
            ulong alpha=0;
            if (format=="PF_DXT3") alpha=BinaryPrimitives.ReadUInt64LittleEndian(block);
            if (format=="PF_DXT5") alpha=Channel(block,alphas);
            for (int py=0;py<4 && y+py<height;py++) for (int px=0;px<4 && x+px<width;px++) {
                int i=4*py+px, offset=4*((y+py)*width+x+px);
                int color=4*(int)((indices>>(2*i))&3);
                colors.Slice(color,4).CopyTo(result.AsSpan(offset,4));
                if (format=="PF_DXT3") result[offset+3]=(byte)(((alpha>>(4*i))&15)*17);
                if (format=="PF_DXT5") result[offset+3]=alphas[(int)((alpha>>(3*i))&7)];
            }
        }
        return result;
    }

    static ulong Channel(ReadOnlySpan<byte> block,Span<byte> palette) {
        int a=palette[0]=block[0],b=palette[1]=block[1];
        int d=a>b?7:5;
        for (int k=1;k<d;k++) palette[k+1]=(byte)(((d-k)*a+k*b)/d);
        if (d==5) { palette[6]=0; palette[7]=255; }
        return BinaryPrimitives.ReadUInt64LittleEndian(block)>>16;
    }

    static void Rgb565(ushort value,Span<byte> color) {
        int r=value>>11,g=value>>5&63,b=value&31;
        color[0]=(byte)((r<<3)|(r>>2));
        color[1]=(byte)((g<<2)|(g>>4));
        color[2]=(byte)((b<<3)|(b>>2));
        color[3]=255;
    }
}
