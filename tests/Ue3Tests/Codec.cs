using System.Buffers.Binary;
using Unreal3;

internal static partial class Program {
    // xz --format=lzma -1 of ObjectPackage(1). Supply the actual size in place of xz's unknown-size marker.
    static byte[] Wrapped() {
        var bytes = Convert.FromBase64String("XQAAEAD//////////wBgoMFJ55AwMWX1nqj/iZPK+LiAlrABHvyXP2vX1Mnsc8O143kITY5rSWtYTW+2ryROda77bWGn+fItoLBvCyvld6vlX/aYWEcNK1WFHnBk3I34gNraleqyUtL6YKIj85xUnJzctCvPQ7X8E+Rw+lv/9UE/YA==");
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(5),(ulong)ObjectPackage(1).Length);
        return bytes;
    }

    static byte[] Chunk(byte[] source) {
        var header=PackageLayouts.Default.Require(source).ReadHeader(source);
        int start=header.TableStart;
        int directory=header.SummaryOffset+64+header.Generations*12;
        int length = source.Length - start;
        if (length is <4 or >238) throw new InvalidOperationException("Bad literal fixture.");
        byte[] block = [(byte)(17+length), .. source[start..],17,0,0];
        using var memory = new MemoryStream();
        using var stream = new BinaryWriter(memory);
        stream.Write(source,0,directory-8);
        stream.Write(2);
        stream.Write(1);
        stream.Write(start);
        stream.Write(length);
        stream.Write(start+16);
        stream.Write(24+block.Length);
        stream.Write(source,directory,start-directory);
        stream.Write(PackageVersion.Tag);
        stream.Write(131072);
        stream.Write(block.Length);
        stream.Write(length);
        stream.Write(block.Length);
        stream.Write(length);
        stream.Write(block);
        return memory.ToArray();
    }

    static void Block(byte[] encoded, int size) => new LzoBlock(encoded,new byte[size]).Decode();

    static void Codec() {
        var raw = ObjectPackage(1);
        var chunk = Chunk(raw);
        var a = PackageTable.Open("sample",raw);
        var b = PackageTable.Open("sample",chunk);
        Require(a.Sha256 != b.Sha256 && a.Exports.SequenceEqual(b.Exports) && a.Imports.SequenceEqual(b.Imports),"Compressed tables");
        foreach (var pair in new[]{ (Version:536,Licensee:43), (Version:576,Licensee:21) }) {
            foreach (bool list in new[]{false,true}) {
                var later=ObjectPackage(2,pair.Licensee,"Longer",true,pair.Version,list);
                var encoded=Chunk(later);
                var original=PackageTable.Open("long",later);
                var parsed=PackageTable.Open("long",encoded);
                Require(original.Exports.SequenceEqual(parsed.Exports) && original.Imports.SequenceEqual(parsed.Imports),
                    "Compressed directory location before additional package references");
                Reject(()=>PackageTable.Open("short",encoded[..^1]),"Short compressed data");
                int directory=PackageLayouts.Default.Require(encoded).ReadHeader(encoded).SummaryOffset+88;
                Reject(()=>PackageTable.Open("bad",Change(encoded,directory-4,int.MaxValue)),"Overflowed chunk count");
                Reject(()=>PackageTable.Open("bad",Change(encoded,directory+20,-1)),"Negative package string count");
            }
        }
        foreach (int at in new[] {93,97,101,105,109,113,121,125,129,133,137,141})
            Reject(()=>PackageTable.Open("sample",Change(chunk,at,int.MaxValue)),"Bad chunk field " + at);
        var output = new byte[4];
        new LzoBlock([18,65,64,0,17,0,0],output).Decode();
        Require(output.SequenceEqual("AAAA"u8.ToArray()),"Overlapping LZO back-reference");
        Reject(()=>Block([64,0,17,0,0],3),"LZO missing dictionary");
        Reject(()=>Block([18,65,64,0,17,0,0],3),"LZO overflow");
        Reject(()=>Block([0,0,0],4),"LZO extended length");
        Reject(()=>Block([17,0,0,1],0),"LZO trailing data");
        Reject(()=>Block([16,1,0,0],0),"Invalid LZO end marker");
        Reject(()=>Block([17,0],0),"Short LZO end");
        var wrapper = Wrapped();
        Require(LzmaEnvelope.Decode(wrapper).SequenceEqual(raw),"LZMA envelope");
        for (int n=0;n<wrapper.Length;n++) Reject(()=>LzmaEnvelope.Decode(wrapper[..n]),"Short LZMA envelope " + n);
        Reject(()=>LzmaEnvelope.Decode(Change(wrapper,5,-1)),"Unsupported unbounded LZMA size");
        Reject(()=>LzmaEnvelope.Decode(Change(wrapper,5,raw.Length+1)),"Unexpected expanded LZMA length");
        Reject(()=>LzmaEnvelope.Decode(Change(wrapper,5,raw.Length-1)),"LZMA overrun");
        Reject(()=>LzmaEnvelope.Decode([.. wrapper,0]),"LZMA trailer");
        Reject(()=>LzmaEnvelope.Decode(Change(wrapper,0,255)),"LZMA property limit");
    }
}
