using System.Buffers.Binary;
using System.Globalization;
using helengine.demake.unreal3;
namespace helengine.demake.unreal3.Harness;

// Bounded structural diagnostics only, never object payload decoding.
internal static class HeaderWords {
    internal static object[] Rows(byte[] bytes,int start,int count) {
        if(start<0 || count<4 || count>4096 || count%4!=0 || start>bytes.Length-count)throw new InvalidDataException("Invalid bounded word range.");
        return Enumerable.Range(0,count/4).Select(i=> {
            int at=start+i*4;var span=bytes.AsSpan(at,4);
            return (object)new {offset=at,word=BinaryPrimitives.ReadInt32LittleEndian(span),hex=Convert.ToHexString(span)};
        }).ToArray();
    }
    internal static int Run(Options o) {
        var root=Path.GetFullPath(o.Need("--raiz"));
        var files=PackageFiles.List(root,o.Need("--arquivo"));
        if(files.Length!=1)throw new InvalidDataException("Choose exactly one package.");
        var start=int.Parse(o.Get("--inicio","0"));var count=int.Parse(o.Get("--bytes","128"));
        if(start<0 || start>1048576 || count<4 || count>4096 || count%4!=0)throw new InvalidDataException("Invalid diagnostic bounds.");
        byte[] data;
        var requested=o.Get("--id");
        if(requested!=null && o.Get("--expandir")!="auto")throw new InvalidDataException("Informe --expandir auto com --id.");
        if(o.Get("--expandir") is string mode) {
            if(mode!="auto")throw new InvalidDataException("Use --expandir auto para selecionar o leitor pelo cabeçalho.");
            var source=PackageFiles.Read(Path.Combine(root,files[0]));
            var inner=Inspect.Package(o,files[0],source);
            var layout=PackageLayouts.Default.Require(inner);
            data=layout.Expand(inner);
            if(requested!=null) {
                var table=layout.Read(files[0],PackageTable.Hash(source),data);
                if(!int.TryParse(requested,NumberStyles.None,CultureInfo.InvariantCulture,out int id) ||
                    id<=0 || id>table.Exports.Length)throw new InvalidDataException("Invalid export id.");
                var row=table.Exports[id-1];
                if(start>row.Bytes-4)throw new InvalidDataException("Export too short for word range.");
                if(o.Get("--bytes")==null)count=Math.Min(count,(row.Bytes-start)/4*4);
                if(count>row.Bytes-start)throw new InvalidDataException("Word range exceeds this export.");
                var words=Rows(data,checked(row.Offset+start),count);
                var info=new {package=files[0],packageSha256=table.Sha256,row.Id,row.Kind,row.Name,
                    path=table.ObjectPath(id),outer=row.Parent,row.Archetype,flags=row.Flags.ToString("x16"),
                    row.Offset,row.Bytes,exportSha256=row.Sha256,start,count,words};
                using var bodyHits=new Results(o,"palavras");
                bodyHits.Hit(info,$"{row.Kind} {info.path} "+System.Text.Json.JsonSerializer.Serialize(info));
                return bodyHits.Complete(1,files[0]);
            }
        } else {
            if(o.Get("--lzo")!=null || o.Get("--lzma")!=null)
                throw new InvalidDataException("Use --expandir auto para abrir a camada externa.");
            using var stream=File.OpenRead(Path.Combine(root,files[0]));
            data=new byte[Math.Min(stream.Length,start+count)];stream.ReadExactly(data);
        }
        using var hits=new Results(o,"palavras");
        foreach(var row in Rows(data,start,count))hits.Hit(row,System.Text.Json.JsonSerializer.Serialize(row));
        return hits.Complete(1,files[0]);
    }
}
