using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>Checks every advance in the verified576 static-mesh native block without seeking heuristically.</summary>
internal sealed class StaticMesh576Cursor {
    /// <summary>Original bounded native data remains owned by the package.</summary>
    internal readonly ReadOnlyMemory<byte> Data;
    /// <summary>Next unread offset relative to the native block.</summary>
    internal int Position;
    /// <summary>Creates a forward-only cursor over one complete native tail.</summary>
    internal StaticMesh576Cursor(ReadOnlyMemory<byte> data) { Data=data; }
    /// <summary>Rejects negative, overflowing or truncated byte extents before access or allocation.</summary>
    internal void Need(long bytes) { if(bytes<0||Position<0||bytes>Data.Length-Position)throw new InvalidDataException("576 StaticMesh boundary at "+Position); }
    /// <summary>Reads an exact little-endian serialized integer.</summary>
    internal int Integer() { Need(4);int n=BinaryPrimitives.ReadInt32LittleEndian(Data.Span[Position..]);Position+=4;return n; }
    /// <summary>Retains an opaque field in the original buffer while checking its entire extent.</summary>
    internal void Skip(long bytes) { Need(bytes);Position=checked(Position+(int)bytes); }
    /// <summary>Reports the source boundary where a verified-profile invariant stopped matching.</summary>
    internal void Require(bool valid,string reason) { if(!valid)throw new InvalidDataException("576 StaticMesh "+reason+" at "+Position); }
    /// <summary>Reads a count with an explicit supported resource bound.</summary>
    internal int Count(int maximum,string name) { int n=Integer();Require(n>=0&&n<=maximum,name+" count");return n; }
    /// <summary>Validates both BulkSerialize header words and advances over the complete declared array.</summary>
    internal int Bulk(int width,int expected) { Require(Integer()==width,"bulk element width");Require(Integer()==expected,"bulk count");int start=Position;Skip((long)width*expected);return start; }
}
