namespace helengine.demake.unreal3;

/// <summary>Verified package plus its serialized names. Does not infer class-specific property prefixes.</summary>
public sealed class PropertyPackage {
    internal readonly byte[] RawBytes;
    internal readonly string[] NameArray;
    readonly int[] NameOffsets;
    public PackageTable Table {get;}
    public PackageVersion Version {get;}
    public IReadOnlyList<string> Names {get;}
    public ReadOnlyMemory<byte> ExpandedData=>RawBytes;
    public PropertyPackage(string file,byte[] package) {
        Version=PackageVersion.Read(package);
        _=TaggedPropertyReader.Later(Version);
        var record=Version switch {
            (490,9 or 10,false) or (536,43,false)=>ExportLayout.ComponentMap,
            (576,21,false) or (740,26,false) or (801,30,false) or (887,41,false)=>ExportLayout.Standard,
            (727,75,false)=>ExportLayout.OptionalSuffix,
            _=>throw new InvalidDataException("Unsupported property package variant "+Version)
        };
        var layout=PackageLayouts.Default.Require(package);var header=layout.ReadHeader(package);
        RawBytes=layout.Expand(package);Table=LeTables.Read(file,PackageTable.Hash(package),RawBytes,header,record,out NameArray,out NameOffsets);
        Names=Array.AsReadOnly(NameArray);
    }
    PackageTable.Export Export(int id)=>id>0&&id<=Table.Exports.Length?Table.Exports[id-1]:throw new InvalidDataException("Export ID out of range.");
    public ReadOnlyMemory<byte> ExportBytes(int id){var e=Export(id);return RawBytes.AsMemory(e.Offset,e.Bytes);}
    /// <summary>Original FName pair and rendered text. Names[result.Index] is the exact base string.</summary>
    public NativeName ExportName(int id) {
        var row=Export(id);
        return LeTables.SerializedName(RawBytes,NameOffsets[id-1],row.Name);
    }
    /// <summary>startOffset is export-relative and mandatory. Result offsets are absolute in ExpandedData.</summary>
    public TaggedProperties ReadTagged(int id,int startOffset) {
        var e=Export(id);if(startOffset<0||startOffset>e.Bytes)throw new InvalidDataException("Property start outside export.");
        var result=TaggedPropertyReader.Read(RawBytes,NameArray,Version,e.Offset+startOffset,e.Offset+e.Bytes);
        foreach(var tag in result.Items)if(tag.Value is NativeObjectReference reference && (reference.Index < -Table.Imports.Length||reference.Index>Table.Exports.Length))
            throw new InvalidDataException("Object property reference out of range: "+reference.Index);
        return result;
    }
}
