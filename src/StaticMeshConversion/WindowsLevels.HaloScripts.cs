using System.Globalization;
using System.Text;
using System.Text.Json;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    public sealed record HaloExpression(string Name, int? ScriptKind, int ValueType,
        int RootIndex, int RootOffset, string Expression);

    // Scenario data spans all BSPs. Preserve the raw script and type IDs. This is a
    // static listing, with no dispatch of game actions or evaluation of expressions.
    public static IReadOnlyList<HaloExpression> ReadHaloScripts(byte[] map,int scenario,int bias)
    {
        Range(map,scenario,1,1456);
        int Block(int pointer,int count,int stride)
        {
            long offset=(long)I(map,pointer)-bias;
            Check(offset>=0 && offset<=map.Length,"Scenario pointer out of bounds");
            Range(map,(int)offset,count,stride);
            return (int)offset;
        }
        int scripts=I(map,scenario+0x49c),globals=I(map,scenario+0x4a8);
        if(scripts==0 && globals==0)return [];
        int bytes=I(map,scenario+0x474),strings=I(map,scenario+0x488);
        int syntax=Block(scenario+0x480,bytes,1),pool=Block(scenario+0x494,strings,1);
        Check(bytes>=56 && (map.AsSpan(syntax,12).SequenceEqual("script node\0"u8) ||
              map.AsSpan(syntax,19).SequenceEqual("static script node\0"u8)) &&
            U(map,syntax+34)==20,"Unsupported script node layout");
        int count=U(map,syntax+46);
        Check(count<=U(map,syntax+32) && 56+count*20<=bytes,"Invalid node count");
        Check(scripts>=0 && globals>=0 && (long)scripts+globals<=count,"Invalid declaration count");
        var result=new List<HaloExpression>();
        int remaining=count*8,chars=8*1024*1024;
        string Name(int offset,int max)
        {
            int end=Array.IndexOf(map,(byte)0,offset,Math.Min(4096,max));
            Check(end>=offset && (chars-=end-offset)>=0,"Invalid or excessive script text");
            return Encoding.Latin1.GetString(map,offset,end-offset);
        }
        int Node(int id)
        {
            int index=id&65535,at=syntax+56+index*20;
            Check(index<count && U(map,at)==(id>>>16) && (id>>>16)!=0,"Invalid script node reference");
            return at;
        }
        string Literal(int at)
        {
            int opcode=U(map,at+2),type=U(map,at+4),flags=U(map,at+6),value=I(map,at+16);
            // A function name (type 2) and a variable (flag 4) use a string offset
            // even if the opcode also represents one of the primitive value types.
            if(type!=2 && (flags&4)==0)
            {
                switch(opcode)
                {
                    case 4:return "<void>";
                    case 5:return (value&255)==0?"false":"true";
                    case 6:return F(map,at+16).ToString("R",CultureInfo.InvariantCulture);
                    case 7:return unchecked((short)value).ToString(CultureInfo.InvariantCulture);
                    case 8:return value.ToString(CultureInfo.InvariantCulture);
                }
            }
            int offset=I(map,at+12);
            Check(offset>=0 && offset<strings,"Invalid script string reference");
            string text=Name(pool+offset,strings-offset);
            return opcode==9 && type!=2 && (flags&4)==0 ? JsonSerializer.Serialize(text) : text;
        }
        void Emit(int at,StringBuilder text,int depth)
        {
            Check(depth<128 && --remaining>=0,"Script graph exceeds traversal budget");
            int flags=U(map,at+6);
            Check(flags is 8 or 9 or 10 or 13,"Unsupported script node flags");
            if((flags&1)!=0){text.Append(Literal(at));return;}
            int id=I(map,at+16);
            text.Append('(');
            int length=0;
            while(id!=-1)
            {
                Check(++length<=count,"Cyclic script list");
                if(length>1)text.Append(' ');
                int child=Node(id);
                Emit(child,text,depth+1);
                id=I(map,child+8);
            }
            text.Append(')');
        }
        void Declarations(int pointer,int n,bool global)
        {
            if(n==0)return;
            int start=Block(pointer,n,92);
            for(int i=0;i<n;i++)
            {
                int entry=start+i*92,id=I(map,entry+(global?40:36)),root=Node(id);
                var text=new StringBuilder();
                Emit(root,text,0);
                result.Add(new(Name(entry,32),global?null:U(map,entry+32),
                    U(map,entry+(global?32:34)),id&65535,root,text.ToString()));
            }
        }
        Declarations(scenario+0x4a0,scripts,false);
        Declarations(scenario+0x4ac,globals,true);
        return result;
    }
}
