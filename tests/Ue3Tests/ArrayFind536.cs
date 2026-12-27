using helengine.demake.unreal3;
using System.Buffers.Binary;
using System.Text.Json;

internal static partial class Program {
    internal static int ArrayFindRealStudy536(string queryFile,string outputFile) {
        try {
            if(File.Exists(outputFile))throw new InvalidDataException("Choose a new private report.");
            var queries=JsonSerializer.Deserialize<RealDefaultControlQuery[]>(File.ReadAllText(queryFile))??throw new InvalidDataException("No queries.");
            var rows=new List<object>();int complete=0,rejected=0;
            IEnumerable<ScriptExpression536> All(IEnumerable<ScriptExpression536> nodes){foreach(var node in nodes){yield return node;foreach(var child in All(node.Children))yield return child;}}
            foreach(var query in queries) {
                var package=new PropertyPackage(query.File,PackageFiles.Read(query.File));var routine=ScriptReflection536Reader.Read(package,query.Id);
                var target=package.Table.Exports[query.Id-1];var methods=new List<object>();
                foreach(var method in package.Table.Exports.Where(e=>e.Kind=="Function"&&e.Parent==target.Parent)) {
                    var reflected=ScriptReflection536Reader.Read(package,method.Id);var expressions=ScriptExpression536Reader.Read(package,method.Id);complete++;
                    methods.Add(new{method.Id,method.Kind,method.Name,path=package.Table.ObjectPath(method.Id),method.Sha256,
                        reflected.ScriptOffset,reflected.DeclaredScriptBytes,scriptSha256=PackageTable.Hash(reflected.Script.Span),expressions});
                }
                var parsed=ScriptExpression536Reader.Read(package,query.Id);var lookup=All(parsed).Single(x=>x.Opcode==0x46);
                int at=lookup.Offset-routine.ScriptOffset,arrayAt=lookup.Children[0].Offset-routine.ScriptOffset,valueAt=lookup.Children[1].Offset-routine.ScriptOffset;
                int countAt=lookup.Children[0].End-routine.ScriptOffset;byte[] original=routine.Script.ToArray();
                var variants=new List<(string Label,byte[] Data)>();
                void ChangeByte(string label,int offset,byte value){var data=original.ToArray();data[offset]=value;variants.Add((label,data));}
                void ChangeInt(string label,int offset,int value){var data=original.ToArray();BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset),value);variants.Add((label,data));}
                foreach(ushort count in new ushort[]{0,1,4,6,ushort.MaxValue}){var data=original.ToArray();BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(countAt),count);variants.Add(("value-byte-count-"+count,data));}
                foreach(int value in new[]{0,-1,package.Table.Exports.Length+1,query.Id})ChangeInt("array-field-"+value,arrayAt+1,value);
                foreach(int value in new[]{0,-1,package.Table.Exports.Length+1,lookup.Children[0].Reference!.Index})ChangeInt("value-field-"+value,valueAt+1,value);
                ChangeByte("local-array-form",arrayAt,0x00);ChangeByte("instance-value-form",valueAt,0x01);
                ChangeByte("nearby-unsupported-operator",at,0x47);ChangeByte("unknown-value-expression",valueAt,0x59);
                ChangeByte("unexpected-call-terminator",lookup.End-routine.ScriptOffset,0x16);
                ChangeByte("different-value-grammar",valueAt,0x1f);
                var controls=new List<object>();
                foreach(var variant in variants) {
                    variant.Data.CopyTo(package.RawBytes,routine.ScriptOffset);string diagnostic=null;
                    try{ScriptExpression536Reader.Read(package,query.Id);}catch(InvalidDataException ex){diagnostic=ex.Message;}
                    finally{original.CopyTo(package.RawBytes,routine.ScriptOffset);}
                    if(diagnostic==null)throw new InvalidDataException("Control accepted: "+variant.Label);
                    rejected++;controls.Add(new{variant.Label,outcome="rejected",controlSha256=PackageTable.Hash(variant.Data),diagnostic});
                }
                rows.Add(new{query.File,query.Id,package.Version,package.Table.Sha256,package.Table.ExpandedSha256,routine.ScriptOffset,routine.DeclaredScriptBytes,
                    originalScriptSha256=PackageTable.Hash(original),lookup,
                    arrayDeclaration=package.Table.Exports[lookup.Children[0].Reference!.Index-1],
                    nestedDeclarations=package.Table.Exports.Where(e=>e.Parent==lookup.Children[0].Reference!.Index),
                    valueDeclaration=package.Table.Exports[lookup.Children[1].Reference!.Index-1],methods,controls,
                    semantics="Structure only; equality, search order, duplicate handling and absence result are not inferred from the package.",
                    note="Only a private expanded in-memory buffer was mutated and restored. No package file was changed."});
            }
            File.WriteAllText(outputFile,JsonSerializer.Serialize(new{baselines=rows.Count,completeMethods=complete,rejectedControls=rejected,rows},new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"REAL_ARRAY_FIND_STUDY PASS baselines={rows.Count} completeMethods={complete} rejected={rejected} report={outputFile}");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    internal static void ArrayFindTests536() {
        string[] names=["None"];
        ScriptExpression536[] Read(byte[] data)=>ScriptExpression536Reader.ReadPayload(data,names,1,2,100);
        byte[] script=[0x04,0x46,1,1,0,0,0,5,0,0,2,0,0,0,0x04,0x3a,2,0,0,0,0x53];
        var parsed=Read(script);var node=parsed[0].Children[0];
        Require(parsed.Length==3&&node.Kind=="DynamicArrayFind"&&node.Opcode==0x46&&node.SkipBytes==5,"Array-find retains numeric token and counted value-expression extent");
        Require(node.Offset==101&&node.End==114&&node.Children[0].Reference.Index==1&&node.Children[1].Reference.Index==2,"Array and search references, order and absolute offsets preserved");
        Require(parsed[1].Offset==114&&parsed[1].Kind=="Return"&&parsed[^1].End==121,"No call terminator is consumed before the following return");
        for(int length=1;length<script.Length;length++)Reject(()=>Read(script[..length]),"Truncated array-find, return or function boundary rejects");
        foreach(ushort extent in new ushort[]{0,1,4,6,ushort.MaxValue}){var bad=script.ToArray();BinaryPrimitives.WriteUInt16LittleEndian(bad.AsSpan(7),extent);Reject(()=>Read(bad),"Array-find count must exactly bound the value expression");}
        foreach(int reference in new[]{-2,3})foreach(int offset in new[]{3,10}){var bad=script.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(offset),reference);Reject(()=>Read(bad),"Array-find native reference bounds");}
        var otherArray=script.ToArray();otherArray[2]=0;Reject(()=>Read(otherArray),"Undemonstrated local-array operand form rejects");
        var otherSearch=script.ToArray();otherSearch[9]=1;Reject(()=>Read(otherSearch),"Undemonstrated instance-value operand form rejects");
        var unknownSearch=script.ToArray();unknownSearch[9]=0x59;Reject(()=>Read(unknownSearch),"Unknown search expression remains opaque");
        var otherOperator=script.ToArray();otherOperator[1]=0x47;Reject(()=>Read(otherOperator),"Nearby array-find-struct token remains unsupported");
        var surplus=script[..14].Concat(new byte[]{0x16}).Concat(script[14..]).ToArray();Reject(()=>Read(surplus),"Unexpected argument terminator is not consumed or skipped");
        var crossing=script.ToArray();crossing[9]=0x1f;Reject(()=>Read(crossing),"Search grammar and declared operand region remain independent");
    }
}
