using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>Validate the compressed and logical address spaces independently before allocating.</summary>
public static class PackageChunks {
    const int Maximum = 512 << 20;
    const int BlockBytes = 128 << 10;

    /// <summary>Identify a little-endian block prefix. Texture caches may share it and require separate validation.</summary>
    public static bool HasBlockPrefix(ReadOnlySpan<byte> data) => data.Length>=8 &&
        (uint)Word(data,0)==PackageVersion.Tag && Word(data,4)==BlockBytes;

    /// <summary>Decode exactly one outer UE3 block sequence, then require an inner package signature.</summary>
    public static byte[] UnwrapLzo(ReadOnlySpan<byte> data) {
        if (data.Length<24 || !HasBlockPrefix(data)) throw new InvalidDataException("Missing outer LZO block prefix.");
        int bytes=Word(data,12);
        if (bytes is <8 or >Maximum) throw new InvalidDataException("Outer LZO length is out of range.");
        int entries=(bytes+BlockBytes-1)/BlockBytes;
        if (Word(data,8)<=0 || 16L+entries*8L+Word(data,8)!=data.Length)
            throw new InvalidDataException("Invalid outer LZO directory length.");
        var decoded=new byte[bytes];
        ExpandChunk(data,decoded);
        PackageVersion.Read(decoded);
        return decoded;
    }

    internal static byte[] Expand(PackageHeader header, byte[] bytes,int trailer=4) {
        if (header.Chunks == 0) return bytes;
        if (header.CompressionFlags != 2) throw new InvalidDataException($"Unsupported package codec flags {header.CompressionFlags}.");
        int start = header.TableStart;
        if (start + header.Chunks * 16L > bytes.Length) throw new InvalidDataException("Short chunk directory.");
        int end = start, previous = start + header.Chunks * 16;
        for (int i=0; i<header.Chunks; i++) {
            int p = start - trailer + 16*i;
            int size = Word(bytes,p+4), pos = Word(bytes,p+8), length = Word(bytes,p+12);
            if (Word(bytes,p) != end || size < 1 || size > Maximum - end || pos < previous ||
                length < 16 || (long)pos + length > bytes.Length)
                throw new InvalidDataException($"Invalid extent for compressed chunk {i}.");
            previous = pos + length;
            end += size;
        }
        var decoded = new byte[end];
        bytes.AsSpan(0,start).CopyTo(decoded);
        for (int i=0; i<header.Chunks; i++) {
            int p = start - trailer + 16*i;
            ExpandChunk(bytes.AsSpan(Word(bytes,p+8),Word(bytes,p+12)), decoded.AsSpan(Word(bytes,p),Word(bytes,p+4)));
        }
        return decoded;
    }

    internal static void ExpandChunk(ReadOnlySpan<byte> source, Span<byte> destination) {
        if (source.Length<16 || destination.IsEmpty || destination.Length>Maximum)
            throw new InvalidDataException("Invalid block sequence size.");
        int block = Word(source,4);
        if ((uint)Word(source,0) != PackageVersion.Tag || block != BlockBytes || Word(source,12) != destination.Length)
            throw new InvalidDataException("Unexpected chunk signature, block size or logical length.");
        int blocks = (destination.Length + block - 1) / block;
        int packed = 16 + blocks*8;
        if (packed > source.Length || Word(source,8) != source.Length - packed)
            throw new InvalidDataException("Unexpected packed chunk length.");
        int raw = 0;
        for (int i=0; i<blocks; i++) {
            int stored = Word(source,16+i*8), wanted = Word(source,20+i*8);
            if (stored <= 0 || stored > source.Length-packed || wanted != Math.Min(block,destination.Length-raw))
                throw new InvalidDataException($"Invalid compressed block {i}.");
            new LzoBlock(source.Slice(packed,stored),destination.Slice(raw,wanted)).Decode();
            packed += stored;
            raw += wanted;
        }
        if (packed != source.Length || raw != destination.Length)
            throw new InvalidDataException("Unconsumed bytes in compressed chunk.");
    }

    static int Word(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
}
