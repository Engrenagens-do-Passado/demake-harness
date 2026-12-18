using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>Optional finite-size LZMA-alone envelope. The caller selects it explicitly, outside the package layout.</summary>
public sealed class LzmaEnvelope {
    readonly byte[] Source;
    readonly byte[] Output;
    readonly int ContextBits, LiteralMask, PositionMask;
    readonly uint DictionarySize;
    readonly ushort[] Literals;
    readonly ushort[] Decisions = Probabilities(12 * 16);
    readonly ushort[] ShortRepeat = Probabilities(12 * 16);
    readonly ushort[] Repeats = Probabilities(12 * 4);
    readonly ushort[] Lengths = Probabilities(2 * 514);
    readonly ushort[] Slots = Probabilities(4 * 64);
    readonly ushort[] Distances = Probabilities(114);
    readonly ushort[] Alignment = Probabilities(16);
    readonly uint[] History = new uint[4];
    uint Range = uint.MaxValue;
    uint Code;
    int Cursor = 13, Written, State;

    static ushort[] Probabilities(int count) {
        var values = new ushort[count];
        Array.Fill(values,(ushort)1024);
        return values;
    }

    LzmaEnvelope(byte[] source) {
        Source = source;
        if (source.Length < 18 || source[0] >= 225) throw new InvalidDataException("Bad LZMA-alone properties.");
        int props = source[0], lc = props % 9, lp = props / 9 % 5, pb = props / 45;
        ContextBits = lc;
        LiteralMask = (1 << lp) - 1;
        PositionMask = (1 << pb) - 1;
        DictionarySize = Math.Max(4096u,BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(1)));
        ulong size = BinaryPrimitives.ReadUInt64LittleEndian(source.AsSpan(5));
        if (size < 8 || size > 256UL << 20) throw new InvalidDataException("A bounded LZMA-alone output length is required.");
        if (Next() != 0) throw new InvalidDataException("Invalid LZMA range prefix.");
        for (int i=0;i<4;i++) Code = (Code << 8) | Next();
        if (Code == Range) throw new InvalidDataException("Invalid initial LZMA code.");
        Literals = Probabilities(0x300 << (lc + lp));
        Output = new byte[(int)size];
    }

    /// <summary>Reject unbounded output, truncated streams, foreign trailers and out-of-window copies.</summary>
    public static byte[] Decode(byte[] source) => new LzmaEnvelope(source).Read();

    uint Next() {
        if (Cursor == Source.Length) throw new InvalidDataException("Truncated LZMA stream.");
        return Source[Cursor++];
    }

    void Normalize() {
        if (Range < (1u << 24)) {
            Range <<= 8;
            Code = (Code << 8) | Next();
        }
    }

    int Bit(ushort[] probabilities, int index) {
        uint p = probabilities[index], split = (Range >> 11) * p;
        int result;
        if (Code < split) {
            Range = split;
            probabilities[index] = (ushort)(p + ((2048 - p) >> 5));
            result = 0;
        } else {
            Range -= split;
            Code -= split;
            probabilities[index] = (ushort)(p - (p >> 5));
            result = 1;
        }
        Normalize();
        return result;
    }

    int Tree(ushort[] model, int start, int bits, bool reverse = false) {
        int node = 1, value = 0;
        for (int i=0;i<bits;i++) {
            int bit = Bit(model,start+node);
            node = 2*node + bit;
            value |= bit << i;
        }
        return reverse ? value : node - (1 << bits);
    }

    int Length(int start, int position) {
        if (Bit(Lengths,start) == 0) return 2 + Tree(Lengths,start + 2 + 8*position,3);
        if (Bit(Lengths,start + 1) == 0) return 10 + Tree(Lengths,start + 130 + 8*position,3);
        return 18 + Tree(Lengths,start + 258,8);
    }

    uint Distance(int length) {
        int slot = Tree(Slots,Math.Min(length-2,3)*64,6);
        if (slot < 4) return (uint)slot;
        int bits = (slot >> 1) - 1;
        uint distance = (uint)(2 | (slot & 1)) << bits;
        if (slot < 14) return distance + (uint)Tree(Distances,(int)distance - slot - 1,bits,true);
        uint direct = 0;
        for (int i=4;i<bits;i++) {
            Range >>= 1;
            direct <<= 1;
            if (Code >= Range) {
                Code -= Range;
                direct++;
            }
            Normalize();
        }
        return distance + (direct << 4) + (uint)Tree(Alignment,0,4,true);
    }

    int Prior() {
        if (History[0] >= Written || History[0] >= DictionarySize)
            throw new InvalidDataException("Invalid LZMA history distance.");
        return Written - (int)History[0] - 1;
    }

    void Literal() {
        if (Written >= Output.Length) throw new InvalidDataException("Oversized LZMA literal.");
        int previous = Written == 0 ? 0 : Output[Written-1];
        int start = (((Written & LiteralMask) << ContextBits) + (previous >> (8-ContextBits))) * 0x300;
        int node = 1;
        if (State >= 7) {
            int reference = Output[Prior()];
            while (node < 256) {
                int expected = (reference >> 7) & 1;
                reference <<= 1;
                int bit = Bit(Literals,start + (1+expected)*256 + node);
                node = node*2 + bit;
                if (bit != expected) break;
            }
        }
        while (node < 256) node = node*2 + Bit(Literals,start + node);
        Output[Written++] = (byte)node;
        State = State < 4 ? 0 : State < 10 ? State-3 : State-6;
    }

    byte[] Read() {
        while (Written < Output.Length || Cursor < Source.Length) {
            int position = Written & PositionMask, choice = 16*State + position;
            if (Bit(Decisions,choice) == 0) {
                Literal();
                continue;
            }
            int length;
            if (Bit(Repeats,State) == 0) {
                length = Length(0,position);
                uint distance = Distance(length);
                if (distance == uint.MaxValue) {
                    if (length != 2) throw new InvalidDataException("Invalid LZMA end marker.");
                    break;
                }
                Array.Copy(History,0,History,1,3);
                History[0] = distance;
                State = State < 7 ? 7 : 10;
            } else {
                int prior = Bit(Repeats,State+12) == 0 ? 0 : Bit(Repeats,State+24) == 0 ? 1 : 2 + Bit(Repeats,State+36);
                if (prior == 0 && Bit(ShortRepeat,choice) == 0) {
                    length = 1;
                    State = State < 7 ? 9 : 11;
                } else {
                    uint distance = History[prior];
                    Array.Copy(History,0,History,1,prior);
                    History[0] = distance;
                    length = Length(514,position);
                    State = State < 7 ? 8 : 11;
                }
            }
            if (length > Output.Length - Written) throw new InvalidDataException("LZMA run exceeds declared length.");
            int source = Prior();
            for (int i=0;i<length;i++) Output[Written++] = Output[source++];
        }
        if (Written != Output.Length || Cursor != Source.Length || Code != 0)
            throw new InvalidDataException("Incomplete LZMA stream or trailing bytes.");
        return Output;
    }
}
