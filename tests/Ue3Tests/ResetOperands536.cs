using helengine.demake.unreal3;

internal static partial class Program {
    static void TypedCallbacks536(){
        static bool Typed(int index,string kind,bool local)=>kind=="Class"?index==3:kind=="DelegateProperty"&&index==(local?2:1);
        static ScriptExpression536[] Read(byte[] bytes)=>ScriptExpression536Reader.ReadPayload(bytes,["None","Done"],1,3,20,Typed);
        static void Deny(byte[] bytes){
            try{Read(bytes);}catch(InvalidDataException){Require(true,"Unverified callback or cast rejected.");return;}
            throw new Exception("Unverified callback or class reference.");
        }
        byte[] field=[0x3c,1,1,0,0,0,0x3f,0x16,0x53];
        byte[] call=[0x42,1,2,0,0,0,1,0,0,0,0,0,0,0,0x16,0x53];
        byte[] cast=[0x13,3,0,0,0,0x17,0x53];
        Require(Read(field)[0].Children[0].Kind=="InstanceVariable","Declared instance delegate.");
        Require(Read(call)[0].DelegateIsLocal==1&&Read(call)[0].Name.Text=="Done","Local callback.");
        Require(Read(cast)[0].Kind=="MetaCast"&&Read(cast)[0].Reference.Index==3&&Read(cast)[0].Children[0].Kind=="Self","Class operand and inner expression.");
        foreach(var bytes in new[]{field,call,cast})for(int i=1;i<bytes.Length;i++)Deny(bytes[..i]);
        var wrong=(byte[])call.Clone();wrong[1]=2;Deny(wrong);
        cast[1]=1;Deny(cast);
        field[2]=2;Deny(field);
        call[2]=1;Deny(call);
    }
    static void ResetOperands536(){
        TypedCallbacks536();
        static ScriptExpression536[] Parse(byte[] b)=>ScriptExpression536Reader.ReadPayload(b,["None"],1,3,400);
        static void Invalid(byte[] b){
            try{Parse(b);}catch(InvalidDataException){Require(true,"Invalid reset rejected.");return;}
            throw new Exception("Accepted a malformed or unverified operand.");
        }
        byte[] array=[0x40,0x48,2,0,0,0,0x25,0x36,0x48,2,0,0,0,0x53];
        byte[] vector=[0x23,0,0,0x80,0x3f,0,0,0,0x80,1,0,0x80,0x7f,0x53];
        var a=Parse(array).First();
        Require(a.Kind=="DynamicArrayRemove"&&a.Offset==400&&a.End==413&&a.Children.Length==3,"Array operation boundaries.");
        Require(a.Children[0].Kind=="OutVariable"&&a.Children[0].Reference.Index==2&&
            a.Children[1].Kind=="IntZero"&&a.Children[2].Kind=="DynamicArrayLength"&&a.Children[2].Children.Single().Reference.Index==2,"Array operands retained.");
        var v=Parse(vector).First();
        Require(v.Kind=="VectorConst"&&v.VectorBits.SequenceEqual(new[]{0x3f800000,int.MinValue,0x7f800001})&&
            v.Children.Length==0&&v.End==413,"Exact vector words including negative zero and NaN payload.");
        Require(Parse([..array[..^1],..vector])[1].Offset==413,"No inferred parameter sentinel or padding.");
        for(int i=1;i<array.Length;i++){Invalid(array[..i]);Invalid(vector[..i]);}
        foreach(var (n,b) in new[]{(1,0x01),(2,0),(2,4),(6,0x26),(7,0x2d),(8,0x01),(9,1)}){
            var changed=(byte[])array.Clone();changed[n]=(byte)b;Invalid(changed);
        }
    }
}
