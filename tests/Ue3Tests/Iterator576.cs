using helengine.demake.unreal3;

internal static partial class Program {
    static void Iterator576() {
        ScriptExpression536[] Read(byte[] bytes,bool variant=true)=>
            ScriptExpression536Reader.ReadPayload(bytes,[],0,2,500,null,variant);
        byte[] cast=[0x52,2,0,0,0,0x17,0x53];
        ScriptExpression536[] Cast(byte[] bytes,bool mode=true)=>ScriptExpression536Reader.ReadPayload(bytes,[],1,3,90,
            (id,kind,local)=>id==2&&kind=="InterfaceClass"&&!local,mode);
        Require(Cast(cast) is [{Kind:"ObjectToInterfaceCast",Offset:90,End:96,Reference.Index:2,Children:[{Kind:"Self",Offset:95}]},{Kind:"EndOfScript"}],"576 verified interface cast");
        Reject(()=>Cast(cast,false),"576-only cast");Reject(()=>Read(cast),"Unproven interface class");
        Reject(()=>Cast([0x52,1,0,0,0,0x17,0x53]),"Non-interface target");
        Reject(()=>Cast([0x52,0,0,0,0,0x17,0x53]),"Null target");
        Reject(()=>Cast([0x52,255,255,255,255,0x17,0x53]),"Unresolved import");
        Reject(()=>Cast([0x52,2,0,0,0,0x53]),"Missing cast expression");
        for(int i=1;i<cast.Length;i++){int length=i;Reject(()=>Cast(cast[..length]),"Truncated interface cast");}
        byte[] basic=[0x2f,0x1c,1,0,0,0,0x16,10,0,0x31,0x30,0x04,0x0b,0x53];
        byte[] context=[0x2f,0x19,0x17,9,0,0,0,0x1c,1,0,0,0,0x16,16,0,0x31,0x30,4,11,0x53];
        byte[] other=[0x50,0x17,6,0,0,0,0x1c,1,0,0,0,0x16,0x53];
        Require(Read(basic) is [{Kind:"Iterator",JumpTarget:510},{Kind:"IteratorNext"},{Kind:"IteratorPop"},{Kind:"Return"},{Kind:"EndOfScript"}],"576 iterator framing");
        var node=Read(context)[0];
        Require(node.Offset==500&&node.JumpTarget==516&&node.Children is [{Kind:"Context",SkipBytes:9,Children:[{Kind:"Self"},{Kind:"FinalFunction",Reference.Index:1}]}],"576 iterator scoped context");
        Require(Read(other)[0] is {Kind:"Context50",SkipBytes:6,Children:[{Kind:"Self"},{Kind:"FinalFunction"}]},"576 second context preserves opcode");
        void Bad(byte[] data,int offset,byte changed,string why){var b=data.ToArray();b[offset]=changed;Reject(()=>Read(b),"576 "+why);}
        Bad(basic,7,7,"backward loop");Bad(basic,7,11,"target outside end");
        Bad(basic,7,50,"outside script");Bad(basic,9,0x0b,"missing next");Bad(basic,10,0x0b,"missing pop");
        Bad(context,3,6,"wrong context extent");Bad(context,7,0x1b,"unverified iterator call");
        Bad(other,2,5,"bad context length");Bad(basic,2,3,"function outside table");
        Reject(()=>Read([0x31,0x30,0x53]),"576 unpaired step");
        Reject(()=>Read([0x30,0x53]),"576 orphan pop");
        Reject(()=>Read([0x04,0x31,0x53]),"576 nested iterator step");
        Reject(()=>Read([0x2f,0x1c,1,0,0,0,0x16,11,0,0x2c,0x31,0x30,0x53]),"576 embedded step marker");
        Reject(()=>Read(basic,false),"other versions keep iterator closed");
        Reject(()=>Read(other,false),"other versions keep 0x50 closed");
        for(int i=1;i<context.Length;i++){int end=i;Reject(()=>Read(context[..end]),"576 truncated context");}
    }
}
