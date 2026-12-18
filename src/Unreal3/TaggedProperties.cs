using System.Buffers.Binary;

namespace helengine.demake.unreal3;

public sealed record NativeName(int Index,int Number,string Text);
public sealed record NativeObjectReference(int Index);

/// <summary>Offsets address the supplied logical expanded buffer. Raw spans retain header and value bytes without copying.</summary>
public sealed record PropertyTag(NativeName Name,NativeName Type,int ArrayIndex,int DeclaredSize,
    NativeName? StructType,NativeName? EnumType,int Offset,int ValueOffset,ReadOnlyMemory<byte> RawTag,
    ReadOnlyMemory<byte> RawValue,object? Value);

/// <summary>End includes the None FName. NativeTail is not interpreted or copied.</summary>
public sealed record TaggedProperties(int Start,int End,int TerminatorOffset,PropertyTag[] Items,ReadOnlyMemory<byte> NativeTail);

public static class TaggedPropertyReader {
    internal static bool Later(PackageVersion version) => version switch {
        (490,9 or 10,false) or (536,43,false) or (576,21,false) => false,
        (727,75,false) or (740,26,false) or (801,30,false) or (887,41,false) => true,
        _ => throw new InvalidDataException("Unsupported tagged property encoding "+version)
    };

    /// <summary>Read at an explicit byte offset and exclusive boundary. Struct and array payloads remain opaque.</summary>
    public static TaggedProperties Read(byte[] data,string[] names,PackageVersion version,int start,int end) {
        bool later=Later(version);
        if(start<0||end<start||end>data.Length)throw new InvalidDataException("Invalid property interval.");
        int pos=start;var result=new List<PropertyTag>();
        void Need(int bytes) {if(bytes<0||bytes>end-pos)throw new InvalidDataException("Tagged property truncated at "+pos);}
        int Word(){Need(4);int value=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos));pos+=4;return value;}
        NativeName Name(){Need(8);int at=pos;pos+=8;return new(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at)),BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at+4)),LeTables.ReadName(names,data,at));}
        while(true) {
            int tagStart=pos;var name=Name();
            if(name.Text=="None")return new(start,pos,tagStart,result.ToArray(),data.AsMemory(pos,end-pos));
            var type=Name();int size=Word(),index=Word();
            if(size<0||index<0)throw new InvalidDataException("Negative property size or array index.");
            var structure=type.Text=="StructProperty"?Name():null;
            var enumeration=later&&type.Text=="ByteProperty"?Name():null;
            int valueOffset=pos,bytes=size;object? value=null;
            if(type.Text=="BoolProperty") {
                if(size!=0)throw new InvalidDataException("Boolean property declares payload bytes.");
                bytes=later?1:4;Need(bytes);int bit=later?data[pos]:BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos));
                if(bit is not (0 or 1))throw new InvalidDataException("Invalid boolean property.");value=bit!=0;
            } else {
                Need(bytes);
                switch(type.Text) {
                    case "IntProperty":
                        if(size!=4)throw new InvalidDataException("Invalid integer property size.");value=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos));break;
                    case "FloatProperty":
                        if(size!=4)throw new InvalidDataException("Invalid float property size.");value=BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos)));break;
                    case "ObjectProperty" or "ClassProperty":
                        if(size!=4)throw new InvalidDataException("Invalid object property size.");value=new NativeObjectReference(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos)));break;
                    case "NameProperty":
                        if(size!=8)throw new InvalidDataException("Invalid name property size.");value=new NativeName(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos)),BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos+4)),LeTables.ReadName(names,data,pos));break;
                    case "ByteProperty" when size==8:
                        value=new NativeName(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos)),BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos+4)),LeTables.ReadName(names,data,pos));break;
                    case "ByteProperty" when size==1:value=data[pos];break;
                }
            }
            pos+=bytes;
            result.Add(new(name,type,index,size,structure,enumeration,tagStart,valueOffset,data.AsMemory(tagStart,pos-tagStart),data.AsMemory(valueOffset,bytes),value));
        }
    }
}
