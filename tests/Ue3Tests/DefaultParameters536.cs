using helengine.demake.unreal3;
using System.Buffers.Binary;
using System.Text.Json;

internal static partial class Program {
    internal static void DefaultParameterTests536() {
        string[] names=["None","Synthetic"];
        ScriptExpression536[] Read(byte[] data) => ScriptExpression536Reader.ReadPayload(data,names,1,2,1000);
        byte[] original=[0x49,3,0,0x1f,0,0x15,0x0b,0x49,2,0,0x28,0x15,0x53];
        var result=Read(original);
        Require(result.Length==4&&result[0].Kind=="DefaultParameterValue"&&result[0].DefaultValueBytes==3,"Counted first default parameter");
        Require(result[0].Offset==1000&&result[0].End==1006&&result[0].Children[0].Kind=="StringConst"&&result[0].Children[0].Text=="","Empty string is a two-byte StringConst expression");
        Require(result[0].Children[1].Opcode==0x15&&result[0].Children[1].Offset==1005&&result[0].Children[1].End==1006,"EndParameterValue included exactly in declared extent");
        Require(result[1].Kind=="Nothing"&&result[2].DefaultValueBytes==2&&result[2].Children[0].Kind=="False"&&result[^1].Kind=="EndOfScript","Following separator, second default and function suffix remain distinct");
        for(int length=1;length<original.Length;length++)Reject(()=>Read(original[..length]),"Truncated default expressions and function boundary");
        foreach(byte[] bad in new[]{
            new byte[]{0x49,0,0,0x28,0x15,0x53},new byte[]{0x49,1,0,0x28,0x15,0x53},new byte[]{0x49,255,255,0x28,0x15,0x53},
            new byte[]{0x49,2,0,0x28,0x16,0x53},new byte[]{0x49,2,0,0x28,0x53},new byte[]{0x49,3,0,0x28,0x15,0x0b,0x53},
            new byte[]{0x49,2,0,0x1d,1,0,0,0,0x15,0x53},new byte[]{0x15,0x53},new byte[]{0x49,2,0,0x59,0x15,0x53}
        }) Reject(()=>Read(bad),"Default count/terminator/surplus/unknown expression must not cross its declared subregion");
        var exactInt=Read([0x49,6,0,0x1d,7,0,0,0,0x15,0x53]);
        Require(exactInt[0].Children[0].Integer==7&&exactInt[0].End==1009,"A larger typed default remains bounded independently of type");
    }
    internal sealed record RealDefaultControlQuery(string File,int Id);
    internal static int DefaultParameterRealControls536(string queryFile,string outputFile) {
        try {
            if(File.Exists(outputFile))throw new InvalidDataException("Choose a new private report.");
            var queries=JsonSerializer.Deserialize<RealDefaultControlQuery[]>(File.ReadAllText(queryFile))??throw new InvalidDataException("No control queries.");
            var rows=new List<object>();int rejects=0;
            foreach(var query in queries){
                var package=new PropertyPackage(query.File,PackageFiles.Read(query.File));var routine=ScriptReflection536Reader.Read(package,query.Id);
                var baseline=ScriptExpression536Reader.Read(package,query.Id);var first=baseline[0];
                if(first.Kind!="DefaultParameterValue"||first.Offset!=routine.ScriptOffset)throw new InvalidDataException("Selected function has no leading demonstrated default.");
                byte[] source=routine.Script.ToArray();int terminal=first.Children[1].Offset-routine.ScriptOffset;
                var variants=new List<(string Label,byte[] Data)>();
                foreach(ushort length in new ushort[]{0,1,ushort.MaxValue,(ushort)(first.DefaultValueBytes.Value+1)}){
                    var data=source.ToArray();BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(1),length);variants.Add(("declared-length-"+length,data));
                }
                var wrongTerm=source.ToArray();wrongTerm[terminal]=0x16;variants.Add(("wrong-terminator",wrongTerm));
                variants.Add(("truncated-first-default",source[..terminal]));
                var unknown=source.ToArray();unknown[3]=0x59;variants.Add(("unknown-default-expression",unknown));
                var crosses=source.ToArray();crosses[3]=0x1d;variants.Add(("expression-crosses-default-boundary",crosses));
                var controls=new List<object>();
                foreach(var variant in variants){
                    string diagnostic=null;
                    try{ScriptExpression536Reader.ReadPayload(variant.Data,package.Names.ToArray(),package.Table.Imports.Length,package.Table.Exports.Length,routine.ScriptOffset);}
                    catch(InvalidDataException ex){diagnostic=ex.Message;}
                    if(diagnostic==null)throw new InvalidDataException("Negative control was accepted: "+variant.Label);
                    rejects++;controls.Add(new{variant.Label,outcome="rejected",controlSha256=PackageTable.Hash(variant.Data),diagnostic});
                }
                rows.Add(new{query.File,query.Id,package.Version,package.Table.Sha256,package.Table.ExpandedSha256,routine.ScriptOffset,routine.DeclaredScriptBytes,
                    originalScriptSha256=PackageTable.Hash(source),defaultBytes=first.DefaultValueBytes,defaultExpression=first.Children[0].Kind,
                    controls,note="Generated in-memory controls only; source package and original byte array remain unmodified."});
            }
            File.WriteAllText(outputFile,JsonSerializer.Serialize(new{baselines=rows.Count,rejectedControls=rejects,rows},new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"REAL_DEFAULT_CONTROLS PASS baselines={rows.Count} rejected={rejects} report={outputFile}");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
