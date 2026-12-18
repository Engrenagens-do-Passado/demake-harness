using System.Buffers.Binary;

namespace helengine.demake.unreal3;

/// <summary>Verified UE3 summaries with additional package strings and an optional allocation directory.</summary>
internal sealed class LaterTables(int version,int licensee,bool hasComponents,bool extended=false,bool allocations=false) : IPackageLayout {
    public string Name => $"ue3-{version}-le";

    public bool Accepts(PackageVersion candidate) =>
        !candidate.BigEndian && candidate.Version==version && candidate.Licensee==licensee;

    public PackageHeader ReadHeader(byte[] bytes) => LeTables.Header(this,bytes,allocations?12:8,extended);
    public byte[] Expand(byte[] bytes) {
        var h=ReadHeader(bytes);
        int directory=h.SummaryOffset+(extended?80:64)+12*h.Generations;
        long physicalEnd=h.TableStart+16L*h.Chunks;
        if (physicalEnd>bytes.Length) throw new InvalidDataException("Truncated package summary.");
        int offset=directory+16*h.Chunks+4;
        int packages=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
        offset+=4;
        if (packages<0 || packages>(physicalEnd-offset)/5)
            throw new InvalidDataException($"Invalid package string count {packages} for {physicalEnd-offset} bytes.");
        for (int i=0;i<packages;i++) {
            if (physicalEnd-offset<4) throw new InvalidDataException("Missing package FString length.");
            int n=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
            offset+=4;
            long size=n<0?-2L*n:n;
            if (size<1 || size>physicalEnd-offset || bytes[offset+(int)size-1]!=0 ||
                n<0 && bytes[offset+(int)size-2]!=0)
                throw new InvalidDataException("Invalid package FString extent.");
            offset+=(int)size;
        }
        if (allocations) {
            int Next() {
                if (offset>physicalEnd-4) throw new InvalidDataException("Truncated allocation directory.");
                int value=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
                offset+=4;
                return value;
            }
            int groups=Next();
            if (groups<0 || groups>(physicalEnd-offset)/24) throw new InvalidDataException("Invalid allocation group count.");
            for(int i=0;i<groups;i++) {
                // Preserve the five descriptor fields. Only decode the lengths and the zero-based export index list.
                offset+=20;
                int count=Next();
                if(count<0 || count>(physicalEnd-offset)/4) throw new InvalidDataException("Invalid allocation group extent.");
                for(int j=0;j<count;j++)
                    if((uint)Next()>=(uint)h.Exports) throw new InvalidDataException("Invalid allocation export index.");
            }
        }
        if (offset!=physicalEnd) throw new InvalidDataException("Unconsumed package summary bytes.");
        return PackageChunks.Expand(h,bytes,h.TableStart-directory);
    }
    public PackageTable Read(string file,string hash,byte[] raw) =>
        LeTables.Read(file,hash,raw,ReadHeader(raw),hasComponents?ExportLayout.ComponentMap:ExportLayout.Standard);
}
