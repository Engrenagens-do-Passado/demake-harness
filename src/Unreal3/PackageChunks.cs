using System.Buffers.Binary;

namespace Unreal3;

/// <summary>Validate the compressed and logical address spaces independently before allocating.</summary>
internal static class PackageChunks {
    const int Maximum = 512 << 20;
    const int BlockBytes = 128 << 10;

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

    static void ExpandChunk(ReadOnlySpan<byte> source, Span<byte> destination) {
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
