using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>One serialized key. Null means absent. No class defaults, transforms or interpolation are assumed.</summary>
public sealed record MatineeCurveKey(int Index, int Offset, int End, string Sha256,
    float? InVal, float[]? OutVal, float[]? ArriveTangent, float[]? LeaveTangent,
    NativeName? InterpMode, string[] Uninterpreted);

/// <summary>All coordinates are in the package's own axes, units, and clock. Offsets address the expanded file.</summary>
public sealed record MatineeCurve(string Property, string StructType, int Offset, int End, string Sha256,
    NativeName? InterpMethod, MatineeCurveKey[]? Points, string[] Uninterpreted);

/// <summary>Read typed tagged Matinee vector and scalar curves. Consumers bind actors and select any defaults.</summary>
public static class MatineeCurveReader {
    public static MatineeCurve Read(PropertyPackage package, int exportId, PropertyTag property) {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(property);
        RequireVersion(package.Version);
        if(exportId<1||exportId>package.Table.Exports.Length||
           !package.Table.Exports[exportId-1].Kind.StartsWith("InterpTrack",StringComparison.Ordinal))
            throw new InvalidDataException("Expected an InterpTrack export.");
        var fields=TaggedPropertyValueReader.ReadTaggedStruct(package,exportId,property,TaggedStructInterpretation.ConfirmedTaggedProperties);
        return Decode(package.RawBytes,package.NameArray,package.Version,property,fields);
    }

    internal static void RequireVersion(PackageVersion version) {
        if (version is not ((490,9,false) or (536,43,false) or (576,21,false) or (727,75,false) or
            (740,26,false) or (801,30,false) or (887,41,false)))
            throw new InvalidDataException("Unverified Matinee variant: "+version);
    }

    static PropertyTag? Single(TaggedProperties fields,string key,string type) {
        var tags=fields.Items.Where(t=>t.Name.Text==key).ToArray();
        if(tags.Length==0)return null;
        if(tags.Length!=1||tags[0].Name.Number!=0||tags[0].ArrayIndex!=0||tags[0].Type.Text!=type)
            throw new InvalidDataException("Expected one "+type+" for "+key+" at "+fields.Start);
        return tags[0];
    }

    static NativeName? EnumValue(TaggedProperties fields,string key) {
        var t=Single(fields,key,"ByteProperty");
        if(t==null)return null;
        if(t.Value is not NativeName value||value.Number!=0)
            throw new InvalidDataException("Expected named enum for "+key+" at "+t.Offset);
        return value;
    }

    static float Finite(float value)=>float.IsFinite(value)?value:throw new InvalidDataException("Non-finite Matinee component.");
    static float? Scalar(TaggedProperties fields,string key) {
        var t=Single(fields,key,"FloatProperty");
        if(t==null)return null;
        if(t.Value is not float f)throw new InvalidDataException("Expected float for "+key);
        return Finite(f);
    }

    static float[]? Components(TaggedProperties fields,string key,bool vector) {
        if(!vector)return Scalar(fields,key) is float f?[f]:null;
        var t=Single(fields,key,"StructProperty");
        if(t==null)return null;
        if(t.StructType is not {Text:"Vector",Number:0} || t.RawValue.Length!=12)
            throw new InvalidDataException("Invalid vector "+key+" at "+t.Offset);
        var data=t.RawValue.Span;
        return [Finite(BinaryPrimitives.ReadSingleLittleEndian(data)),Finite(BinaryPrimitives.ReadSingleLittleEndian(data[4..])),
            Finite(BinaryPrimitives.ReadSingleLittleEndian(data[8..]))];
    }

    internal static MatineeCurve Decode(byte[] data,string[] names,PackageVersion version,PropertyTag property,TaggedProperties fields) {
        RequireVersion(version);
        if(property.Type.Text!="StructProperty"||property.StructType is not { Number:0,Text:"InterpCurveVector" or "InterpCurveFloat" } ||
            property.ArrayIndex!=0||property.Name.Number!=0||fields.Start!=property.ValueOffset||
            fields.End-fields.Start!=property.RawValue.Length||fields.NativeTail.Length!=0)
            throw new InvalidDataException("Expected an exact scalar or vector curve payload.");
        bool vector=property.StructType.Text=="InterpCurveVector";
        var points=Single(fields,"Points","ArrayProperty");
        MatineeCurveKey[]? keys=null;
        if(points!=null){
            var rows=TaggedStructRows.Read(data,names,version,points);
            keys=new MatineeCurveKey[rows.Length];
            for(int i=0;i<rows.Length;i++){
                var row=rows[i];
                keys[i]=new(i,row.Start,row.End,PackageTable.Hash(data.AsSpan(row.Start,row.End-row.Start)),
                    Scalar(row,"InVal"),Components(row,"OutVal",vector),Components(row,"ArriveTangent",vector),
                    Components(row,"LeaveTangent",vector),EnumValue(row,"InterpMode"),
                    row.Items.Where(t=>t.Name.Text is not ("InVal" or "OutVal" or "ArriveTangent" or "LeaveTangent" or "InterpMode"))
                        .Select(t=>t.Name.Text).ToArray());
            }
        }
        return new(property.Name.Text,property.StructType.Text,fields.Start,fields.End,PackageTable.Hash(property.RawValue.Span),
            EnumValue(fields,"InterpMethod"),keys,fields.Items.Where(t=>t.Name.Text is not ("Points" or "InterpMethod")).Select(t=>t.Name.Text).ToArray());
    }
}
