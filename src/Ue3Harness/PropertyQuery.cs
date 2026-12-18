using System.Globalization;
using helengine.demake.unreal3;

namespace helengine.demake.unreal3.Harness;

internal static class PropertyQuery {
    static int Number(Options options,string key,int minimum) {
        if(!int.TryParse(options.Need(key),NumberStyles.None,CultureInfo.InvariantCulture,out int value)||value<minimum)
            throw new ArgumentException("Parâmetro inválido "+key);return value;
    }
    static object Scalar(PropertyTag tag) => tag.Value is float value&&!float.IsFinite(value)?
        new {text=value.ToString("R",CultureInfo.InvariantCulture),bits=Convert.ToHexString(tag.RawValue.Span)}:tag.Value;
    internal static int Run(Options options) {
        string root=Path.GetFullPath(options.Need("--raiz")),mask=options.Need("--arquivo");
        int id=Number(options,"--id",1),start=Number(options,"--inicio",0);
        int preview=32;if(options.Get("--bytes")!=null)preview=Number(options,"--bytes",0);
        if(preview>4096)throw new ArgumentException("--bytes deve estar entre 0 e 4096.");
        var files=PackageFiles.List(root,mask);if(files is not [var file])throw new ArgumentException("Selecione exatamente um pacote.");
        byte[] source=PackageFiles.Read(Path.Combine(root,file));var inner=Inspect.Package(options,file,source);
        var package=new PropertyPackage(file,inner);var fields=package.ReadTagged(id,start);var export=package.Table.Exports[id-1];
        using var result=new Results(options,"propriedades");
        result.Hit(new {package=file,sourceSha256=PackageTable.Hash(source),package.Table.ExpandedSha256,version=package.Version.ToString(),
            id,export.Kind,export.Name,serializedName=package.ExportName(id),baseName=package.Names[package.ExportName(id).Index],
            path=package.Table.ObjectPath(id),export.Sha256,export.Offset,export.Bytes,
            startOffset=start,endOffset=fields.End-export.Offset,fields.TerminatorOffset,
            nativeTail=new {offset=fields.End,bytes=fields.NativeTail.Length,sha256=PackageTable.Hash(fields.NativeTail.Span)},
            items=fields.Items.Select(tag=>new {tag.Name,tag.Type,tag.ArrayIndex,tag.DeclaredSize,tag.StructType,tag.EnumType,tag.Offset,tag.ValueOffset,
                tagBytes=tag.RawTag.Length,valueBytes=tag.RawValue.Length,tagSha256=PackageTable.Hash(tag.RawTag.Span),valueSha256=PackageTable.Hash(tag.RawValue.Span),
                value=Scalar(tag),referencePath=tag.Value is NativeObjectReference {Index:not 0} reference?package.Table.ObjectPath(reference.Index):null,
                valuePreviewHex=Convert.ToHexString(tag.RawValue.Span[..Math.Min(preview,tag.RawValue.Length)]),previewTruncated=tag.RawValue.Length>preview})},
            $"{file} #{id} {export.Kind} {export.Name} inicio={start} tags={fields.Items.Length} fim={fields.End-export.Offset} nativo={fields.NativeTail.Length}");
        return result.Complete(1,root);
    }
}
