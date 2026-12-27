using helengine.demake.windows;

internal static class HaloScriptFixtures
{
    internal static void Run()
    {
        const int bias=4096,syntax=1500,pool=1700,script=1800,global=1900,node=syntax+56;
        byte[] data=new byte[2000];
        void Int(int p,int v)=>BitConverter.GetBytes(v).CopyTo(data,p);
        void Short(int p,int v)=>BitConverter.GetBytes((ushort)v).CopyTo(data,p);
        Int(0x474,156);Int(0x480,syntax+bias);
        Int(0x488,12);Int(0x494,pool+bias);
        Int(0x49c,1);Int(0x4a0,script+bias);
        Int(0x4a8,1);Int(0x4ac,global+bias);
        "script node\0"u8.CopyTo(data.AsSpan(syntax));
        Short(syntax+32,5);Short(syntax+34,20);Short(syntax+46,5);
        "and\0enabled\0"u8.CopyTo(data.AsSpan(pool));
        "gate"u8.CopyTo(data.AsSpan(script));Int(script+36,0x10000);
        "enabled"u8.CopyTo(data.AsSpan(global));Int(global+40,0x10004);
        void Put(int index,int op,int type,int flags,int next,int text,int value)
        {
            int at=node+index*20;
            Short(at,1);Short(at+2,op);Short(at+4,type);Short(at+6,flags);
            Int(at+8,next);Int(at+12,text);Int(at+16,value);
        }
        Put(0,5,5,8,-1,0,0x10001);
        Put(1,5,2,9,0x10002,0,0);
        Put(2,5,5,9,0x10003,-1,-255);
        Put(3,65535,5,13,-1,4,0);
        Put(4,5,5,9,-1,-1,-256);
        var rows=WindowsLibrary.ReadHaloScripts(data,0,bias);
        if(rows.Count!=2 || rows[0].Expression!="(and true enabled)" ||
            rows[1].ScriptKind!=null || rows[1].Expression!="false")
            throw new Exception("Incorrect Halo script expressions");
        void Reject(int at,int value)
        {
            byte[] copy=(byte[])data.Clone();
            BitConverter.GetBytes(value).CopyTo(copy,at);
            try{WindowsLibrary.ReadHaloScripts(copy,0,bias);}
            catch(InvalidDataException){return;}
            throw new Exception("Invalid Halo graph accepted");
        }
        "static script node\0"u8.CopyTo(data.AsSpan(syntax));
        if(!rows.SequenceEqual(WindowsLibrary.ReadHaloScripts(data,0,bias)))
            throw new Exception("Static script node layout mismatch");
        Reject(syntax,0);
        Reject(script+36,0x20000);
        Reject(node+28,0x10001);
        Reject(node+16,0x10000);
        Reject(node+32,12);
        Reject(0x474,155);
    }
}
