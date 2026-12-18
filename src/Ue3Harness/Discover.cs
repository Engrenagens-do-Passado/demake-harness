using System.Buffers.Binary;
using System.Text;

namespace helengine.demake.unreal3.Harness;

/// <summary>Read a bounded prefix, even in mixed installations. An Unreal signature is not a decoder claim.</summary>
internal static class Discover {
    sealed record Group(string Extension, string Signature, string Stamp, string ByteOrder, string Reader);
    sealed class Bucket {
        internal long Bytes;
        internal readonly List<string> Files = [];
    }

    internal static int Run(Options options) {
        string root = Path.GetFullPath(options.Need("--raiz"));
        var files = PackageFiles.List(root,options.Get("--arquivo"));
        var groups = new Dictionary<Group,Bucket>();
        int packages=0, supported=0;
        using var hits = new Results(options,"descobrir");
        byte[] prefix = new byte[8];
        foreach (string file in files) {
            try {
                using var input = new FileStream(Path.Combine(root,file),FileMode.Open,FileAccess.Read,FileShare.Read,128);
                int size = (int)Math.Min(input.Length,prefix.Length);
                input.ReadExactly(prefix.AsSpan(0,size));
                string ext = Path.GetExtension(file).ToLowerInvariant();
                bool unreal = size >= 4 && (BinaryPrimitives.ReadUInt32LittleEndian(prefix) == PackageVersion.Tag ||
                    BinaryPrimitives.ReadUInt32BigEndian(prefix) == PackageVersion.Tag);
                Group key;
                if (unreal) {
                    var version = PackageVersion.Read(prefix.AsSpan(0,size));
                    string layout = PackageLayouts.Default.Identify(version)?.Name;
                    packages++;
                    if (layout != null) supported++;
                    key = new(ext,"unreal",version.Stamp.ToString("x8"),version.ByteOrder,layout);
                } else key = new(ext,"other",null,null,null);
                if (!groups.TryGetValue(key,out var bucket)) groups.Add(key,bucket=new());
                bucket.Bytes+=input.Length;
                bucket.Files.Add(file);
            } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) {
                hits.Failed(file+" "+ex.Message);
            }
        }
        foreach (var row in groups.OrderByDescending(x=>x.Key.Signature=="unreal").ThenByDescending(x=>x.Value.Files.Count)
            .ThenBy(x=>x.Key.Extension,StringComparer.Ordinal).ThenBy(x=>x.Key.Stamp,StringComparer.Ordinal)) {
            var k=row.Key;
            var v=row.Value;
            string state=k.Signature=="unreal"?$"Unreal {k.Stamp} {k.ByteOrder} leitor={k.Reader ?? "indisponível"}":"sem assinatura Unreal";
            hits.Hit(new {k.Extension,k.Signature,k.Stamp,k.ByteOrder,k.Reader,v.Bytes,count=v.Files.Count,
                files=k.Signature=="unreal"?v.Files:null}, $"{k.Extension} {state} arquivos={v.Files.Count} bytes={v.Bytes}");
        }
        Console.WriteLine($"UE3_ASSINATURAS reconhecidas={packages} leitorDisponivel={supported} tabelasLidas=0");
        return hits.Complete(files.Length,root);
    }
}
