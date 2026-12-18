using System.Text.Json;

namespace helengine.demake.unreal3.Harness;

/// <summary>Summarize a check receipt without reading the package files a second time.</summary>
internal static class ReportSummary {
    internal static int Run(Options options) {
        using var stream=File.OpenRead(options.Need("--relatorio"));
        // The writer always places the operation first. Avoid building a DOM for full texture inventories.
        Span<byte> prefix=stackalloc byte[512];
        int n=stream.ReadAtLeast(prefix,prefix.Length,throwOnEndOfStream:false);
        var reader=new Utf8JsonReader(prefix[..n],n<prefix.Length,default);
        if (reader.Read() && reader.TokenType==JsonTokenType.StartObject && reader.Read() && reader.ValueTextEquals("query") &&
            reader.Read() && reader.TokenType==JsonTokenType.String && reader.ValueTextEquals("textura"))
            return TextureSummary.Run(stream);
        stream.Position=0;
        using var doc=JsonDocument.Parse(stream);
        var root=doc.RootElement;
        if (root.GetProperty("query").GetString()=="textura") return TextureSummary.Run(stream);
        if (root.GetProperty("query").GetString()!="conferir")
            throw new InvalidDataException("O resumo precisa de um relatório de conferir ou textura.");
        int examined=root.GetProperty("examined").GetInt32(), valid=root.GetProperty("count").GetInt32();
        int errors=root.GetProperty("errors").GetInt32();
        bool complete=root.GetProperty("complete").GetBoolean();
        var matches=root.GetProperty("matches");
        var diagnostics=root.GetProperty("diagnostics");
        if (valid!=matches.GetArrayLength() || errors!=diagnostics.GetArrayLength() ||
            (long)valid+errors!=examined || complete!=(errors==0))
            throw new InvalidDataException("Os totais do relatório de conferência são inconsistentes.");
        var files=new HashSet<string>(StringComparer.Ordinal);
        long imports=0, exports=0, bytes=0, expandedBytes=0;
        string largestPackage=null;
        long largestReadAndExpansion=0;
        foreach (var row in matches.EnumerateArray()) {
            var name=row.GetProperty("file").GetString();
            var header=row.GetProperty("header");
            int incoming=row.GetProperty("imports").GetInt32(), outgoing=row.GetProperty("exports").GetInt32();
            int size=row.GetProperty("bytes").GetInt32(), expanded=row.GetProperty("expandedBytes").GetInt32();
            if (string.IsNullOrWhiteSpace(name) || !files.Add(name) || incoming<0 || outgoing<0 || size<1 || expanded<1 ||
                header.GetProperty("imports").GetInt32()!=incoming || header.GetProperty("exports").GetInt32()!=outgoing)
                throw new InvalidDataException("O relatório contém um pacote duplicado ou inválido.");
            imports+=incoming;
            exports+=outgoing;
            bytes+=size;
            expandedBytes+=expanded;
            if (size+(long)expanded>largestReadAndExpansion) {
                largestReadAndExpansion=size+(long)expanded;
                largestPackage=name;
            }
        }
        int memoryFailures=0, unsupported=0;
        var otherExamples=new List<string>();
        foreach (var item in diagnostics.EnumerateArray()) {
            var message=item.GetString();
            if (string.IsNullOrWhiteSpace(message)) throw new InvalidDataException("Diagnóstico ausente.");
            if (message.Contains(" package-memory-limit:",StringComparison.Ordinal)) memoryFailures++;
            else if (message.Contains(" Unsupported Unreal package version",StringComparison.Ordinal)) unsupported++;
            else if (otherExamples.Count<5) otherExamples.Add(message);
        }
        Console.WriteLine(JsonSerializer.Serialize(new { examined,valid,errors,complete,bytes,expandedBytes,imports,exports,
            memoryFailures,unsupported,otherFailures=errors-memoryFailures-unsupported,otherExamples,
            largestPackage,largestReadAndExpansion }));
        return !complete ? 2 : valid==0 ? 3 : 0;
    }
}
