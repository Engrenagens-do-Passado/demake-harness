using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static partial class Program {
    internal static void OperatorAliasTests536() {
        string[] names=["None","Handler","Other","==","!="];
        var exportName=new NativeName(1,0,"Handler"); var alias=new NativeName(3,0,"==");
        var confirmation=new ConfirmedOperatorIdentity(exportName,alias,154);
        byte[] Fixture(uint flags=0x23401,ushort native=154,int friendly=3) {
            var bytes=ReflectionFixture("Function",[0x0b,0x53],flags);
            int footer=bytes.Length-15;BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(footer),native);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(bytes.Length-8),friendly);return bytes;
        }
        ReflectedScript536 Read(byte[] data,ConfirmedOperatorIdentity identity=null) =>
            ScriptReflection536Reader.ReadPayload(data,names,1,"Function",0,exportName,1,2,identity);
        var source=Fixture();
        Reject(()=>Read(source),"Operator alias remains rejected by default");
        var result=Read(source,confirmation);
        Require(result.NativeFlag==true&&result.NativeIndex==154&&result.Flags==0x23401&&result.FriendlyName==alias,"Explicit operator confirmation preserves raw fields");
        Require(result.Script.Span.SequenceEqual(new byte[]{0x0b,0x53}),"Operator stub remains code bytes, not an invented implementation");
        Reject(()=>Read(source,confirmation with{NativeIndex=155}),"Wrong confirmed intrinsic index");
        Reject(()=>Read(source,confirmation with{ExportName=new(2,0,"Other")}),"Wrong confirmed export identity");
        Reject(()=>Read(source,confirmation with{FriendlyName=new(4,0,"!=")}),"Wrong confirmed alias identity");
        Reject(()=>Read(source,confirmation with{FriendlyName=new(3,0,"forged")}),"Wrong rendered alias cannot mask native FName");
        Reject(()=>Read(Fixture(0x22401),confirmation),"Alias cannot bypass absent operator flag");
        Reject(()=>Read(Fixture(0x23001),confirmation),"Alias cannot bypass absent native flag");
        Reject(()=>Read(Fixture(native:0),confirmation),"Zero native index has no confirmed intrinsic mapping");
        Reject(()=>Read(Fixture(friendly:1),confirmation with{FriendlyName=exportName}),"Unnecessary alias assertion is not silently ignored");
        Reject(()=>Read(source.Concat(new byte[]{0}).ToArray(),confirmation),"Alias does not bypass trailing bytes");
        var bad=source.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(12),1);Reject(()=>Read(bad,confirmation),"Alias does not bypass Super mismatch");
        bad=source.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(16),3);Reject(()=>Read(bad,confirmation),"Alias does not bypass reference bounds");
        Reject(()=>ScriptReflection536Reader.ReadPayload(ReflectionFixture("State",[]),names,1,"State",0,exportName,1,2,confirmation),"Alias is inapplicable to State");
        var inequality=Read(Fixture(native:155,friendly:4),confirmation with{NativeIndex=155,FriendlyName=new(4,0,"!=")});
        Require(inequality.NativeIndex==155&&inequality.FriendlyName.Text=="!=","Independent exact inequality declaration confirmation");
    }
}
