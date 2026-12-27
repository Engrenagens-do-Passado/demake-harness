using System.Buffers.Binary;
using helengine.demake.unreal3;

internal static partial class Program {
    static byte[] ReflectionFixture(string kind,byte[] script,uint flags=2) {
        using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write(new byte[40]);w.Write(script.Length);w.Write(script);
        if(kind=="Function") {w.Write((ushort)0);w.Write((byte)0);w.Write(flags);if((flags&0x40)!=0)w.Write((ushort)9);w.Write(1);w.Write(0);}
        else {w.Write(0UL);w.Write(0UL);w.Write((ushort)0xffff);w.Write(flags);w.Write(1);w.Write(1);w.Write(0);w.Write(1);}
        return s.ToArray();
    }
    internal static int ReflectionBoundaryTests() {
        try {
            string[] names=["None","Handler","Other"];
            byte[] functionCall=[0x1b,1,0,0,0,0,0,0,0,0x25,0x4a,0x16,0x04,0x27,0x04,0x3a,1,0,0,0,0x53];
            var expressions=ScriptExpression536Reader.ReadPayload(functionCall,names,1,2,1000);
            Require(expressions.Length==4&&expressions[0].Name.Text=="Handler"&&expressions[0].Children[0].Integer==0&&expressions[0].Children[1].Kind=="EmptyOptionalParameter","Verified virtual call and omitted argument");
            Require(expressions[1].Kind=="Return"&&expressions[1].Children[0].Kind=="True"&&expressions[^1].End==1021,"Return expression and exact terminal offset");
            var stub=ScriptExpression536Reader.ReadPayload(new byte[]{0x29,1,0,0,0,0x0b,0x53},names,1,2,0);
            Require(stub.Length==3&&stub[0].Kind=="NativeParameter"&&stub[0].Reference.Index==1&&stub[1].Kind=="Nothing","Native parameter stub is retained without inventing implementation");
            Reject(()=>ScriptReflection536Reader.Read(new("Other.upk",TextureFixture(576,false,false)),1),"Exact script variant dispatch");
            Reject(()=>ScriptReflection536Reader.Read(new("Texture.upk",TextureFixture536()),1),"Reflection class required");
            byte[] binding=[0x44,0x19,0x01,1,0,0,0,5,0,12,0,0x01,255,255,255,255,0x43,1,0,0,0,0,0,0,0,0x53];
            var b=ScriptExpression536Reader.ReadPayload(binding,names,1,2,100);
            Require(b[0].Kind=="LetDelegate"&&b[0].Children[0].ContextType==12&&b[0].Children[1].Name.Text=="Handler","Delegate assignment and 536 context uint16 metadata");
            Require(b[0].Children[0].Children[0].Reference.Index==1&&b[0].Children[0].Children[1].Reference.Index==-1,"Context references retain native signed IDs");
            var invalidSkip=binding.ToArray();invalidSkip[7]=4;Reject(()=>ScriptExpression536Reader.ReadPayload(invalidSkip,names,1,2,0),"Context skip cannot cross a decoded operand boundary");
            for(int len=1;len<binding.Length;len++)Reject(()=>ScriptExpression536Reader.ReadPayload(binding[..len],names,1,2,0),"Truncated delegate/context expression");
            var member=ScriptExpression536Reader.ReadPayload(new byte[]{0x35,1,0,0,0,2,0,0,0,0,1,0x1a,0x25,0x01,1,0,0,0,0x53},names,1,2,0)[0];
            Require(member.Struct.Index==2&&member.IsCopy==0&&member.IsModification==1&&member.Children[0].Kind=="ArrayElement","Bounded StructMember header and index expression");
            var intrinsic=ScriptExpression536Reader.ReadPayload(new byte[]{0x96,0x25,0x2c,4,0x16,0x53},names,1,2,0)[0];
            Require(intrinsic.IntrinsicIndex==150&&intrinsic.Children.Length==2&&intrinsic.Children[1].Integer==4,"Numeric intrinsic call retained without invented operator name");
            var branch=ScriptExpression536Reader.ReadPayload(new byte[]{7,4,0,0x27,0x53},names,1,2,100)[0];
            Require(branch.JumpTarget==104&&branch.Children[0].Kind=="True","Jump targets are bounded statement offsets");
            Reject(()=>ScriptExpression536Reader.ReadPayload(new byte[]{7,1,0,0x27,0x53},names,1,2,0),"Jump into operand rejected");
            Reject(()=>ScriptExpression536Reader.ReadPayload(new byte[]{6,99,0,0x53},names,1,2,0),"Out of interval branch rejected");
            var cast=ScriptExpression536Reader.ReadPayload(new byte[]{0x38,0x60,0x1f,0x78,0,0x53},names,1,2,0)[0];
            Require(cast.CastCode==0x60&&cast.Children[0].Text=="x","Primitive cast code remains opaque while constant string bytes are exact");
            Reject(()=>ScriptExpression536Reader.ReadPayload(new byte[]{0x1f,0x78},names,1,2,0),"StringConst terminator required");
            byte[] conditional=[0x45,0x27,1,0,0x25,1,0,0x26,0x53];
            var conditionalNode=ScriptExpression536Reader.ReadPayload(conditional,names,1,2,0)[0];
            Require(conditionalNode.Kind=="Conditional"&&conditionalNode.Children.Length==3&&conditionalNode.TrueSkip==1&&conditionalNode.FalseSkip==1,"Conditional expression preserves both skip operands");
            var invalidConditional=conditional.ToArray();invalidConditional[2]=4;Reject(()=>ScriptExpression536Reader.ReadPayload(invalidConditional,names,1,2,0),"Conditional skip boundary mismatch");
            for(int len=1;len<conditional.Length;len++)Reject(()=>ScriptExpression536Reader.ReadPayload(conditional[..len],names,1,2,0),"Truncated conditional expression");
            byte[] switchBytes=[0x05,8,0,0x25,0x0a,9,0,0x25,0x0b,0x0a,255,255,0x53];
            var switchNodes=ScriptExpression536Reader.ReadPayload(switchBytes,names,1,2,100);
            Require(switchNodes[0].ContextType==8&&switchNodes[1].JumpTarget==109&&switchNodes[3].Kind=="DefaultCase","536 Switch uint16 metadata and bounded case/default targets");
            for(int len=1;len<switchBytes.Length;len++)Reject(()=>ScriptExpression536Reader.ReadPayload(switchBytes[..len],names,1,2,0),"Truncated switch/case/default expression");
            var comparison=ScriptExpression536Reader.ReadPayload(new byte[]{0x33,1,0,0,0,0x25,0x26,0x53},names,1,2,0)[0];
            Require(comparison.Reference.Index==1&&comparison.Children.Length==2&&comparison.Kind=="StructCompareNotEqual","Struct comparison retains type reference and both operands");
            Reject(()=>ScriptExpression536Reader.ReadPayload(new byte[]{0x33,3,0,0,0,0x25,0x26,0x53},names,1,2,0),"Struct comparison type reference bounds");
            for(int length=1;length<functionCall.Length;length++)Reject(()=>ScriptExpression536Reader.ReadPayload(functionCall[..length],names,1,2,0),"Truncated bounded expressions");
            foreach(byte[] unknown in new[]{new byte[]{0xff,0x53},new byte[]{0x4a,0x53},new byte[]{0x53,0},new byte[]{0x1c,3,0,0,0,0x16,0x53}})
                Reject(()=>ScriptExpression536Reader.ReadPayload(unknown,names,1,2,0),"Unknown token, invalid placement, reference or suffix");
            ReflectedScript536 Read(byte[] data,string kind="Function") => ScriptReflection536Reader.ReadPayload(data,names,1,kind,0,new(1,0,"Handler"),1,2);
            foreach(uint flags in new uint[]{2,0x400,0x42}) {
                var data=ReflectionFixture("Function",[0x04,0x0b,0x53],flags);var r=Read(data);
                Require(r.DeclaredScriptBytes==3&&r.ScriptOffset==44&&r.FooterOffset==47&&r.Script.Span.SequenceEqual(new byte[]{4,11,83}),"Exact function byte region and suffix");
                Require(r.NativeFlag==((flags&0x400)!=0)&&r.NativeIndex==0&&r.FriendlyName.Text=="Handler","Native flag is independent of numeric native index");
                Require(r.ReplicationOffset==((flags&0x40)!=0?(ushort?)9:null),"Conditional function replication word");
                for(int length=12;length<data.Length;length++)Reject(()=>Read(data[..length]),"Truncated reflection region");
                Reject(()=>Read(data.Concat(new byte[]{0}).ToArray()),"Reflection trailing bytes");
                var bad=data.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(40),int.MaxValue);Reject(()=>Read(bad),"Script length overflow");
                bad=data.ToArray();bad[46]=0;Reject(()=>Read(bad),"No guessed script terminal");
                bad=data.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(bad.Length-8),2);Reject(()=>Read(bad),"Footer name must match export name");
                bad=data.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(16),3);Reject(()=>Read(bad),"Header reference bounds");
                bad=data.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(12),1);Reject(()=>Read(bad),"Super must match native export table");
            }
            var state=ReflectionFixture("State",[]);var sr=Read(state,"State");
            Require(sr.FunctionMap.Length==1&&sr.FunctionMap[0].Function.Index==1&&sr.NativeFlag==null,"State bounded name/function map");
            Reject(()=>Read(state[..^1],"State"),"Truncated state map");
            var invalid=state.ToArray();BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(66),int.MaxValue);Reject(()=>Read(invalid,"State"),"State map count overflow");
            invalid=state.ToArray();BinaryPrimitives.WriteUInt16LittleEndian(invalid.AsSpan(60),1);Reject(()=>Read(invalid,"State"),"State label outside script");
            Console.WriteLine($"SCRIPT_REFLECTION_TESTS PASS checks={Count}");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
