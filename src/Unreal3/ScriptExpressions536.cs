using System.Buffers.Binary;

namespace helengine.demake.unreal3;

public sealed record ScriptExpression536(int Offset, int End, byte Opcode, string Kind, NativeName? Name,
    NativeObjectReference? Reference, int? Integer, ScriptExpression536[] Children) {
    public int? JumpTarget { get; init; }
    public int? SkipBytes { get; init; }
    public ushort? ContextType { get; init; }
    public NativeObjectReference? Struct { get; init; }
    public byte? IsCopy { get; init; }
    public byte? IsModification { get; init; }
    public byte? CastCode { get; init; }
    public int? IntrinsicIndex { get; init; }
    public int? FloatBits { get; init; }
    /// <summary>The three serialized IEEE 754 words in the package coordinate system.</summary>
    public int[]? VectorBits { get; init; }
    public string? Text { get; init; }
    public ushort? TrueSkip { get; init; }
    public ushort? FalseSkip { get; init; }
    public ushort? DefaultValueBytes { get; init; }
    public byte? DelegateIsLocal { get; init; }
}

/// <summary>Small verified token subset for bounded 536/43 and 576/21 functions. Unknown opcodes fail without skipping.</summary>
public static class ScriptExpression536Reader {
    public static ScriptExpression536[] Read(PropertyPackage package, int exportId) => Read(package, exportId, null);
    public static ScriptExpression536[] Read(PropertyPackage package, int exportId, ConfirmedOperatorIdentity? confirmedOperator) {
        var routine=ScriptReflection536Reader.Read(package,exportId,confirmedOperator);
        if(routine.Kind!="Function")throw new InvalidDataException("Expression subset is verified only for Function.");
        bool Declared(int index, string kind, bool local) {
            if (index < 1 || index > package.Table.Exports.Length) return false;
            var item = package.Table.Exports[index-1];
            if (kind == "InterfaceClass")
                return item.Kind == "Class" && item.Super != 0 && package.Table.ObjectPath(item.Super) == "Core.Interface";
            if (item.Kind != kind) return false;
            if (kind == "Class") return true;
            return item.Parent == (local ? exportId : package.Table.Exports[exportId-1].Parent);
        }
        var parsed=ReadPayload(routine.Script,package.Names.ToArray(),package.Table.Imports.Length,package.Table.Exports.Length,routine.ScriptOffset,Declared,package.Version is (576,21,false));
        void Validate(ScriptExpression536 node) {
            if(node.Kind=="DynamicArrayRemove") {
                int target=node.Children[0].Reference!.Index;
                if(package.Table.Exports[target-1].Kind!="ArrayProperty")
                    throw new InvalidDataException("Unconfirmed array declaration for a 536 dynamic removal.");
            }
            if(node.Kind=="DynamicArrayFind") {
                int array=node.Children[0].Reference!.Index,value=node.Children[1].Reference!.Index;
                if(array<=0||value<=0||package.Table.Exports[array-1].Kind!="ArrayProperty"||package.Table.Exports[value-1].Kind!="StrProperty")
                    throw new InvalidDataException("Undemonstrated 536 array-find property declarations.");
            }
            if(node.Kind=="DelegateCompare") {
                int index=node.Children[0].Reference!.Index;
                if(index<=0||package.Table.Exports[index-1].Kind!="DelegateProperty")
                    throw new InvalidDataException("DelegateCompare operand is not a demonstrated DelegateProperty export.");
            }
            if(node.Kind=="DelegateFunction" && package.Table.Exports[node.Reference!.Index-1].Kind!="DelegateProperty")
                throw new InvalidDataException("DelegateFunction reference is not a declared DelegateProperty export.");
            foreach(var child in node.Children)Validate(child);
        }
        foreach(var node in parsed)Validate(node);
        return parsed;
    }
    internal static ScriptExpression536[] ReadPayload(ReadOnlyMemory<byte> data,string[] names,int imports,int exports,int baseOffset,Func<int,string,bool,bool>? declared=null,bool variant576=false) {
        int pos=0,limit=data.Length;
        void Need(int n){if(n<0||pos>limit-n)throw new InvalidDataException("Truncated expression at "+(baseOffset+pos));}
        int Word(){Need(4);int n=BinaryPrimitives.ReadInt32LittleEndian(data.Span[pos..]);pos+=4;return n;}
        ushort Short(){Need(2);ushort n=BinaryPrimitives.ReadUInt16LittleEndian(data.Span[pos..]);pos+=2;return n;}
        byte Byte(){Need(1);return data.Span[pos++];}
        NativeObjectReference Ref(){int n=Word();if(n < -imports || n > exports)throw new InvalidDataException("Expression object reference out of range.");return new(n);}
        NativeName Name(){Need(8);var bytes=data.Slice(pos,8).ToArray();pos+=8;return new(BinaryPrimitives.ReadInt32LittleEndian(bytes),BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)),LeTables.ReadName(names,bytes,0));}
        ScriptExpression536 Expression(int depth,bool parameter=false,bool iteratorSource=false){
            if(depth>128)throw new InvalidDataException("Expression nesting limit.");Need(1);int at=pos;byte op=data.Span[pos++];
            string kind;NativeName? name=null;NativeObjectReference? reference=null,structure=null;int? integer=null,jump=null,skip=null,intrinsic=null,floatBits=null;ushort? contextType=null,trueSkip=null,falseSkip=null,defaultBytes=null;byte? copy=null,modification=null,cast=null,delegateLocal=null;string? text=null;int[]? vectorBits=null;var children=new List<ScriptExpression536>();
            void Arguments(){while(true){Need(1);if(data.Span[pos]==0x16){pos++;break;}children.Add(Expression(depth+1,true));}}
            if(op>=0x60){
                kind="IntrinsicFunction";intrinsic=op>=0x70?op:((op-0x60)<<8)|Byte();Arguments();
            }else
            switch(op){
                case 0x1b:case 0x1c:
                    kind=op==0x1b?"VirtualFunction":"FinalFunction";
                    if(op==0x1b)name=Name();else reference=Ref();
                    Arguments();
                    break;
                case 0x00:kind="LocalVariable";reference=Ref();break;
                case 0x01:kind="InstanceVariable";reference=Ref();break;
                case 0x02:kind="DefaultVariable";reference=Ref();break;
                case 0x48:kind="OutVariable";reference=Ref();break;
                case 0x20:kind="ObjectConst";reference=Ref();break;
                case 0x21:kind="NameConst";name=Name();break;
                case 0x43:kind="DelegateProperty";name=Name();break;
                case 0x4b:kind="InstanceDelegate";name=Name();break;
                case 0x3f:kind="DelegateLiteral";break;
                case 0x3c:
                    kind="DelegateCompare";children.Add(Expression(depth+1));children.Add(Expression(depth+1));
                    bool boundField=children[0].Kind=="InstanceVariable"&&
                        declared?.Invoke(children[0].Reference!.Index,"DelegateProperty",false)==true;
                    if((children[0].Kind!="LocalVariable"&&!boundField)||children[1].Opcode!=0x3f)
                        throw new InvalidDataException("Undemonstrated operands for 536 delegate comparison0x3c.");
                    if(Byte()!=0x16)throw new InvalidDataException("Expected 0x16 after 536 delegate comparison operands.");
                    break;
                case 0x42:
                    kind="DelegateFunction";delegateLocal=Byte();
                    if(delegateLocal>1)throw new InvalidDataException("Unverified 536 delegate flag.");
                    reference=Ref();if(reference.Index<=0)throw new InvalidDataException("536 delegate call requires a demonstrated export property reference.");
                    if(delegateLocal==1&&declared?.Invoke(reference.Index,"DelegateProperty",true)!=true)
                        throw new InvalidDataException("Local delegate must belong to the current function.");
                    name=Name();Arguments();break;
                case 0x0f:case 0x14:case 0x44:
                    kind=op==0x0f?"Let":op==0x14?"LetBool":"LetDelegate";
                    children.Add(Expression(depth+1));children.Add(Expression(depth+1));break;
                case 0x06:case 0x07:
                    kind=op==0x06?"Jump":"JumpIfNot";jump=baseOffset+Short();
                    if(jump<baseOffset||jump>baseOffset+data.Length)throw new InvalidDataException("Jump outside script.");
                    if(op==0x07)children.Add(Expression(depth+1));break;
                case 0x05:kind="Switch";contextType=Short();children.Add(Expression(depth+1));break;
                case 0x0a:
                    int nextCase=Short();kind=nextCase==0xffff?"DefaultCase":"Case";
                    if(nextCase!=0xffff){jump=baseOffset+nextCase;if(jump<baseOffset||jump>=baseOffset+data.Length)throw new InvalidDataException("Case target outside script.");children.Add(Expression(depth+1));}break;
                case 0x18:kind="Skip";skip=Short();children.Add(Expression(depth+1));break;
                // Preserve the observed variant separately. Framing alone cannot establish runtime semantics.
                case 0x50 when variant576:case 0x19:case 0x12:
                    kind=op==0x19?"Context":op==0x50?"Context50":"ClassContext";children.Add(Expression(depth+1));skip=Short();contextType=Short();children.Add(Expression(depth+1));
                    if(!iteratorSource&&skip!=children[1].End-children[1].Offset)throw new InvalidDataException("Context skip differs from decoded operand extent.");break;
                case 0x35:
                    kind="StructMember";reference=Ref();structure=Ref();copy=Byte();modification=Byte();
                    if(copy>1||modification>1)throw new InvalidDataException("Unverified StructMember boolean fields.");
                    children.Add(Expression(depth+1));break;
                case 0x10:case 0x1a:
                    kind=op==0x10?"DynamicArrayElement":"ArrayElement";children.Add(Expression(depth+1));children.Add(Expression(depth+1));break;
                case 0x36:kind="DynamicArrayLength";children.Add(Expression(depth+1));break;
                case 0x40:
                    // Bounded to the observed array.Remove(0, array.Length) form.
                    kind="DynamicArrayRemove";
                    children.Add(Expression(depth+1));children.Add(Expression(depth+1));children.Add(Expression(depth+1));
                    if(children[0] is not {Kind:"OutVariable",Reference.Index:>0}||children[1].Kind!="IntZero"||
                        children[2] is not {Kind:"DynamicArrayLength",Children:[{Kind:"OutVariable"}]}||
                        children[2].Children[0].Reference!=children[0].Reference)
                        throw new InvalidDataException("Unverified dynamic array removal operands.");
                    break;
                case 0x46:
                    kind="DynamicArrayFind";children.Add(Expression(depth+1));skip=Short();
                    if(skip<1||skip>limit-pos)throw new InvalidDataException("Invalid 536 array-find operand extent.");
                    int arrayFindLimit=limit;limit=pos+skip.Value;
                    try {
                        children.Add(Expression(depth+1));
                        if(pos!=limit)throw new InvalidDataException("Unconsumed bytes in 536 array-find operand extent.");
                    } finally {limit=arrayFindLimit;}
                    if(children[0].Kind!="InstanceVariable"||children[1].Kind!="LocalVariable")
                        throw new InvalidDataException("Undemonstrated 536 array-find operand form.");
                    break;
                case 0x2d:kind="BoolVariable";children.Add(Expression(depth+1));break;
                case 0x2f when variant576&&depth==0:{
                    kind="Iterator";
                    var source=Expression(depth+1,iteratorSource:true);
                    children.Add(source);
                    int stop=Short();
                    if(stop<=pos||stop>=data.Length||data.Span[stop]!=0x30||data.Span[stop-1]!=0x31)
                        throw new InvalidDataException("Invalid 576 iterator end.");
                    if(source.Kind=="Context"){
                        if(source.Children[1].Kind!="FinalFunction"||source.SkipBytes!=baseOffset+stop-source.Children[1].Offset)
                            throw new InvalidDataException("Unverified 576 iterator context.");
                    }else if(source.Kind!="FinalFunction")throw new InvalidDataException("Unsupported 576 iterator source.");
                    jump=baseOffset+stop;
                    break;
                }
                case 0x31 when variant576&&depth==0:kind="IteratorNext";break;
                case 0x30 when variant576&&depth==0:kind="IteratorPop";break;
                case 0x2e:kind="DynamicCast";reference=Ref();children.Add(Expression(depth+1));break;
                case 0x32:case 0x33:
                    kind=op==0x32?"StructCompareEqual":"StructCompareNotEqual";reference=Ref();children.Add(Expression(depth+1));children.Add(Expression(depth+1));break;
                case 0x38:kind="PrimitiveCast";cast=Byte();children.Add(Expression(depth+1));break;
                case 0x52 when variant576:
                    kind="ObjectToInterfaceCast";reference=Ref();
                    if(reference.Index<=0||declared?.Invoke(reference.Index,"InterfaceClass",false)!=true)
                        throw new InvalidDataException("Expected a verified local interface class.");
                    children.Add(Expression(depth+1));break;
                case 0x51:kind="InterfaceContext";children.Add(Expression(depth+1));break;
                case 0x45:
                    kind="Conditional";children.Add(Expression(depth+1));trueSkip=Short();children.Add(Expression(depth+1));falseSkip=Short();children.Add(Expression(depth+1));
                    if(trueSkip!=children[1].End-children[1].Offset||falseSkip!=children[2].End-children[2].Offset)throw new InvalidDataException("Conditional skip differs from decoded 536 operand extent.");break;
                case 0x49:
                    kind="DefaultParameterValue";defaultBytes=Short();
                    if(defaultBytes<2||defaultBytes>limit-pos)throw new InvalidDataException("Invalid 536 default-parameter extent.");
                    int outerLimit=limit;limit=pos+defaultBytes.Value;
                    try {
                        children.Add(Expression(depth+1));int terminal=pos;
                        if(Byte()!=0x15)throw new InvalidDataException("Expected EndParameterValue0x15 inside declared default extent.");
                        children.Add(new(baseOffset+terminal,baseOffset+pos,0x15,"EndParameterValue",null,null,null,[]));
                        if(pos!=limit)throw new InvalidDataException("Unconsumed bytes in 536 default-parameter extent.");
                    } finally {limit=outerLimit;}
                    break;
                case 0x17:kind="Self";break;
                case 0x2a:kind="NoObject";break;
                case 0x13:
                    kind="MetaCast";reference=Ref();
                    if(declared?.Invoke(reference.Index,"Class",false)!=true)throw new InvalidDataException("Unverified class cast target.");
                    children.Add(Expression(depth+1));break;
                case 0x23:kind="VectorConst";vectorBits=[Word(),Word(),Word()];break;
                case 0x1e:kind="FloatConst";floatBits=Word();break;
                case 0x24:kind="ByteConst";integer=Byte();break;
                case 0x1f:
                    kind="StringConst";int stringStart=pos;while(Byte()!=0){}text=System.Text.Encoding.Latin1.GetString(data.Span.Slice(stringStart,pos-stringStart-1));break;
                case 0x04:kind="Return";children.Add(Expression(depth+1));break;
                case 0x3a:kind="ReturnNothing";reference=Ref();break;
                case 0x29:kind="NativeParameter";reference=Ref();break;
                case 0x0b:kind="Nothing";break;
                case 0x25:kind="IntZero";integer=0;break;
                case 0x26:kind="IntOne";integer=1;break;
                case 0x27:kind="True";integer=1;break;
                case 0x28:kind="False";integer=0;break;
                case 0x1d:kind="IntConst";integer=Word();break;
                case 0x2c:kind="IntConstByte";Need(1);integer=data.Span[pos++];break;
                case 0x4a:if(!parameter)throw new InvalidDataException("Empty parameter outside call.");kind="EmptyOptionalParameter";break;
                default:throw new InvalidDataException($"Unsupported opcode0x{op:x2} at {baseOffset+at}; remaining bytes stay opaque.");
            }
            return new(baseOffset+at,baseOffset+pos,op,kind,name,reference,integer,children.ToArray()) {
                JumpTarget=jump,SkipBytes=skip,ContextType=contextType,Struct=structure,IsCopy=copy,IsModification=modification,CastCode=cast,IntrinsicIndex=intrinsic,FloatBits=floatBits,VectorBits=vectorBits,Text=text,TrueSkip=trueSkip,FalseSkip=falseSkip,DefaultValueBytes=defaultBytes,DelegateIsLocal=delegateLocal
            };
        }
        var result=new List<ScriptExpression536>();
        while(pos<data.Length){
            if(data.Span[pos]==0x53){int at=pos++;if(pos!=data.Length)throw new InvalidDataException("Bytes after EndOfScript.");result.Add(new(baseOffset+at,baseOffset+pos,0x53,"EndOfScript",null,null,null,[]));
                var boundaries=result.Select(x=>x.Offset).ToHashSet();
                foreach(var node in result)if(node.JumpTarget.HasValue&&!boundaries.Contains(node.JumpTarget.Value))throw new InvalidDataException("Jump target is not a decoded statement boundary.");
                if(variant576){
                    var ends=new Stack<int>();
                    int? nextEnd=null;
                    foreach(var item in result){
                        if(item.Kind=="Iterator"){
                            int stop=item.JumpTarget!.Value;
                            if(ends.Count>0&&stop>=ends.Peek()-1)throw new InvalidDataException("Overlapping iterators.");
                            ends.Push(stop);
                        }else if(item.Kind=="IteratorNext"){
                            if(!ends.TryPeek(out int stop)||stop!=item.End)throw new InvalidDataException("Unpaired iterator step.");
                            nextEnd=item.End;
                        }else if(item.Kind=="IteratorPop"){
                            if(nextEnd!=item.Offset||!ends.TryPop(out int stop)||stop!=item.Offset)throw new InvalidDataException("Unpaired iterator pop.");
                        }
                    }
                    if(ends.Count!=0)throw new InvalidDataException("Missing iterator pop.");
                }
                return result.ToArray();}
            result.Add(Expression(0));
        }
        if(data.Length!=0)throw new InvalidDataException("Missing EndOfScript.");return result.ToArray();
    }
}
