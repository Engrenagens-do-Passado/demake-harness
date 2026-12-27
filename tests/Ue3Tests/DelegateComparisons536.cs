using helengine.demake.unreal3;
using System.Buffers.Binary;
using System.Text.Json;

internal static partial class Program {
    internal static int DelegateComparisonRealControls536(string queryFile,string outputFile) {
        try {
            if(File.Exists(outputFile))throw new InvalidDataException("Choose a new private report.");
            var queries=JsonSerializer.Deserialize<RealDefaultControlQuery[]>(File.ReadAllText(queryFile))??throw new InvalidDataException("No queries.");
            var rows=new List<object>();int rejected=0;
            IEnumerable<ScriptExpression536> All(IEnumerable<ScriptExpression536> nodes){foreach(var node in nodes){yield return node;foreach(var child in All(node.Children))yield return child;}}
            foreach(var query in queries) {
                var package=new PropertyPackage(query.File,PackageFiles.Read(query.File));var routine=ScriptReflection536Reader.Read(package,query.Id);
                var parsed=ScriptExpression536Reader.Read(package,query.Id);var conditional=All(parsed).Single(x=>x.Kind=="Conditional"&&x.Children[0].Opcode==0x3c);
                var comparison=conditional.Children[0];var instance=conditional.Children[2];
                int at=comparison.Offset-routine.ScriptOffset;int rhs=comparison.Children[1].Offset-routine.ScriptOffset;
                int instanceAt=instance.Offset-routine.ScriptOffset;byte[] original=routine.Script.ToArray();
                var variants=new List<(string Label,byte[] Data)>();
                void ChangeByte(string label,int offset,byte value){var data=original.ToArray();data[offset]=value;variants.Add((label,data));}
                void ChangeInt(string label,int offset,int value){var data=original.ToArray();BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset),value);variants.Add((label,data));}
                ChangeByte("nearby-unverified-operator",at,0x3b);
                ChangeByte("unverified-left-operand-kind",at+1,0x01);
                ChangeByte("unverified-right-operand",rhs,0x25);
                ChangeByte("wrong-comparison-terminator",comparison.End-routine.ScriptOffset-1,0x15);
                foreach(int field in new[]{0,-1,package.Table.Exports.Length+1,query.Id})ChangeInt("field-"+field,at+2,field);
                ChangeByte("wrong-true-arm-extent",comparison.End-routine.ScriptOffset,4);
                ChangeByte("wrong-false-arm-extent",conditional.Children[1].End-routine.ScriptOffset,8);
                ChangeInt("instance-delegate-name-index-out-of-range",instanceAt+1,package.Names.Count);
                ChangeInt("instance-delegate-name-number-negative",instanceAt+5,-1);
                ChangeByte("unknown-instance-delegate-form",instanceAt,0x4c);
                var controls=new List<object>();
                foreach(var variant in variants) {
                    variant.Data.CopyTo(package.RawBytes,routine.ScriptOffset);string diagnostic=null;
                    try{ScriptExpression536Reader.Read(package,query.Id);}catch(InvalidDataException ex){diagnostic=ex.Message;}
                    finally{original.CopyTo(package.RawBytes,routine.ScriptOffset);}
                    if(diagnostic==null)throw new InvalidDataException("Control accepted: "+variant.Label);
                    rejected++;controls.Add(new{variant.Label,outcome="rejected",controlSha256=PackageTable.Hash(variant.Data),diagnostic});
                }
                rows.Add(new{query.File,query.Id,package.Version,package.Table.Sha256,package.Table.ExpandedSha256,routine.ScriptOffset,routine.DeclaredScriptBytes,
                    originalScriptSha256=PackageTable.Hash(original),comparison,conditional.TrueSkip,conditional.FalseSkip,instance,
                    field=package.Table.Exports[comparison.Children[0].Reference!.Index-1],controls,
                    polarity="Unknown: package data proves structure and branches, not equality versus inequality semantics.",
                    note="Only a private expanded in-memory buffer was mutated and restored. No package file was changed."});
            }
            File.WriteAllText(outputFile,JsonSerializer.Serialize(new{baselines=rows.Count,rejectedControls=rejected,rows},new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"REAL_DELEGATE_COMPARISON_CONTROLS PASS baselines={rows.Count} rejected={rejected} report={outputFile}");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    internal static void DelegateComparisonTests536() {
        string[] names=["None","OnClosed"];
        ScriptExpression536[] Read(byte[] data)=>ScriptExpression536Reader.ReadPayload(data,names,1,2,100);
        byte[] expression=[0x45,0x3c,0,1,0,0,0,0x3f,0x16,5,0,0,1,0,0,0,9,0,0x4b,1,0,0,0,0,0,0,0,0x53];
        var node=Read(expression)[0];
        Require(node.Kind=="Conditional"&&node.Offset==100&&node.End==127&&node.TrueSkip==5&&node.FalseSkip==9,"Conditional delegate arm extents verified independently");
        Require(node.Children[0].Kind=="DelegateCompare"&&node.Children[0].Opcode==0x3c&&node.Children[0].Children[0].Reference.Index==1&&node.Children[0].Children[1].Opcode==0x3f,"Comparison keeps numeric opcode and both observed operands without equality polarity");
        Require(node.Children[1].Kind=="LocalVariable"&&node.Children[2].Kind=="InstanceDelegate"&&node.Children[2].Name==new NativeName(1,0,"OnClosed"),"Both conditional arms and exact instance-delegate FName retained");
        for(int length=1;length<expression.Length;length++)Reject(()=>Read(expression[..length]),"Truncated comparison, conditional and function reject");
        foreach(int index in new[]{8,9,16}){var bad=expression.ToArray();bad[index]=0;Reject(()=>Read(bad),"Comparison terminator or arm boundary mismatch");}
        var otherOperator=expression.ToArray();otherOperator[1]=0x3b;Reject(()=>Read(otherOperator),"Nearby delegate operator remains unsupported");
        var otherLiteral=expression.ToArray();otherLiteral[7]=0x25;Reject(()=>Read(otherLiteral),"Undemonstrated comparison literal rejects");
        var otherVariable=expression.ToArray();otherVariable[2]=0x01;Reject(()=>Read(otherVariable),"Undemonstrated comparison variable kind rejects");
        var badReference=expression.ToArray();badReference[3]=3;Reject(()=>Read(badReference),"Comparison reference bounds");
        var badName=expression.ToArray();badName[19]=2;Reject(()=>Read(badName),"Instance delegate FName index bounds");
        var badNumber=expression.ToArray();BinaryPrimitives.WriteInt32LittleEndian(badNumber.AsSpan(23),-1);Reject(()=>Read(badNumber),"Instance delegate FName number bounds");
    }
}
