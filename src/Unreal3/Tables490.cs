using System.Buffers.Binary;
using System.Text;

namespace helengine.demake.unreal3;

/// <summary>Little-endian serialized names, imports and exports verified for package 490, licensee revisions 9 and 10.</summary>
public sealed class Tables490 : IPackageLayout {
    public string Name => "ue3-490-le";

    public bool Accepts(PackageVersion version) =>
        !version.BigEndian && version.Version == 490 && version.Licensee is 9 or 10;

    public PackageHeader ReadHeader(byte[] bytes) => LeTables.Header(this,bytes,4);
    public byte[] Expand(byte[] bytes) => PackageChunks.Expand(ReadHeader(bytes),bytes);
    public PackageTable Read(string file,string hash,byte[] raw) =>
        LeTables.Read(file,hash,raw,ReadHeader(raw),ExportLayout.ComponentMap);
}

/// <summary>Sizes exclude variable-length data. The layout is chosen by the version-specific reader.</summary>
internal enum ExportLayout { ComponentMap=72, Standard=68, OptionalSuffix=48 }

/// <summary>Shared structure of explicitly verified little-endian package variants.</summary>
internal static class LeTables {
    static readonly Encoding Wide = new UnicodeEncoding(false, false, true);

    internal static PackageHeader Header(IPackageLayout layout,byte[] bytes,int trailer,bool extended=false) {
        var version = PackageVersion.Read(bytes);
        if (!layout.Accepts(version)) throw new InvalidDataException($"Unsupported {layout.Name} variant: {version}.");
        int length = Word(bytes,12);
        long size = length < 0 ? -2L * length : length;
        if (size > bytes.Length - 88L || size > 0 && bytes[15 + (int)size] != 0 ||
            length < 0 && bytes[14 + (int)size] != 0)
            throw new InvalidDataException("Invalid package folder FString.");
        int summary = 20 + (int)size;
        int generationOffset=summary+(extended ? 60 : 44);
        int generations = Word(bytes,generationOffset);
        int start = Word(bytes,summary + 4);
        long directory=generationOffset + 20L + 12L * generations;
        if (generations < 0 || start < directory+trailer || trailer==4 && start!=directory+4 || start > bytes.Length)
            throw new InvalidDataException("Invalid package generation directory.");
        int names = Word(bytes,summary), imports = Word(bytes,summary + 16), exports = Word(bytes,summary + 8);
        if(extended && (generations<1 || Word(bytes,generationOffset+4+12*(generations-1))!=exports ||
            Word(bytes,generationOffset+8+12*(generations-1))!=names))
            throw new InvalidDataException("Generation totals differ from the package summary.");
        int flags = Word(bytes,(int)directory - 8), chunks = Word(bytes,(int)directory - 4);
        if (names < 0 || imports < 0 || exports < 0 || chunks < 0)
            throw new InvalidDataException("Negative package table size.");
        return new(version,layout.Name,generations,start,names,imports,exports,flags,chunks,summary);
    }

    /// <summary>Read a UE3 import and export table, retaining wide names, FName suffixes, local classes and serial ranges.</summary>
    internal static PackageTable Read(string file,string hash,byte[] raw,PackageHeader header,ExportLayout layout) =>
        Read(file,hash,raw,header,layout,out _,out _,false);

