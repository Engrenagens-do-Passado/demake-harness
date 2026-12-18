using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static partial class Program {
    static byte[] ExtendedPackage(int version,int licensee,bool hasGroups,int generations=1) {
        var basic=ObjectPackage(generations,21,"None",false,576);
        int oldHeader=BinaryPrimitives.ReadInt32LittleEndian(basic.AsSpan(29));
        int shift=hasGroups ? 48 : 16;
        byte[] bytes=new byte[basic.Length+shift];
        basic.AsSpan(0,69).CopyTo(bytes);
        basic.AsSpan(69).CopyTo(bytes.AsSpan(85));
        basic.AsSpan(oldHeader).CopyTo(bytes.AsSpan(oldHeader+shift));
        void Set(int at,int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at),value);
        Set(4,version | licensee<<16);
        foreach(int at in new[]{8,29,37,45,49}) Set(at,BinaryPrimitives.ReadInt32LittleEndian(basic.AsSpan(at))+shift);
        int position=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(37));
        Set(position+36,position+68);
        Set(89+12*(generations-1),1);
        Set(93+12*(generations-1),4);
        if (hasGroups) {
            int at=oldHeader+16;
            foreach(int n in new[]{1,64,64,7,5,1,1,0}) { Set(at,n); at+=4; }
        }
        return bytes;
    }

    static void Extended() {
        foreach(var (version,licensee,groups) in new[]{(631,19,false),(737,22,false),(740,26,true),(801,30,true),(887,41,true)})
        foreach(int gen in new[]{1,2}) {
            var data=ExtendedPackage(version,licensee,groups,gen);
            var table=PackageTable.Open("Sample.pkg",data);
            Require(table.Exports is [{Kind:"Texture2D",Name:"PaintedGlass",Bytes:4}] &&
                table.Exports[0].Sha256==PackageTable.Hash(BitConverter.GetBytes(2468)),"Extended summary, matching tables");
            Reject(()=>PackageTable.Open("bad",Change(data,4,(licensee+1)<<16 | version)),"Reject unverified licensee");
            Reject(()=>PackageTable.Open("bad",Change(data,85,int.MaxValue)),"Bad generation count");
            Reject(()=>PackageTable.Open("bad",Change(data,89+12*(gen-1),2)),"Generation export mismatch");
            Reject(()=>PackageTable.Open("bad",Change(data,93+12*(gen-1),8)),"Generation name mismatch");
            Reject(()=>PackageTable.Open("bad",data[..^1]),"Short export");
            int end=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(29));
            if(groups) {
                Reject(()=>PackageTable.Open("bad",Change(data,end-32,-1)),"Negative allocation count");
                Reject(()=>PackageTable.Open("bad",Change(data,end-32,0)),"Unconsumed allocation directory");
                Reject(()=>PackageTable.Open("bad",Change(data,end-8,int.MaxValue)),"Unbounded allocation extent");
                Reject(()=>PackageTable.Open("bad",Change(data,end-4,-1)),"Invalid allocation reference");
                Reject(()=>PackageTable.Open("bad",Change(data,end-4,1)),"Reference beyond the last export");
            }
        }
    }
}
