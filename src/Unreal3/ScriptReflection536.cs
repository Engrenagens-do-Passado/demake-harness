using System.Buffers.Binary;

namespace helengine.demake.unreal3;

public sealed record ReflectedStateFunction(NativeName Name, NativeObjectReference Function);
/// <summary>Exact, caller-confirmed operator declaration identity. No alias is inferred from spelling or plausibility.</summary>
public sealed record ConfirmedOperatorIdentity(NativeName ExportName, NativeName FriendlyName, ushort NativeIndex);
public sealed record ReflectedScript536(int ExportId, string Kind, int Super, int NextField, int ScriptText, int Children,
    int CppText, int Line, int TextPosition, int ScriptOffset, int DeclaredScriptBytes, ReadOnlyMemory<byte> Script,
    int FooterOffset, ushort? NativeIndex, byte? OperatorPrecedence, uint Flags, ushort? ReplicationOffset,
    NativeName? FriendlyName, ulong? ProbeMask, ulong? IgnoreMask, ushort? LabelTableOffset, ReflectedStateFunction[]? FunctionMap) {
    public bool? NativeFlag => Kind == "Function" ? (Flags & 0x400) != 0 : null;
}

/// <summary>Strict observed 536/43 and 576/21 reflection layout with debug fields and friendly names retained. Other layouts fail.</summary>
public static class ScriptReflection536Reader {
    public static ReflectedScript536 Read(PropertyPackage package, int exportId) => Read(package, exportId, null);
    public static ReflectedScript536 Read(PropertyPackage package, int exportId, ConfirmedOperatorIdentity? confirmedOperator) {
        if (package.Version is not ((536,43,false) or (576,21,false))) throw new InvalidDataException("Unverified script reflection variant " + package.Version);
        if (exportId <= 0 || exportId > package.Table.Exports.Length) throw new InvalidDataException("Reflection export out of range.");
        var e = package.Table.Exports[exportId - 1];
        if (e.Kind is not ("Function" or "State")) throw new InvalidDataException("Expected Function or State export.");
        var tags = package.ReadTagged(exportId, 4);
        if (tags.Items.Length != 0 || tags.End != e.Offset + 12) throw new InvalidDataException("Unverified reflection UObject prefix.");
        var result = ReadPayload(package.ExportBytes(exportId), package.Names.ToArray(), exportId, e.Kind, e.Super,
            package.ExportName(exportId), package.Table.Imports.Length, package.Table.Exports.Length, confirmedOperator);
        if (result.Children > 0 && package.Table.Exports[result.Children-1].Parent != exportId)
            throw new InvalidDataException("Reflection child does not belong to this export.");
        return result with { ScriptOffset = e.Offset + result.ScriptOffset, FooterOffset = e.Offset + result.FooterOffset };
    }

    internal static ReflectedScript536 ReadPayload(ReadOnlyMemory<byte> data, string[] names, int id, string kind,
        int expectedSuper, NativeName expectedName, int imports, int exports, ConfirmedOperatorIdentity? confirmedOperator = null) {
        if (confirmedOperator != null && kind != "Function") throw new InvalidDataException("Operator confirmation requires Function.");
        int pos = 12;
        void Need(int n) { if (n < 0 || pos > data.Length-n) throw new InvalidDataException("Truncated reflection field at " + pos); }
        int Word() { Need(4); int n = BinaryPrimitives.ReadInt32LittleEndian(data.Span[pos..]); pos += 4; return n; }
        ushort Short() { Need(2); ushort n = BinaryPrimitives.ReadUInt16LittleEndian(data.Span[pos..]); pos += 2; return n; }
        ulong Long() { Need(8); ulong n = BinaryPrimitives.ReadUInt64LittleEndian(data.Span[pos..]); pos += 8; return n; }
        int Ref() { int n = Word(); if (n < -imports || n > exports) throw new InvalidDataException("Reflection object reference out of range."); return n; }
        NativeName Name() { Need(8); var bytes = data.Slice(pos,8).ToArray(); pos += 8;
            return new(BinaryPrimitives.ReadInt32LittleEndian(bytes), BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)), LeTables.ReadName(names,bytes,0)); }
        int super=Ref(), next=Ref(), text=Ref(), children=Ref(), cpp=Ref(), line=Word(), textPos=Word(), size=Word();
        if (super != expectedSuper || line < 0 || textPos < 0 || size < 0) throw new InvalidDataException("Unverified reflection header fields.");
        Need(size); int start = pos; var script = data.Slice(pos,size); pos += size; int footer = pos;
        ushort? native=null, replication=null, label=null; byte? precedence=null; NativeName? friendly=null;
        ulong? probe=null, ignore=null; uint flags; ReflectedStateFunction[]? map=null;
        if (kind == "Function") {
            if (size > 0 && script.Span[^1] != 0x53) throw new InvalidDataException("Script extent does not end with the observed EndOfScript token.");
            native=Short(); Need(1); precedence=data.Span[pos++]; flags=unchecked((uint)Word());
            if ((flags & 0x40) != 0) replication=Short();
            friendly=Name();
            if (confirmedOperator == null) {
                if (friendly != expectedName) throw new InvalidDataException("Function footer FriendlyName differs from its export FName.");
            } else if ((flags & 0x1400) != 0x1400 || native == 0 ||
                confirmedOperator.ExportName != expectedName || confirmedOperator.FriendlyName != friendly ||
                confirmedOperator.NativeIndex != native || friendly == expectedName) {
                throw new InvalidDataException("Confirmed operator identity does not match native/operator flags, export FName, footer FName and positive native index.");
            }
        } else if (kind == "State") {
            probe=Long(); ignore=Long(); label=Short(); flags=unchecked((uint)Word());
            int count=Word(); if(count<0 || count>(data.Length-pos)/12) throw new InvalidDataException("Invalid state function map count.");
            map=new ReflectedStateFunction[count]; for(int i=0;i<count;i++)map[i]=new(Name(),new(Ref()));
            if (label != 0xffff && label > size) throw new InvalidDataException("State label table outside script.");
        } else throw new InvalidDataException("Unsupported reflection kind.");
        if(pos!=data.Length)throw new InvalidDataException("Unconsumed reflection bytes: "+(data.Length-pos));
        return new(id,kind,super,next,text,children,cpp,line,textPos,start,size,script,footer,native,precedence,flags,replication,friendly,probe,ignore,label,map);
    }
}
