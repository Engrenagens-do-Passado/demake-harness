using System.Buffers.Binary;

namespace helengine.demake.unreal3.Harness;

/// <summary>Summarize candidate header layouts without accepting them, exposing payloads or choosing a nearest serializer.</summary>
internal static class LayoutProbe {
    internal sealed record Shape(string Version,int? Summary,int? HeaderBytes,int? GenerationOffset,int? GenerationCount,
        int? TrailerBytes,int? Codec,int? ChunkCountOffset,int? ImportStride,string State);
    internal sealed record Observation(Shape Layout,int? NameCount,int? Exports,int? Imports,int? TableEnd,int? Chunks,
        Preamble Fields=null);
    internal sealed record Preamble(int? FolderOffset,int? FirstLogical,int? FirstPhysical,int? RemainingBytes,int? AdditionalCount);
    sealed class Bucket {
        internal string First;
        internal Observation Example;
        internal int Count;
    }

    static int Word(ReadOnlySpan<byte> data,int offset) {
        if (offset < 0 || offset > data.Length-4) throw new InvalidDataException("Truncated package header.");
        return BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
    }

    static Preamble Fields(ReadOnlySpan<byte> data,int s,int header,int? at,int? chunks) {
        int? folder=null,first=null,physical=null,available=null,additional=null;
        for (int p=8;p<=Math.Min(s-8,32);p+=4) {
            int n=Word(data,p);
            long size=n<0?-2L*n:n;
            if (size>0 && size==s-8-p && data[s-5]==0 && (n>=0 || data[s-6]==0)) folder=p;
        }
        if (at.HasValue && chunks>=0) {
            int start=s+at.Value+4;
            long begin=start+16L*chunks.Value, end=header+16L*chunks.Value;
            if (chunks>0 && start<=data.Length-16) {
                first=Word(data,start);
                physical=Word(data,start+8);
            }
            if (end<=data.Length && begin<=end) {
                available=header-start;
                if (available>=8) additional=Word(data,(int)begin+4);
            }
        }
        return new(folder,first,physical,available,additional);
    }

    // Alternate preambles are evidence only. Offsets must agree with both independent table spans.
    static int Candidate(ReadOnlySpan<byte> data) {
        int result=-1;
        for (int s=8;s<=Math.Min(256,data.Length-28);s++) {
            int n=Word(data,s),start=Word(data,s+4),count=Word(data,s+8),exports=Word(data,s+12);
            int links=Word(data,s+16),imports=Word(data,s+20),end=Word(data,s+24);
            if (n<=0 || start<s+28 || start>data.Length || count<1 || links<1 || end>PackageFiles.MaximumBytes ||
                start+5L*n>imports || imports+28L*links!=exports || exports+40L*count>end) continue;
            if (result>=0) return -2;
            result=s;
        }
        return result;
    }

    internal static Observation Read(ReadOnlySpan<byte> data) {
        var version=PackageVersion.Read(data);
        string label=version.ToString();
        if (version.BigEndian || version.Version==0)
            return new(new(label,null,null,null,null,null,null,null,null,"prefix-only"),null,null,null,null,null);
        int folder=Word(data,12);
        long bytes=folder < 0 ? -2L*folder : folder;
        bool folderFits=bytes<=data.Length-48L && (bytes==0 || data[15+(int)bytes]==0) &&
            (folder>=0 || data[14+(int)bytes]==0);
        int s=folderFits?20+(int)bytes:-1;
        if (s<0 || Word(data,s+4)<s+28 || Word(data,s+4)>data.Length) {
            s=Candidate(data);
            if (s<0) return new(new(label,null,null,null,null,null,null,null,null,
                s==-2?"ambiguous-preamble":"unknown-preamble"),null,null,null,null,null);
            folderFits=false;
        }
        int names=Word(data,s), header=Word(data,s+4), exports=Word(data,s+8), exportStart=Word(data,s+12);
        int imports=Word(data,s+16), importStart=Word(data,s+20), end=Word(data,s+24);
        if (header<s+28 || header>data.Length || names<0 || imports<0 || exports<0 ||
            importStart<header || exportStart<importStart || end<exportStart)
            return new(new(label,s,null,null,null,null,null,null,null,"unconfirmed-summary"),null,null,null,null,null);
        int? stride = imports>0 && (exportStart-importStart)%imports==0 ? (exportStart-importStart)/imports : null;
        int? at=null, count=null, trailer=null, codec=null, directory=null, chunks=null;
        // Candidate generations are only recognized if their final row describes both declared tables.
        for (int p=s+28;p<=header-16;p+=4) {
            int n = Word(data,p);
            if (n<1 || n>(header-p-4)/12) continue;
            int last=p+4+(n-1)*12;
            if (Word(data,last)!=exports || Word(data,last+4)!=names) continue;
            if (at.HasValue) return new(new(label,s,header,null,null,null,null,null,stride,"ambiguous-generation"),names,exports,imports,end,null);
            at=p-s;
            count=n;
            trailer=header-(last+12);
        }
        if (at.HasValue) {
            int tail=header-trailer.Value;
            if (header-tail>=16) {
                codec=Word(data,tail+8);
                chunks=Word(data,tail+12);
                directory=tail+12-s;
            }
        }
        return new(new(label,s,header,at,count,trailer,codec,directory,stride,
            !folderFits?"alternate-preamble":at.HasValue?"candidate":"unconfirmed-generation"),
            names,exports,imports,end,chunks,Fields(data,s,header,directory,chunks));
    }

    internal static int Run(Options options) {
        string root=Path.GetFullPath(options.Need("--raiz"));
        var paths=PackageFiles.List(root,options.Get("--arquivo"));
        using var hits=new Results(options,"sondar");
        var results=new Dictionary<Shape,Bucket>();
        var prefix=new byte[65536];
        foreach (string file in paths) {
            try {
                using var stream=File.OpenRead(Path.Combine(root,file));
                int count=(int)Math.Min(stream.Length,prefix.Length);
                stream.ReadExactly(prefix.AsSpan(0,count));
                var observation=Read(prefix.AsSpan(0,count));
                if (!results.TryGetValue(observation.Layout,out var group))
                    results.Add(observation.Layout,group=new() {First=file,Example=observation});
                group.Count++;
            } catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) {
                hits.Failed(file+" "+ex.Message);
            }
        }
        foreach (var row in results.OrderByDescending(p=>p.Value.Count).ThenBy(p=>p.Value.First,StringComparer.Ordinal)) {
            var k=row.Key;
            var v=row.Value;
            var details=v.Example.Fields;
            hits.Hit(new { files=v.Count,example=v.First,observation=v.Example },
                $"{k.Version} {k.State} n={v.Count} s={k.Summary} header={k.HeaderBytes} gen={k.GenerationOffset}/{k.GenerationCount} " +
                $"tail={k.TrailerBytes} codec={k.Codec} dir={k.ChunkCountOffset} stride={k.ImportStride} chunks={v.Example.Chunks} " +
                $"folder={details?.FolderOffset} logical={details?.FirstLogical} physical={details?.FirstPhysical} " +
                $"trailer={details?.RemainingBytes} additional={details?.AdditionalCount} {v.First}");
        }
        return hits.Complete(paths.Length,"sondagem-sem-leitura-de-objetos");
    }
}