    internal static PackageTable Read(string file,string hash,byte[] raw,PackageHeader header,ExportLayout layout,
        out string[] names, out int[] nameOffsets,bool retainNames=true) {
        int s = header.SummaryOffset, p = header.TableStart, count = header.Names;
        int imports = header.Imports, exports = header.Exports;
        int e = Word(raw, s + 12), t = Word(raw, s + 20), end = Word(raw, s + 24);
        int minimum=(int)layout;
        if (p + count * 13L > t ||
            t + imports * 28L != e || e + exports * (long)minimum > end || end > raw.Length)
            throw new InvalidDataException("Invalid package table boundaries.");
        names = new string[count];
        for (int i = 0; i < count; i++) {
            int length = Word(raw, p);
            long bytes = length < 0 ? -2L * length : length;
            if (bytes <= 0 || p + bytes + 12 > t || raw[p + 3 + (int)bytes] != 0 ||
                (length < 0 && raw[p + 2 + (int)bytes] != 0))
                throw new InvalidDataException("Invalid name at " + p);
            names[i] = length < 0 ? Wide.GetString(raw, p + 4, (int)bytes - 2)
                                  : Encoding.Latin1.GetString(raw, p + 4, (int)bytes - 1);
            p += (int)bytes + 12;
        }
        if (p != t) throw new InvalidDataException("Names do not end at imports.");
        var links = new PackageTable.Import[imports];
        for (int i = 0; i < imports; i++, t += 28) {
            links[i] = new(-1 - i, ReadName(names, raw, t + 8), ReadName(names, raw, t + 20),
                Reference(raw, t + 16, imports, exports), ReadName(names, raw, t));
        }
        var rows = new PackageTable.Export[exports];
        nameOffsets=retainNames ? new int[exports] : [];
        for (int i = 0; i < exports; i++) {
            if (e>end-minimum) throw new InvalidDataException($"Truncated export {i+1}.");
            if(retainNames) nameOffsets[i]=e+12;
            int type = Reference(raw, e, imports, exports), parent = Reference(raw, e + 8, imports, exports);
            int length = Word(raw, e + 32), offset = Word(raw, e + 36);
            if (length < 0 || offset < 0 || length > 0 && offset < end || offset + (long)length > raw.Length)
                throw new InvalidDataException("Invalid payload range for export " + (i + 1));
            rows[i] = new(i + 1, type < 0 ? links[-1 - type].Name : "Class", ReadName(names, raw, e + 12),
                parent, type, Reference(raw, e + 4, imports, exports), Reference(raw, e + 20, imports, exports),
                BinaryPrimitives.ReadUInt64LittleEndian(raw.AsSpan(e + 24)), offset, length,
                PackageTable.Hash(raw.AsSpan(offset, length)));
            if (layout==ExportLayout.OptionalSuffix) {
                e=Tables727.AfterExport(raw,e,end);
                continue;
            }
            int children = layout==ExportLayout.ComponentMap?Word(raw,e+40):0;
            if (children < 0 || e + (long)minimum + children * 12L > end)
                throw new InvalidDataException("Invalid export components.");
            int extra = Word(raw, e + minimum - 24 + children * 12);
            if (extra < 0 || e + (long)minimum + children * 12L + extra * 4L > end)
                throw new InvalidDataException("Invalid export dependencies.");
            e += minimum + children * 12 + extra * 4;
        }
        if (e != end) throw new InvalidDataException("Unconsumed export records.");
        for (int i = 0; i < rows.Length; i++)
            if (rows[i].Class > 0) rows[i] = rows[i] with { Kind = rows[rows[i].Class - 1].Name };
        return new(file, hash, raw.Length, PackageTable.Hash(raw), links, rows);
    }

    static int Reference(byte[] data, int at, int imports, int exports) {
        int id = Word(data, at);
        if (id < -imports || id > exports) throw new InvalidDataException("Invalid object reference " + id);
        return id;
    }

    internal static string ReadName(string[] names, byte[] raw, int at) {
        int index = Word(raw, at), number = Word(raw, at + 4);
        if ((uint)index >= names.Length || number < 0) throw new InvalidDataException("Invalid FName.");
        return number == 0 ? names[index] : names[index] + "_" + (number - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static NativeName SerializedName(byte[] data,int offset,string display) =>
        new(Word(data,offset),Word(data,offset+4),display);

    static int Word(byte[] data, int at) {
        if (at < 0 || at > data.Length - 4) throw new InvalidDataException("Incomplete package integer.");
        return BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));
    }
}
