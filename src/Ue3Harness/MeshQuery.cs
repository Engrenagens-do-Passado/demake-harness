using System.Globalization;
using helengine.demake.unreal3;

namespace helengine.demake.unreal3.Harness;

/// <summary>Summarize the original primary render LOD. No vertex data is rewritten or exported.</summary>
internal static class MeshQuery {
    internal static int Run(Options options) {
        string root=Path.GetFullPath(options.Need("--raiz"));
        var files=PackageFiles.List(root,options.Need("--arquivo"));
        string kind=options.Get("--classe","StaticMesh");
        if(kind is not ("StaticMesh" or "SkeletalMesh" or "AnimSet"))
            throw new ArgumentException("Use --classe StaticMesh, SkeletalMesh ou AnimSet.");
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
                var package=kind=="StaticMesh"?new StaticMeshPackage(file,bytes):null;
                var skin=package==null?new SkeletalMeshPackage(file,bytes):null;
                var table=package?.Table??skin.Package.Table;
                var packageSha256=ReferenceEquals(bytes,source)?table.Sha256:PackageTable.Hash(source);
                foreach (var item in table.Exports) {
                    if(item.Kind!=kind || id!=0 && id!=item.Id || !Options.Matches(options.Get("--nome"),item.Name)) continue;
                    examined++;
                    try {
                        if(skin!=null) {
                            string path=table.ObjectPath(item.Id),version=skin.Package.Version.ToString();
                            if(kind=="AnimSet") {
                                var trackNames=skin.ReadTrackNames(item.Id);
                                hits.Hit(new {package=file,packageSha256,version,item.Id,item.Kind,item.Name,path,
                                    exportSha256=item.Sha256,trackNames},
                                    $"{file} #{item.Id} {path} tracks={trackNames.Length}");
                            } else {
                                var rig=skin.Read(item.Id);
                                int[] verticesByInfluenceCount=new int[5];
                                for(int v=0;v<rig.Vertices;v++){
                                    int influences=0;
                                    for(int j=0;j<4;j++)if(rig.Weight(v,j)!=0)influences++;
                                    verticesByInfluenceCount[influences]++;
                                }
                                hits.Hit(new {package=file,packageSha256,version,item.Id,item.Kind,item.Name,path,
                                    exportSha256=item.Sha256,rig.DeclaredLods,lod=0,rig.Vertices,rig.Triangles,
                                    bones=rig.Bones.Length,rig.Stride,verticesByInfluenceCount,rig.Materials,rig.Sections,rig.Chunks,rig.DeclaredDepth,
                                    rig.ActiveBones,rig.RequiredBones,rig.ChildCountDifferences,
                                    rig.IndexOffset,rig.VertexOffset,rig.LodStart,rig.LodEnd,
                                    indicesSha256=PackageTable.Hash(rig.IndexBytes.Span),
                                    verticesSha256=PackageTable.Hash(rig.PackedVertices.Span),
                                    opaqueTailBytes=rig.UnparsedTail.Length,opaqueTailSha256=PackageTable.Hash(rig.UnparsedTail.Span)},
                                    $"{file} #{item.Id} {path} LOD0 vertices={rig.Vertices} triangles={rig.Triangles} bones={rig.Bones.Length} stride={rig.Stride} influences={string.Join(',',verticesByInfluenceCount)} sections={rig.Sections.Length} chunks={rig.Chunks.Length} materials={rig.Materials.Length} childCountDifferences={rig.ChildCountDifferences.Length} opaqueTail={rig.UnparsedTail.Length}");
                            }
                            continue;
                        }
                        var mesh=package.Read(item.Id);
                        var lod=mesh.RenderLod0;
                        var sections=lod.Sections.Select(s=>new {s.Material,s.FirstIndex,s.Triangles,sha256=PackageTable.Hash(s.RawRecord.Span)});
                        hits.Hit(new {package=file,packageSha256,version=package.Version.ToString(),item.Id,item.Kind,item.Name,
                            mesh.Path,exportSha256=item.Sha256,mesh.Coverage,lod=lod.Index,lod.Vertices,lod.RenderPrefixVertices,
                            lod.Triangles,lod.UvSets,lod.FullPrecisionUv,lod.VertexStride,sections,
                            vertexColors=lod.VertexColorBytes(0).IsEmpty?"absent":lod.ColorBytes.IsEmpty?"interleaved":"separate",
                            separateColorBytes=lod.ColorBytes.Length,
                            separateColorSha256=lod.ColorBytes.IsEmpty?null:PackageTable.Hash(lod.ColorBytes.Span),
                            unreferencedVertices=lod.Vertices-lod.Indices.ToArray().Distinct().Count(),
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
