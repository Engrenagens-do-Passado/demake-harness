using System.Buffers.Binary;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    sealed record RareMesh(string Name, float[] Positions, float[]? Uv, uint[] Indices);
    sealed record RareBuffer(int VertexOffset, int Count, int Stride, int UvOffset, List<uint> Indices,
        int Number, int Shader);

    // Offsets in the observed model graph are relative to the individual .data or .gpu slice.
    // Keep section positions at the call site for receipts. Never apply them a second time.
    static RareMesh[] RareModels(string name, byte[] metadata, byte[] gpu, uint metadataOffset = 0, uint gpuOffset = 0,
        Action<RareBuffer,int,int>? onDraw = null)
    {
        if (metadata.Length < 32 || gpu.Length < 12) throw new InvalidDataException("Short model data.");
        int Read(int p) => RareValue(metadata, p);
        // When the transform table is omitted, the inline root pointer is at 0x14.
        int matrices = Read(20);
        if (matrices != 0xb0 && matrices > (metadata.Length - 28) / 52) throw new InvalidDataException("Unknown model transform layout.");
        int root = matrices == 0xb0 ? matrices : Read(24 + 52 * matrices);
        if (root < (matrices == 0xb0 ? 0xb0 : 28 + 52 * matrices) || root > metadata.Length - 16 || metadata[root] != 0)
            throw new InvalidDataException("Unknown model root.");
        var buffers = new List<RareBuffer>();
        var todo = new Stack<(int Node, int Parent, int Shader, bool HasUv, RareBuffer? Stream)>();
        var seen = new HashSet<int>();
        todo.Push((root, 0, -1, false, null));
        long vertices = 0, indices = 0;
        while (todo.TryPop(out var entry))
        {
            var (p, parent, shader, hasUv, stream) = entry;
            if ((p & 3) != 0 || p > metadata.Length - 16 || !seen.Add(p) || seen.Count > 65536 || Read(p + 12) != parent)
                throw new InvalidDataException("Broken model node graph.");
            int child = Read(p + 4), sibling = Read(p + 8);
            if (sibling != 0) todo.Push((sibling, parent, shader, hasUv, stream));
            switch (metadata[p])
            {
                case 0 when p == root:
                case 3: case 4: case 5:
                    break;
                case 1:
                    if (Read(p + 24) < 1) throw new InvalidDataException("No vertex shader.");
                    hasUv = metadata[p + 17] != 0;
                    shader = Read(Read(p + 28) + 4);
                    stream = null;
                    break;
                case 2:
                    int streams = Read(p + 16) >> 16 & 255;
                    if (shader < 0 || streams is < 1 or > 32) throw new InvalidDataException("Unsupported vertex streams.");
                    int count = Read(p + 24), header = Read(p + 28);
                    int offset = Read(header), size = Read(header + 4), stride = Read(header + 8) >> 16;
                    if (count < 3 || count > 65536 || stride is < 16 or > 256 || (stride & 3) != 0 ||
                        size < count * stride || offset > gpu.Length - size || (vertices += count) > 4000000)
                        throw new InvalidDataException("Invalid vertex range.");
                    int uv = RareUvOffset(gpu, shader, stride, hasUv);
                    // Optional GPU channels have their own descriptors. Only the primary
                    // stream is used when the shader fetches both XYZ and UV there.
                    for (int i = 1; i < streams; i++)
                    {
                        int next = header + i * 12;
                        int extraSize = Read(next + 4), extraStride = Read(next + 8) >> 16;
                        if (extraStride != 4 || extraSize < count * extraStride || Read(next) > gpu.Length - extraSize)
                            throw new InvalidDataException("Unsupported auxiliary vertex range.");
                    }
                    stream = new(offset, count, stride, uv, [], buffers.Count, shader);
                    buffers.Add(stream);
                    break;
                case 6: case 7:
                    if (stream == null || Read(p + 32) != stream.Count || Read(p + 28) is not (0 or 0x30000) || Read(p + 36) != 0)
                        throw new InvalidDataException("Unknown indexed draw range.");
                    int total = Read(p + 20);
                    if (total != 3L * Read(p + 24)) throw new InvalidDataException("Expected a triangle list.");
                    int before = stream.Indices.Count;
                    if (total != 0) AddTriangles(Read(p + 40), total);
                    else
                    {
                        // Split draws have up to eight index offsets and a parallel array of counts.
                        for (int slot = 0; slot < 8; slot++)
                        {
                            int at = Read(p + 72 + 4 * slot), length = Read(p + 104 + 4 * slot);
                            if (length != 0 || at != 0)
                            {
                                // In split draws the low halfword is the index count. The
                                // high field may be smaller than the number of triangles.
                                if ((length & 65535) < 3 * (length >> 16))
                                    throw new InvalidDataException("Unknown packed triangle count.");
                                AddTriangles(at, length & 65535);
                            }
                        }
                    }
                    if (before == stream.Indices.Count) throw new InvalidDataException("Empty draw.");
                    onDraw?.Invoke(stream, parent, before);
                    break;

                    void AddTriangles(int at, int length)
                    {
                        if (length <= 0 || length % 3 != 0 || (at & 1) != 0 || at > gpu.Length - 2L * length ||
                            (indices += length) > 12000000) throw new InvalidDataException("Invalid triangle range.");
                        for (int i = 0; i < length; i++)
                        {
                            ushort ix = BinaryPrimitives.ReadUInt16BigEndian(gpu.AsSpan(at + 2 * i));
                            if (ix >= stream.Count) throw new InvalidDataException("Triangle references an invalid vertex.");
                            stream.Indices.Add(ix);
                        }
                    }
                default: throw new InvalidDataException($"Unknown model node {metadata[p]}.");
            }
            if (child != 0) todo.Push((child, p, shader, hasUv, stream));
        }
        if (buffers.Count == 0) throw new InvalidDataException("No vertex streams.");
        return buffers.Select((b, number) =>
        {
            if (b.Indices.Count == 0) throw new InvalidDataException("Unused vertex stream.");
            var xyz = new float[3 * b.Count];
            var uv = b.UvOffset < 0 ? null : new float[2 * b.Count];
            for (int i = 0; i < b.Count; i++)
            {
                var vertex = gpu.AsSpan(b.VertexOffset + i * b.Stride, b.Stride);
                for (int j = 0; j < 3; j++) xyz[i * 3 + j] = BinaryPrimitives.ReadSingleBigEndian(vertex[(4 * j)..]);
                if (uv != null)
                    for (int j = 0; j < 2; j++) uv[i * 2 + j] = (float)BinaryPrimitives.ReadHalfBigEndian(vertex[(b.UvOffset + 2 * j)..]);
            }
            if (!xyz.All(float.IsFinite) || uv is not null && !uv.All(float.IsFinite)) throw new InvalidDataException("Nonfinite geometry.");
            return new RareMesh($"{name}-{number}", xyz, uv, b.Indices.ToArray());
        }).ToArray();
    }

    static int RareValue(byte[] data, int p)
    {
        if (p < 0 || p > data.Length - 4) throw new InvalidDataException("Truncated model field.");
        int value = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(p));
        return value < 0 ? throw new InvalidDataException("Invalid model field.") : value;
    }

    // Layout from Xenia's VertexFetchInstruction (ucode.h) and VertexFormat (xenos.h).
    // Restrict this to a contiguous initial vfetch run with position at zero, followed
    // by packed vectors and the first half2 coordinate pair with a YX swizzle.
    static int RareUvOffset(byte[] gpu, int shader, int stride, bool hasUv)
    {
        if (shader > gpu.Length - 12) throw new InvalidDataException("Shader outside the GPU slice.");
        int first = shader + 12 * (BinaryPrimitives.ReadUInt16BigEndian(gpu.AsSpan(shader + 2)) & 0xfff);
        for (int n = 0; n < 16; n++)
        {
            int p = first + 12 * n;
            if (p > gpu.Length - 12) break;
            uint op = BinaryPrimitives.ReadUInt32BigEndian(gpu.AsSpan(p));
            uint spec = BinaryPrimitives.ReadUInt32BigEndian(gpu.AsSpan(p + 4));
            uint field = BinaryPrimitives.ReadUInt32BigEndian(gpu.AsSpan(p + 8));
            int offset = (int)(field >> 8) * 4;
            if ((op & 0x8001f) != 0x80000 || (field & 255) * 4 != stride || offset > stride - 4) break;
            if (n == 0)
            {
                if ((spec & 0x3f0fff) != 0x390a88 || offset != 0) break;
                // A zero UV count can still be followed by a half2 fetch for weights.
                if (!hasUv) return -1;
            }
            else if ((spec & 0x3f0000) == 0x1f0000)
            {
                if ((spec & 0xfff) == 0xb01 && offset >= 12) return offset;
                break;
            }
        }
        throw new InvalidDataException("No verified float3 and half2 vertex fetch pair.");
    }
}
