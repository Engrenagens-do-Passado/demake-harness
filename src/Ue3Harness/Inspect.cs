using helengine.demake.unreal3;

namespace helengine.demake.unreal3.Harness;

/// <summary>Version inventory and byte-level verification, kept independent of any game's asset conventions.</summary>
public static class Inspect {
    static bool Lzma(Options options, string file) =>
        options.Get("--lzma") is string mask && Options.Matches(mask,file);

    static bool ProbeLzo(Options options,string file) =>
        options.Get("--lzo") is string mask && Options.Matches(mask,file);

    /// <summary>Only unwrap explicit, disjoint file selections. Keep the original bytes for the source hash.</summary>
    public static byte[] Package(Options options,string file,byte[] bytes) {
        if (Lzma(options,file)) {
            if (ProbeLzo(options,file)) throw new InvalidDataException("Ambiguous outer codec for "+file);
            return LzmaEnvelope.Decode(bytes);
        }
        return ProbeLzo(options,file) && PackageChunks.HasBlockPrefix(bytes)?PackageChunks.UnwrapLzo(bytes):bytes;
    }

    public static int Versions(Options options, Func<string,PackageVersion> adapter = null) {
        var root = Path.GetFullPath(options.Need("--raiz"));
        var files = PackageFiles.List(root,options.Get("--arquivo"));
        var groups = new Dictionary<PackageVersion,List<string>>();
        using var hits = new Results(options,"versoes");
        foreach (string file in files) {
            try {
                var path = Path.Combine(root,file);
                var version = adapter != null ? adapter(path) : Lzma(options,file) ?
                    PackageVersion.Read(Package(options,file,PackageFiles.Read(path))) : PackageVersion.Inspect(path);
                if (adapter==null && !Lzma(options,file) && ProbeLzo(options,file) &&
                    version is { BigEndian:false,Version:0,Licensee:2 })
                    version=PackageVersion.Read(Package(options,file,PackageFiles.Read(path)));
                if (!groups.TryGetValue(version,out var paths)) groups.Add(version,paths=[]);
                paths.Add(file);
            } catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) {
                hits.Failed(file + " " + ex.Message);
            }
        }
        foreach (var group in groups.OrderBy(x=>x.Key.Stamp).ThenBy(x=>x.Key.BigEndian)) {
            var id = group.Key;
            string layout = PackageLayouts.Default.Identify(id)?.Name;
            string stamp = id.Stamp.ToString("x8");
            hits.Hit(new { stamp, id.Version, id.Licensee, id.ByteOrder, layout, supported=layout!=null, packages=group.Value },
                $"Unreal {stamp} pacotes={group.Value.Count} versão={id.Version} licenciado={id.Licensee} ordem={id.ByteOrder} leitor={layout ?? "indisponível"} exemplo={group.Value[0]}");
        }
        return hits.Complete(files.Length,root);
    }

    public static int Check(Options options, bool headersOnly) {
        var root = Path.GetFullPath(options.Need("--raiz"));
        var files = PackageFiles.List(root,options.Get("--arquivo"));
        var groups = new SortedDictionary<string,int>(StringComparer.Ordinal);
        using var hits = new Results(options,headersOnly ? "cabecalhos" : "conferir");
        long total = 0;
        foreach (string file in files) {
            try {
                string path = Path.Combine(root,file);
                byte[] bytes;
                if (headersOnly && !Lzma(options,file)) {
                    using var input = File.OpenRead(path);
                    bytes = new byte[Math.Min(input.Length,65536)];
                    input.ReadExactly(bytes);
                    if (ProbeLzo(options,file) && PackageChunks.HasBlockPrefix(bytes) && bytes.Length<input.Length)
                        bytes=PackageFiles.Read(path);
                } else bytes = PackageFiles.Read(path);
                var inner = Package(options,file,bytes);
                var reader = PackageLayouts.Default.Require(inner);
                var h = reader.ReadHeader(inner);
                string summary = $"{h.Version} header={h.TableStart} generations={h.Generations} flags={h.CompressionFlags} compressed={h.Chunks > 0}";
                if (!headersOnly) {
                    var table = reader.Read(file,PackageTable.Hash(bytes),reader.Expand(inner));
                    total += table.Exports.LongLength;
                    hits.Hit(new {file, bytes=bytes.Length, header=h, table.Sha256, table.ExpandedBytes, table.ExpandedSha256, imports=table.Imports.Length, exports=table.Exports.Length},
                        $"{file} {h.Version} exports={table.Exports.Length} sha256={table.Sha256}");
                } else groups[summary] = groups.GetValueOrDefault(summary)+1;
            } catch (OutOfMemoryException) {
                // A caller may deliberately impose a process heap limit. Keep this package
                // as an explicit failure while retaining completed metadata in Results.
                hits.Failed(file + " package-memory-limit: insufficient managed heap for this package.");
            } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.DecoderFallbackException) {
                hits.Failed(file + " " + ex.Message);
            }
        }
        foreach (var row in groups) hits.Hit(new { header=row.Key, files=row.Value },$"{row.Key} files={row.Value}");
        if (!headersOnly) Console.WriteLine($"UE3_EXPORTS count={total}");
        return hits.Complete(files.Length,root);
    }
}
