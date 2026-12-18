using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>Bounds-checked LZO1X block decoder. Back references are confined to the current block.</summary>
internal ref struct LzoBlock {
    readonly ReadOnlySpan<byte> Source;
    readonly Span<byte> Target;
    int Cursor;
    int Written;

    internal LzoBlock(ReadOnlySpan<byte> source, Span<byte> target) {
        Source = source;
        Target = target;
    }

    int Next() {
        if (Cursor >= Source.Length) throw new InvalidDataException("Short LZO instruction.");
        return Source[Cursor++];
    }

    int Pair() {
        if (Cursor > Source.Length - 2) throw new InvalidDataException("Short LZO reference.");
        int value = BinaryPrimitives.ReadUInt16LittleEndian(Source[Cursor..]);
        Cursor += 2;
        return value;
    }

    int Length(int value, int mask) {
        if (value > 0) return value;
        int next;
        while ((next = Next()) == 0) {
            if (mask > Target.Length - 255) throw new InvalidDataException("LZO run exceeds block.");
            mask += 255;
        }
        return mask + next;
    }

    void Literal(int bytes) {
        if (bytes > Target.Length - Written || bytes > Source.Length - Cursor)
            throw new InvalidDataException("Short or oversized LZO literal.");
        Source.Slice(Cursor,bytes).CopyTo(Target[Written..]);
        Cursor += bytes;
        Written += bytes;
    }

    void Copy(int distance, int length) {
        if (distance <= 0 || distance > Written || length > Target.Length - Written)
            throw new InvalidDataException("LZO copy outside block.");
        // Self-overlapping runs can be much longer than the initial dictionary entry.
        while (length > 0) {
            int count = Math.Min(distance,length);
            Target.Slice(Written-distance,count).CopyTo(Target[Written..]);
            Written += count;
            length -= count;
            distance += count;
        }
    }

    internal void Decode() {
        if (Source.Length < 3) throw new InvalidDataException("Missing LZO end marker.");
        int state = 0;
        if (Source[0] > 17) {
            int start = Next()-17;
            Literal(start);
            state = Math.Min(start,4);
        }
        while (true) {
            int tag = Next(), distance, count, tail;
            if (tag < 16) {
                if (state == 0) {
                    Literal(Length(tag,15)+3);
                    state = 4;
                    continue;
                }
                tail = tag & 3;
                distance = 1 + (tag >> 2) + (Next() << 2);
                count = 2;
                if (state == 4) {
                    distance += 2048;
                    count++;
                }
            } else if (tag >= 64) {
                distance = 1 + ((tag >> 2) & 7) + (Next() << 3);
                count = (tag >> 5) + 1;
                tail = tag & 3;
            } else {
                int mask = tag >= 32 ? 31 : 7;
                count = Length(tag & mask,mask) + 2;
                int pair = Pair();
                tail = pair & 3;
                distance = pair >> 2;
                if (tag < 32) {
                    distance += (tag & 8) << 11;
                    if (distance == 0) {
                        if (count != 3 || tail != 0 || Written != Target.Length || Cursor != Source.Length)
                            throw new InvalidDataException("Invalid LZO end marker, size or trailing data.");
                        return;
                    }
                    distance += 16384;
                } else distance++;
            }
            Copy(distance,count);
            Literal(tail);
            state = tail;
        }
    }
}
