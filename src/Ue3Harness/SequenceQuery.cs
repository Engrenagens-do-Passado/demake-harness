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
    internal static string InputStatus(SequenceLink wire, Func<int, int?> readCount, out int? count, out string error) {
        count = null; error = null;
        if (wire.LinkedOp == null) return "missing-reference";
        if (wire.InputLinkIdx == null) return "missing-index";
        if (wire.InputLinkIdx < 0) return "invalid-negative-index";
        if (wire.LinkedOp.Index == 0) return "null-reference";
        if (wire.LinkedOp.Index < 0) return "import-unresolved";
        try {
            count = readCount(wire.LinkedOp.Index);
            return count == null ? "missing-inputlinks-defaults-unobserved" : wire.InputLinkIdx < count ? "in-range-serialized-array" : "out-of-range-serialized-array";
        } catch (Exception ex) when(ex is InvalidDataException or OverflowException or DecoderFallbackException) { error = ex.Message; return "target-read-failed"; }
    }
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
        int examined=0,inputs=0,variables=0,refs=0,connections=0,verified=0,invalid=0;
        var inputCount=new Dictionary<int,int?>();
        int? ReadCount(int targetId) {
            if(!inputCount.TryGetValue(targetId,out var count))
                inputCount.Add(targetId,count=SequenceConnectionReader.Read(package,targetId,start).InputLinks?.Length);
            return count;
        }
        object DescribeWire(SequenceLink wire,int owner,int pin) {
            string status=InputStatus(wire,ReadCount,out int? targetInputCount,out string error);
            connections++;
            if(status=="in-range-serialized-array")verified++;
            if(status is "out-of-range-serialized-array" or "invalid-negative-index" or "target-read-failed"){
                invalid++;
                hits.Failed($"{file} #{owner} output={pin} link={wire.Index} {status} {error}");
            }
            return new{wire.Index,wire.LinkedOp,wire.InputLinkIdx,target=PathOf(package.Table,wire.LinkedOp),
                targetInputCount,status,error,fields=wire.Properties.Items.Select(Field).ToArray()};
        }
        foreach(var row in package.Table.Exports) {
            if(requested!=0 && requested!=row.Id)continue;
            if(kind!=null ? !Options.Matches(kind,row.Kind) : requested==0 && !Standard(row.Kind))continue;
            examined++;
            try {
                var op=SequenceConnectionReader.Read(package,row.Id,start);
                inputCount[row.Id]=op.InputLinks?.Length;
                inputs+=op.InputLinks?.Length??0;
                variables+=op.VariableLinks?.Length??0;
                refs+=op.VariableLinks?.Sum(p=>p.LinkedVariables?.Length??0)??0;
                var inputLinks=op.InputLinks?.Select(pin=>new {pin.Index,pin.LinkDesc,pin.LinkedOp,
                    target=PathOf(package.Table,pin.LinkedOp),fields=pin.Properties.Items.Select(Field).ToArray()}).ToArray();
                var variableLinks=op.VariableLinks?.Select(pin=>new {pin.Index,pin.LinkDesc,pin.ExpectedType,
                    expectedTypePath=PathOf(package.Table,pin.ExpectedType),fields=pin.Properties.Items.Select(Field).ToArray(),
                    linkedVariables=pin.LinkedVariables?.Select(v=>new{v.Index,v.Reference,v.Offset,
                        target=PathOf(package.Table,v.Reference)}).ToArray()}).ToArray();
                var pins=op.OutputLinks;
                var wires=pins?.Sum(p=>p.Links?.Length??0);
                var outputs=pins?.Select(pin=>new {pin.Index,pin.LinkDesc,pin.LinkedOp,pin.InputLinkIdx,
                    target=PathOf(package.Table,pin.LinkedOp),fields=pin.Properties.Items.Select(Field).ToArray(),
                    links=pin.Links?.Select(link=>DescribeWire(link,row.Id,pin.Index)).ToArray()}).ToArray();
                hits.Hit(new {package=file,sourceSha256=physical,package.Table.ExpandedSha256,version=package.Version.ToString(),
                    row.Id,row.Kind,row.Name,row.Sha256,row.Bytes,row.Offset,path=package.Table.ObjectPath(row.Id),
                    propertyStartOffset=start,fields=op.Properties.Items.Select(Field).ToArray(),inputLinks,variableLinks,outputLinks=outputs,
                    serializedLinkCount=wires},
                    $"{file} #{row.Id} {row.Kind} {row.Name} outputs={pins?.Length.ToString()??"-"} links={wires?.ToString()??"-"}");
            } catch(Exception ex) when(ex is InvalidDataException or OverflowException or DecoderFallbackException) {
                hits.Failed($"{file} #{row.Id} {row.Kind} {row.Name} {ex.Message}");
            }
        }
        Console.WriteLine($"SEQUENCE_IO inputs={inputs} variablePins={variables} variableRefs={refs} wires={connections} inRange={verified} unresolved={connections-verified-invalid} invalid={invalid}");
        return hits.Complete(examined,root);
    }
}
