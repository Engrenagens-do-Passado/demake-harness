using System.Buffers.Binary;
namespace helengine.demake.unreal3;

/// <summary>Bounded forward reader for the inspected 727 render subset; no fallback or offset guessing occurs after the anchor.</summary>
internal sealed class StaticMesh727Cursor {
    internal readonly ReadOnlyMemory<byte> Data;
    internal int Position;
    internal StaticMesh727Cursor(ReadOnlyMemory<byte> data, int start = 0) {
        Data = data;
        Position = start;
    }
    internal void Require(bool condition, string message) {
        if (!condition)
            throw new InvalidDataException("727 StaticMesh " + message + " at " + Position);
    }
    internal void Need(long count) {
        if (Position < 0 || count < 0 || count > Data.Length - Position)
            throw new InvalidDataException("727 StaticMesh boundary at " + Position);
    }
    internal int Integer() {
        Need(4);
        int value = BinaryPrimitives.ReadInt32LittleEndian(Data.Span[Position..]);
        Position += 4;
        return value;
    }
    internal ushort Short() {
        Need(2);
        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(Data.Span[Position..]);
        Position += 2;
        return value;
    }
    internal byte Byte() {
        Need(1);
        return Data.Span[Position++];
    }
    internal float Float() {
        float value = BitConverter.Int32BitsToSingle(Integer());
        Require(float.IsFinite(value), "nonfinite float");
        return value;
    }
    internal void Skip(long bytes) {
        Need(bytes);
        Position = checked(Position + (int)bytes);
    }
    internal int Count(int maximum, string name) {
        int count = Integer();
        Require(count >= 0 && count <= maximum, name + " count");
        return count;
    }
    internal int Bulk(int width, int expected) {
        Require(Integer() == width, "bulk width");
        Require(Integer() == expected, "bulk count");
        int start = Position;
        Skip((long)width * expected);
        return start;
    }
    internal void OpaqueString() {
        int count = Integer();
        Require(count != int.MinValue && Math.Abs((long)count) <= 4096, "section string extent");
        int bytes = checked(count < 0 ? -count * 2 : count);
        Need(bytes);
        if (bytes > 0)
            Require(count < 0 ? bytes >= 2 && Data.Span[Position + bytes - 1] == 0 && Data.Span[Position + bytes - 2] == 0 : Data.Span[Position + bytes - 1] == 0, "unterminated section string");
        Skip(bytes);
    }
}
