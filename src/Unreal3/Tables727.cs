using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>Little-endian 727/75 summary and variable-length export suffix.</summary>
public sealed class Tables727 : IPackageLayout {
    public string Name => "ue3-727-75-le";
    public bool Accepts(PackageVersion version) =>
        !version.BigEndian && version.Version==727 && version.Licensee==75;

    static int Word(byte[] data,int at) {
        if (at<0 || at>data.Length-4) throw new InvalidDataException("Truncated 727 package.");
        return BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));
    }

    public PackageHeader ReadHeader(byte[] data) {
        var version=PackageVersion.Read(data);
        if (!Accepts(version)) throw new InvalidDataException("Unsupported 727/75 summary.");
        int n=Word(data,16);
        long size=n<0?-2L*n:n;
        if (size<1 || size>data.Length-96L || data[19+(int)size]!=0 || n<0 && data[18+(int)size]!=0)
            throw new InvalidDataException("Invalid 727 folder FString.");
        int s=24+(int)size,g=Word(data,s+48),start=Word(data,s+4);
        if (g<1 || g>1024) throw new InvalidDataException("Invalid 727 generation count.");
        int directory=checked(s+68+12*g);
        int chunks=Word(data,directory-4);
        int physical=Word(data,8),codec=Word(data,directory-8);
        bool plain=physical==0 && chunks==0 && codec==0 && Word(data,s+24)>=start && Word(data,12)>=Word(data,s+24);
        if (directory>start || start>data.Length || chunks<0 || !plain && start+16L*chunks!=physical)
            throw new InvalidDataException("Invalid 727 directory bounds.");
        int names=Word(data,s),imports=Word(data,s+16),exports=Word(data,s+8);
        if (names<0 || imports<0 || exports<0 || Word(data,s+52+12*(g-1))!=exports ||
            Word(data,s+56+12*(g-1))!=names)
            throw new InvalidDataException("Invalid 727 generation counts.");
        return new(version,Name,g,start,names,imports,exports,codec,chunks,s);
    }

    public byte[] Expand(byte[] data) {
        var h=ReadHeader(data);
        int directory=h.SummaryOffset+68+12*h.Generations;
        return PackageChunks.Expand(h,data,h.TableStart-directory);
    }

    public PackageTable Read(string file,string hash,byte[] raw) =>
        LeTables.Read(file,hash,raw,ReadHeader(raw),ExportLayout.OptionalSuffix);

    /// <summary>The suffix indicator is independent of the preceding flags. Preserve the unknown tail as opaque bytes.</summary>
    internal static int AfterExport(byte[] raw,int offset,int end) {
        if (Word(raw,offset+40) is not (0 or 1)) throw new InvalidDataException("Unknown 727 export flags.");
        int marker=Word(raw,offset+44);
        if (marker==0) return offset+48;
        if (marker!=1 || offset>end-72) throw new InvalidDataException("Invalid 727 export suffix.");
        int entries=Word(raw,offset+48);
        if (entries is <0 or >1024 || offset+72L+4L*entries>end)
            throw new InvalidDataException("Invalid 727 export suffix count.");
        return offset+72+4*entries;
    }
}
