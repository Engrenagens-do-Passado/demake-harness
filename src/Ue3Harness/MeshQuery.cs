using System.Globalization;
using Unreal3;

namespace Unreal3.Harness;

/// <summary>Summarize the original primary render LOD. No vertex data is rewritten or exported.</summary>
internal static class MeshQuery {
    internal static int Run(Options options) {
        string root=Path.GetFullPath(options.Need("--raiz"));
        var files=PackageFiles.List(root,options.Need("--arquivo"));
        int id=0;
        if (options.Get("--id") is string requested &&
            (files.Length!=1 || !int.TryParse(requested,NumberStyles.None,CultureInfo.InvariantCulture,out id) || id<1))
            throw new ArgumentException("Escolha um só pacote e um ID positivo.");
        int examined=0;
        using var hits=new Results(options,"malha");
        foreach (string file in files) {
            try {
                var source=PackageFiles.Read(Path.Combine(root,file));
                var bytes=Inspect.Package(options,file,source);
                var package=new StaticMeshPackage(file,bytes);
                var packageSha256=ReferenceEquals(bytes,source)?package.Table.Sha256:PackageTable.Hash(source);
                foreach (var item in package.Table.Exports) {
                    if(item.Kind!="StaticMesh" || id!=0 && id!=item.Id || !Options.Matches(options.Get("--nome"),item.Name)) continue;
                    examined++;
                    try {
                        var mesh=package.Read(item.Id);
                        var lod=mesh.RenderLod0;
                        var sections=lod.Sections.Select(s=>new {s.Material,s.FirstIndex,s.Triangles,sha256=PackageTable.Hash(s.RawRecord.Span)});
                        hits.Hit(new {package=file,packageSha256,version=package.Version.ToString(),item.Id,item.Kind,item.Name,
                            mesh.Path,exportSha256=item.Sha256,mesh.Coverage,lod=lod.Index,lod.Vertices,lod.RenderPrefixVertices,
                            lod.Triangles,lod.UvSets,lod.FullPrecisionUv,lod.VertexStride,sections,
                            positionsSha256=PackageTable.Hash(lod.PositionBytes.Span),
                            attributesSha256=PackageTable.Hash(lod.AttributeBytes.Span),
                            indicesSha256=PackageTable.Hash(lod.IndexBytes.Span),
                            nativeBytes=lod.NativeBytes.Length,nativeSha256=PackageTable.Hash(lod.NativeBytes.Span),
                            lod.ParsedThrough,opaqueTailBytes=lod.UnparsedNativeTail.Length,opaqueTailSha256=PackageTable.Hash(lod.UnparsedNativeTail.Span)},
                            $"{file} #{item.Id} {mesh.Path} LOD0 vertices={lod.Vertices} triangles={lod.Triangles} uv={lod.UvSets} sections={lod.Sections.Length} opaqueTail={lod.UnparsedNativeTail.Length}");
                    } catch(Exception error) when(error is InvalidDataException or OverflowException) {
                        hits.Failed($"{file} #{item.Id} {item.Name}: {error.Message}");
                    }
                }
            } catch(Exception error) when(error is InvalidDataException or IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException) {
                hits.Failed($"{file}: {error.Message}");
            }
        }
        return hits.Complete(examined,root);
    }
}
