using helengine.demake.unreal3;
using System.Buffers.Binary;
using System.Text.Json;

internal static partial class Program {
    internal static int DelegateRealControls536(string queryFile,string outputFile) {
        try {
            if(File.Exists(outputFile))throw new InvalidDataException("Choose a new private report.");
            var queries=JsonSerializer.Deserialize<RealDefaultControlQuery[]>(File.ReadAllText(queryFile))??throw new InvalidDataException("No queries.");
            var rows=new List<object>();int rejected=0;
            IEnumerable<ScriptExpression536> All(IEnumerable<ScriptExpression536> nodes){foreach(var node in nodes){yield return node;foreach(var child in All(node.Children))yield return child;}}
            foreach(var query in queries) {
                var package=new PropertyPackage(query.File,PackageFiles.Read(query.File));var routine=ScriptReflection536Reader.Read(package,query.Id);
                var parsed=ScriptExpression536Reader.Read(package,query.Id);var calls=All(parsed).Where(x=>x.Kind=="DelegateFunction").ToArray();
                if(calls.Length==0)throw new InvalidDataException("No demonstrated calls.");
                var first=calls[0];int at=first.Offset-routine.ScriptOffset;byte[] original=routine.Script.ToArray();
                var variants=new List<(string Label,byte[] Data)>();
                foreach(byte locality in new byte[]{1,2}){var data=original.ToArray();data[at+1]=locality;variants.Add(("locality-"+locality,data));}
                foreach(int field in new[]{0,-1,package.Table.Exports.Length+1,query.Id}){var data=original.ToArray();BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at+2),field);variants.Add(("field-"+field,data));}
                var name=original.ToArray();BinaryPrimitives.WriteInt32LittleEndian(name.AsSpan(at+6),package.Names.Count);variants.Add(("name-index-out-of-range",name));
                var number=original.ToArray();BinaryPrimitives.WriteInt32LittleEndian(number.AsSpan(at+10),-1);variants.Add(("name-number-negative",number));
                var term=original.ToArray();term[first.End-routine.ScriptOffset-1]=0x15;variants.Add(("wrong-call-terminator",term));
                var controls=new List<object>();
                foreach(var variant in variants) {
                    variant.Data.CopyTo(package.RawBytes,routine.ScriptOffset);string diagnostic=null;
                    try{ScriptExpression536Reader.Read(package,query.Id);}catch(InvalidDataException ex){diagnostic=ex.Message;}
                    finally{original.CopyTo(package.RawBytes,routine.ScriptOffset);}
                    if(diagnostic==null)throw new InvalidDataException("Control accepted: "+variant.Label);
                    rejected++;controls.Add(new{variant.Label,outcome="rejected",controlSha256=PackageTable.Hash(variant.Data),diagnostic});
                }
                rows.Add(new{query.File,query.Id,package.Version,package.Table.Sha256,package.Table.ExpandedSha256,routine.ScriptOffset,routine.DeclaredScriptBytes,
                    originalScriptSha256=PackageTable.Hash(original),calls=calls.Select(c=>new{c.Offset,c.End,c.DelegateIsLocal,c.Name,c.Reference,
                        field=package.Table.Exports[c.Reference!.Index-1],arguments=c.Children.Select(a=>new{a.Offset,a.End,a.Kind,a.Reference,a.Integer})}),controls,
                    note="Only a private expanded in-memory buffer was mutated and restored. No package file was changed."});
            }
            File.WriteAllText(outputFile,JsonSerializer.Serialize(new{baselines=rows.Count,rejectedControls=rejected,rows},new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"REAL_DELEGATE_CONTROLS PASS baselines={rows.Count} rejected={rejected} report={outputFile}");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    internal static void DelegateCallTests536() {
        string[] names=["None","OnSelection"];
        ScriptExpression536[] Read(byte[] data)=>ScriptExpression536Reader.ReadPayload(data,names,1,2,100);
        byte[] call=[0x42,0,1,0,0,0,1,0,0,0,0,0,0,0,0x17,0x25,0x26,0x16,0x53];
        var node=Read(call)[0];
        Require(node.Kind=="DelegateFunction"&&node.DelegateIsLocal==0&&node.Reference.Index==1&&node.Name==new NativeName(1,0,"OnSelection"),"536 nonlocal delegate preserves field reference, exact FName and locality byte");
        Require(node.Offset==100&&node.End==118&&node.Children.Select(x=>x.Kind).SequenceEqual(new[]{"Self","IntZero","IntOne"}),"Delegate argument order and expression extent");
        for(int length=1;length<call.Length;length++)Reject(()=>Read(call[..length]),"Truncated delegate call rejects");
        foreach(byte local in new byte[]{1,2,255}){var bad=call.ToArray();bad[1]=local;Reject(()=>Read(bad),"Undemonstrated locality byte rejects");}
        foreach(int field in new[]{0,-1,-2,3}){var bad=call.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(2),field);Reject(()=>Read(bad),"Missing, imported or invalid delegate field rejects");}
        var wrongName=call.ToArray();wrongName[6]=2;Reject(()=>Read(wrongName),"Delegate FName index bounds");
        var wrongNumber=call.ToArray();wrongNumber[10]=255;wrongNumber[11]=255;wrongNumber[12]=255;wrongNumber[13]=255;Reject(()=>Read(wrongNumber),"Negative FName number rejects");
        var unknown=call.ToArray();unknown[14]=0x59;Reject(()=>Read(unknown),"Unknown argument stays opaque");
        var terminator=call.ToArray();terminator[17]=0x15;Reject(()=>Read(terminator),"EndParameterValue cannot replace call-argument terminator");
        var noArgs=Read([0x42,0,2,0,0,0,1,0,0,0,0,0,0,0,0x16,0x53])[0];
        Require(noArgs.Children.Length==0&&noArgs.End==115,"Zero-argument delegate call has independent terminator");
    }
}
