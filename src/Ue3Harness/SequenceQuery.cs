using System.Globalization;
using System.Text;
namespace helengine.demake.unreal3.Harness;

/// <summary>Inspect explicit Kismet pin connections. No runtime sequence is inferred from row order.</summary>
internal static class SequenceQuery {
    static bool Standard(string kind) => kind=="Sequence" || kind.StartsWith("SeqAct_",StringComparison.Ordinal)
        || kind.StartsWith("SeqEvent_",StringComparison.Ordinal) || kind.StartsWith("SeqCond_",StringComparison.Ordinal);
    static object Field(PropertyTag tag) => new {name=tag.Name.Text,type=tag.Type.Text,tag.ArrayIndex,
        tag.Offset,tag.ValueOffset,tag.DeclaredSize,sha256=PackageTable.Hash(tag.RawValue.Span),
        scalar=tag.Value is int or bool or byte ? tag.Value : null};
    static string PathOf(PackageTable table,NativeObjectReference value) =>
        value is {Index:not 0}?table.ObjectPath(value.Index):null;
    internal static int Run(Options options) {
        string root=Path.GetFullPath(options.Need("--raiz"));
        string mask=options.Need("--arquivo");
        if(!int.TryParse(options.Need("--inicio"),NumberStyles.None,CultureInfo.InvariantCulture,out int start) || start<0)
            throw new ArgumentException("Informe --inicio com o deslocamento relativo à exportação.");
        int requested=0;
        if(options.Get("--id") is string id &&
            (!int.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out requested) || requested<=0))
            throw new ArgumentException("Identificador de exportação inválido.");
        var files=PackageFiles.List(root,mask);
        if(files is not [var file])throw new ArgumentException("Selecione exatamente um pacote.");
        var source=PackageFiles.Read(Path.Combine(root,file));
        string physical=PackageTable.Hash(source);
        var package=new PropertyPackage(file,Inspect.Package(options,file,source));
        if(requested>package.Table.Exports.Length)throw new ArgumentException("Identificador fora do pacote.");
        string kind=options.Get("--classe");
        using var hits=new Results(options,"sequencia");
        int examined=0;
        foreach(var row in package.Table.Exports) {
            if(requested!=0 && requested!=row.Id)continue;
            if(kind!=null ? !Options.Matches(kind,row.Kind) : requested==0 && !Standard(row.Kind))continue;
            examined++;
            try {
                var op=SequenceConnectionReader.Read(package,row.Id,start);
                var pins=op.OutputLinks;
                var wires=pins?.Sum(p=>p.Links?.Length??0);
                var outputs=pins?.Select(pin=>new {pin.Index,pin.LinkDesc,pin.LinkedOp,pin.InputLinkIdx,
                    target=PathOf(package.Table,pin.LinkedOp),fields=pin.Properties.Items.Select(Field).ToArray(),
                    links=pin.Links?.Select(link=>new{link.Index,link.LinkedOp,link.InputLinkIdx,
                        target=PathOf(package.Table,link.LinkedOp),fields=link.Properties.Items.Select(Field).ToArray()}).ToArray()}).ToArray();
                hits.Hit(new {package=file,sourceSha256=physical,package.Table.ExpandedSha256,version=package.Version.ToString(),
                    row.Id,row.Kind,row.Name,row.Sha256,row.Bytes,row.Offset,path=package.Table.ObjectPath(row.Id),
                    propertyStartOffset=start,fields=op.Properties.Items.Select(Field).ToArray(),outputLinks=outputs,
                    serializedLinkCount=wires},
                    $"{file} #{row.Id} {row.Kind} {row.Name} outputs={pins?.Length.ToString()??"-"} links={wires?.ToString()??"-"}");
            } catch(Exception ex) when(ex is InvalidDataException or OverflowException or DecoderFallbackException) {
                hits.Failed($"{file} #{row.Id} {row.Kind} {row.Name} {ex.Message}");
            }
        }
        return hits.Complete(examined,root);
    }
}
