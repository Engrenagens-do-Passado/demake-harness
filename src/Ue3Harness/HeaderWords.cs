using System.Buffers.Binary;
using Unreal3;
namespace Unreal3.Harness;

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
        if(o.Get("--expandir") is string mode) {
            if(mode!="auto")throw new InvalidDataException("Use --expandir auto para selecionar o leitor pelo cabeçalho.");
            var inner=Inspect.Package(o,files[0],PackageFiles.Read(Path.Combine(root,files[0])));
            data=PackageLayouts.Default.Require(inner).Expand(inner);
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
