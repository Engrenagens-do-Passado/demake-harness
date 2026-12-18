using System.Globalization;
using System.Security.Cryptography;
using helengine.demake.unreal3;

namespace helengine.demake.unreal3.Harness;

internal static class TextureQuery {
    static int? Number(Options options,string key,int min) {
        if (options.Get(key) is not string text) return null;
        if (!int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var value) || value<min)
            throw new ArgumentException("Invalid "+key);
        return value;
    }

    internal static int Run(Options options) {
        var root=Path.GetFullPath(options.Need("--raiz"));
        string mask=options.Get("--arquivo"),index=options.Get("--indice");
        if (mask==null && index==null) throw new ArgumentException("Informe --arquivo ou --indice.");
        var files=PackageFiles.List(root,mask);
        int? id=Number(options,"--id",1),mip=Number(options,"--mip",0);
        var selection=index==null ? null : UnrealIndex.Textures(Path.GetFullPath(index),mask,options.Get("--nome"),id??0)
            .ToDictionary(p=>p.Key.File,p=>(Package:p.Key,Rows:p.Value),StringComparer.Ordinal);
        if (selection!=null) {
            if (selection.Keys.Except(files).Any()) throw new InvalidDataException("Indexed texture package absent from source.");
            files=files.Where(selection.ContainsKey).ToArray();
        } else if (id.HasValue && files.Length!=1) throw new ArgumentException("Select one package when filtering by export ID.");
        string pattern=options.Get("--externos");
        var external=pattern==null ? [] : PackageFiles.List(root,pattern);
        var sources=external.ToLookup(f=>Path.GetFileName(f),StringComparer.OrdinalIgnoreCase);
        var digests=new Dictionary<string,string>(StringComparer.Ordinal);
        using var hits=new Results(options,"textura");
        int examined=0;
        foreach (string file in files) {
            try {
                var source=PackageFiles.Read(Path.Combine(root,file));
                if (selection!=null && (source.Length!=selection[file].Package.Bytes ||
                    PackageTable.Hash(source)!=selection[file].Package.Sha256))
                    throw new InvalidDataException("Package differs from selected index.");
                var inner=Inspect.Package(options,file,source);
                // These layouts provide verified tables only. A file without matching objects has no pixels to decode.
                if (PackageVersion.Read(inner) is (631,19,false) or (737,22,false)) {
                    var table=PackageTable.Open(file,inner);
                    if (!table.Exports.Any(r=>r.Kind=="Texture2D" && (!id.HasValue || r.Id==id) &&
                        Options.Matches(options.Get("--nome"),r.Name))) {
                        if (selection!=null) throw new InvalidDataException("Texture exports differ from the selected index.");
                        continue;
                    }
                }
                var package=new TexturePackage(file,inner);
                string packageSha256=ReferenceEquals(inner,source)?package.Table.Sha256:PackageTable.Hash(source);
                var rows=package.Table.Exports.Where(row=>row.Kind=="Texture2D" && (!id.HasValue || row.Id==id) &&
                    Options.Matches(options.Get("--nome"),row.Name)).ToArray();
                if (selection!=null && !rows.Select(r=>new UnrealIndex.Symbol(r.Id,r.Name,package.Table.ObjectPath(r.Id),
                    r.Offset,r.Bytes,r.Sha256)).SequenceEqual(selection[file].Rows))
                    throw new InvalidDataException("Texture exports differ from the selected index.");
                foreach (var row in rows) {
                    examined++;
                    try {
                        var info=package.Read(row.Id);
                        var selected=mip is int n ? (n<info.Mips.Length?info.Mips[n]:throw new InvalidDataException("Mip index out of range.")) :
                            info.LargestAvailable();
                        if (selected.Stripped) throw new InvalidDataException("Requested mip was stripped.");
                        if (TexturePixels.StorageBytes(info.Format,selected.Width,selected.Height)!=selected.Size)
                            throw new InvalidDataException("Texture storage size differs from the selected mip length.");
                        string bulkFile=file,bulkSha256=packageSha256;
                        byte[] bytes=[];
                        if (selected.External) {
                            string requested=info.TextureCacheName!=null ? info.TextureCacheName+".tfc" :
                                info.OuterPackage==null ? null : info.OuterPackage+".upk";
                            if (pattern==null) throw new InvalidDataException($"Mip {selected.Index} requires external data ({requested}). Use --externos.");
                            if (requested==null || sources[requested].ToArray() is not [var only])
                                throw new InvalidDataException("External package not uniquely resolved: "+requested);
                            bulkFile=only;
                            string path=Path.Combine(root,bulkFile);
                            using var stream=File.OpenRead(path);
                            if (selected.Offset<0 || (long)selected.Offset+selected.StoredBytes>stream.Length ||
                                selected.StoredBytes>selected.Size*2L+4096)
                                throw new InvalidDataException("External texture bulk slice out of bounds.");
                            if (!digests.TryGetValue(bulkFile,out bulkSha256)) {
                                bulkSha256=Convert.ToHexStringLower(SHA256.HashData(stream));
                                digests.Add(bulkFile,bulkSha256);
                            }
                            stream.Position=selected.Offset;
                            bytes=new byte[selected.StoredBytes];
                            stream.ReadExactly(bytes);
                        }
                        var rgba=package.Decode(row.Id,selected.Index,bytes);
                        string rgbaSha256=PackageTable.Hash(rgba);
                        hits.Hit(new {package=file,packageSha256,version=package.Version.ToString(),id=row.Id,
                            row.Kind,row.Name,info.Path,exportSha256=row.Sha256,info.Format,info.Mips,info.TrailingBytes,
                            info.TextureCacheName,info.OuterPackage,verifiedAgainstIndex=selection!=null,
                            selectedMip=selected.Index,selected.Width,selected.Height,bulkFile,bulkSha256,
                            channels=info.Format switch {
                                "PF_V8U8" => "UV-signed-bits-in-RG-B0-A255",
                                "PF_BC5" => "RG-unorm-B0-A255",
                                "PF_G8" => "L-in-RGB-A255",
                                _ => "RGBA"
                            },rgbaBytes=rgba.Length,rgbaSha256},
                            $"{file} #{row.Id} {info.Path} {info.Format} mip={selected.Index} {selected.Width}x{selected.Height} rgba={rgbaSha256}");
                    } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) {
                        hits.Failed($"{file} #{row.Id} {row.Name}: {e.Message}");
                    }
                }
            } catch (OutOfMemoryException) {
                hits.Failed(file+" package-memory-limit: insufficient managed heap to finish texture decoding.");
            } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.DecoderFallbackException) {
                hits.Failed($"{file}: {e.Message}");
            }
        }
        foreach (var pair in digests)
            if (PackageFiles.Digest(Path.Combine(root,pair.Key))!=pair.Value) hits.Failed("External data changed during query: "+pair.Key);
        return hits.Complete(examined,root);
    }
}
