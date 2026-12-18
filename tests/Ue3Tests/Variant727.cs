using System.Text;
using helengine.demake.unreal3;

internal static partial class Program {
    // Written independently from the reader, no original package bytes or identities.
    static byte[] Fixture727(bool suffix,bool wide=false) {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);
        byte[] folder=(wide?Encoding.Unicode:Encoding.Latin1).GetBytes("Sample\0");
        int s=24+folder.Length,start=s+96;
        w.Write(new byte[start]);
        foreach(string name in new[]{"Core","Class","Surface","Panel"}) {
            var bytes=(wide?Encoding.Unicode:Encoding.Latin1).GetBytes(name+"\0");
            w.Write(wide?-bytes.Length/2:bytes.Length);w.Write(bytes);w.Write(0L);
        }
        int imports=(int)stream.Position;
        foreach(int word in new[]{0,0,1,0,0,2,0})w.Write(word);
        int exports=(int)stream.Position,end=exports+(suffix?80:48);
        foreach(int word in new[]{-1,0,0,3,2,0,0,0,4,end,1,suffix?1:0})w.Write(word);
        if(suffix){w.Write(2);w.Write(11);w.Write(17);w.Write(new byte[20]);}
        w.Write(1357);
        stream.Position=0;w.Write(PackageVersion.Tag);w.Write(75<<16|727);w.Write(start);w.Write(end);w.Write(wide?-folder.Length/2:folder.Length);w.Write(folder);w.Write(0);
        foreach(int word in new[]{4,start,1,exports,1,imports,end})w.Write(word);
        stream.Position=s+48;w.Write(1);w.Write(1);w.Write(4);w.Write(0);w.Write(0);w.Write(0);
        return stream.ToArray();
    }
    static void Variant727() {
        foreach(bool suffix in new[]{false,true})foreach(bool wide in new[]{false,true}) {
            var raw=Fixture727(suffix,wide);var layout=new Tables727();var h=layout.ReadHeader(raw);
            var table=PackageTable.Open("Sample.pkg",raw);
            Require(PackageTable.Open("UnusedPhysical.pkg",Change(raw,8,0)).Exports.SequenceEqual(table.Exports),
                "Zero physical field when no directory or compression");
            Reject(()=>PackageTable.Open("bad",Change(Change(raw,8,0),h.SummaryOffset+72,2)),"Null physical address with compression");
            Require(table.Exports is [{Kind:"Surface",Name:"Panel_1",Bytes:4}] && table.Imports.Length==1,"727 names/imports/exports suffix and UTF16");
            Require(table.Exports[0].Sha256==PackageTable.Hash(BitConverter.GetBytes(1357)),"727 payload provenance");
            if(!suffix && !wide) {
                int directory=h.SummaryOffset+80,length=raw.Length-h.TableStart;
                Require(length<239,"727 synthetic literal fits");
                using var packed=new MemoryStream();using var writer=new BinaryWriter(packed);
                writer.Write(raw,0,directory);writer.Write(h.TableStart);writer.Write(length);writer.Write(h.TableStart+16);writer.Write(length+28);
                writer.Write(raw,directory,h.TableStart-directory);
                foreach(int word in new[]{unchecked((int)PackageVersion.Tag),131072,length+4,length,length+4,length})writer.Write(word);
                writer.Write((byte)(length+17));writer.Write(raw,h.TableStart,length);writer.Write(new byte[]{17,0,0});
                var compressed=packed.ToArray();
                compressed=Change(Change(Change(compressed,8,h.TableStart+16),directory-8,2),directory-4,1);
                var decoded=PackageTable.Open("Compressed.pkg",compressed);
                Require(table.Exports.SequenceEqual(decoded.Exports),"727 LZO directory with variable summary trailer");
                Reject(()=>PackageTable.Open("bad",compressed[..^1]),"727 truncated compressed data");
                Reject(()=>PackageTable.Open("bad",Change(compressed,directory+8,0)),"727 invalid physical chunk extent");
            }
            int s=h.SummaryOffset,e=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(s+12));
            foreach(int at in new[]{e,e+4,e+8,e+12,e+20,e+32,e+36,e+40,e+44,s+4,s+20,s+24})
                Reject(()=>PackageTable.Open("bad",Change(raw,at,int.MaxValue)),"727 invalid reference/bounds/suffix "+at);
            Reject(()=>PackageTable.Open("bad",Change(raw,4,76<<16|727)),"727 adjacent licensee");
            for(int cut=0;cut<raw.Length;cut++)Reject(()=>PackageTable.Open("short",raw[..cut]),"727 truncation");
        }
    }
}
