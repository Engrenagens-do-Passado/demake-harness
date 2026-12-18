using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static partial class Program {
    static void Pixels() {
        // Full red, full blue and both intermediate colors, repeated on each row.
        byte[] four=[0,248,31,0,228,228,228,228];
        byte[] expected=[255,0,0,255, 0,0,255,255, 170,0,85,255, 85,0,170,255];
        var rgba=TexturePixels.Rgba("PF_DXT1",4,4,four);
        Require(rgba.SequenceEqual(Enumerable.Repeat(expected,4).SelectMany(x=>x)),"DXT1 palette and slot order");
        byte[] transparent=[31,0,0,248,228,228,228,228];
        byte[] clear=[0,0,255,255, 255,0,0,255, 127,0,127,255, 0,0,0,0];
        Require(TexturePixels.Rgba("PF_DXT1",4,1,transparent).SequenceEqual(clear),"DXT1 transparent fourth entry");
        byte[] alpha=[16,50,84,118,152,186,220,254];
        var explicitAlpha=TexturePixels.Rgba("PF_DXT3",4,4,[..alpha,..transparent]);
        for (int i=0;i<16;i++) {
            Require(explicitAlpha[i*4+3]==17*i,"DXT3 alpha order");
            if ((i&3)==3) Require(explicitAlpha[i*4+2]==85 && explicitAlpha[i*4]==170,"DXT3 always has four colors");
        }

        // Eight 3-bit selectors repeated across the byte boundary in two rows.
        ulong selectors=0;
        for (int i=0;i<16;i++) selectors|=(ulong)(i&7)<<(16+3*i);
        void Interpolated(byte start,byte end,byte[] palette) {
            byte[] block=new byte[16];
            BinaryPrimitives.WriteUInt64LittleEndian(block,selectors|start|(ulong)end<<8);
            four.CopyTo(block,8);
            var result=TexturePixels.Rgba("PF_DXT5",4,4,block);
            for (int i=0;i<16;i++) {
                Require(result[i*4+3]==palette[i&7],"DXT5 alpha interpolation");
                Require(result.AsSpan(i*4,3).SequenceEqual(expected.AsSpan((i&3)*4,3)),"DXT5 color");
            }
        }
        Interpolated(255,0,[255,0,218,182,145,109,72,36]);
        Interpolated(0,255,[0,255,51,102,153,204,0,255]);
        Interpolated(23,23,[23,23,23,23,23,23,0,255]);
        byte[] dual=new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(dual,selectors|255);
        BinaryPrimitives.WriteUInt64LittleEndian(dual.AsSpan(8),(~selectors&~65535ul)|0xff00);
        var decoded=TexturePixels.Rgba("PF_BC5",4,4,dual);
        byte[] red=[255,0,218,182,145,109,72,36],green=[255,0,204,153,102,51,255,0];
        for (int i=0;i<16;i++)
            Require(decoded.AsSpan(i*4,4).SequenceEqual(new byte[]{red[i&7],green[i&7],0,255}),"Independent BC5 selectors, no inferred blue");
        Require(TexturePixels.Rgba("PF_BC5",3,1,dual).SequenceEqual(decoded[..12]),"BC5 cropped row");
        Reject(()=>TexturePixels.Rgba("PF_BC5",4,4,dual[..15]),"Missing BC5 green byte");
        byte[] tiled=TexturePixels.Rgba("PF_DXT1",5,5,[..four,..transparent,..transparent,..four]);
        Require(tiled.Length==100 && tiled[16]==0 && tiled[18]==255 && tiled[80]==0 && tiled[96]==255,
            "Non-aligned block rows and columns");
        Require(TexturePixels.Rgba("PF_DXT1",1,1,four).SequenceEqual(expected[..4]),"Single texel mip");
        Require(TexturePixels.Rgba("PF_A8R8G8B8",2,1,[3,2,1,0,0,1,2,3]).SequenceEqual(new byte[]{1,2,3,0,2,1,0,3}),"LE BGRA to RGBA");
        Require(TexturePixels.Rgba("PF_G8",2,1,[20,100]).SequenceEqual(new byte[]{20,20,20,255,100,100,100,255}),"G8 without gamma adjustment");
        Require(TexturePixels.Rgba("PF_V8U8",3,1,[128,127,0,255,1,129]).SequenceEqual(
            new byte[]{128,127,0,255,0,255,0,255,1,129,0,255}),"Lossless signed U and V byte order");
        Reject(()=>TexturePixels.Rgba("PF_V8U8",4,4,new byte[31]),"Missing V8U8 byte");
        Reject(()=>TexturePixels.Rgba("PF_DXT1",4,4,four[..7]),"Incomplete color block");
        Reject(()=>TexturePixels.Rgba("PF_DXT3",4,4,new byte[17]),"Unused bytes in alpha block");
        Reject(()=>TexturePixels.StorageBytes("PF_DXT5",0,5),"Zero width");
        Reject(()=>TexturePixels.StorageBytes("PF_DXT1",5,-1),"Negative height");
        Reject(()=>TexturePixels.StorageBytes("PF_G8",int.MaxValue,int.MaxValue),"Dimensions overflow");
        Reject(()=>TexturePixels.StorageBytes("PF_A8R8G8B8",16384,16384),"Oversized uncompressed image");
        Reject(()=>TexturePixels.StorageBytes("PF_unknown",4,4),"No guessed codec");
        Reject(()=>PackageChunks.ExpandChunk([],new byte[16]),"Truncated bulk stream");
        Reject(()=>PackageChunks.ExpandChunk(new byte[32],[]),"Empty bulk stream");
    }
}
