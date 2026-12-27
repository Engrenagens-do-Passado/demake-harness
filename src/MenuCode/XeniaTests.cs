namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void XeniaTests(Action<bool> check)
    {
        const string trace = """
            <entry>:
              ; sample fn 82001000-8200100C example
            loc_82001000:
              ; 82001000 48000101 bl 0x82001100
              call <fn>
              ; 82001008 38630002 addi r3, r3, 2
              ; 8200100C 4E800020 bclr 20, 0
            """;
        const uint start = 0x82001000;
        var image = new XenonImage("fixture","",0,16,start,start,null,null,null,0,0,
            [new Segment(".text",0,0,16,true,false)]);
        byte[] bytes = Convert.FromHexString("4800010138000001386300024E800020");
        var fn = ParseXenia("sample",start,trace);
        var spans = VerifyXenia(fn,image,bytes);
        check(spans.Count==2 && spans[0].SizeBytes==4 && spans[1].FileOffset==8 && spans[1].SizeBytes==8);
        var calls = new List<XeniaCall>();
        string code = XeniaView(fn,calls,out int missing);
        check(calls.Single()==new XeniaCall("82001000","82001100") && missing==0);
        check(code.Contains("unobserved(0x82001004)") && !code.Contains("38000001") && code.Contains("r3 = r3 + 2;"));
        void Reject(Action action)
        {
            try { action(); check(false); }
            catch (InvalidDataException) { check(true); }
        }
        Reject(()=>ParseXenia("other",start,trace));
        Reject(()=>ParseXenia("sample",start+4,trace));
        Reject(()=>ParseXenia("sample",start,trace.Replace("82001008","82001000")));
        Reject(()=>ParseXenia("sample",start,trace.Replace("82001008","82001010")));
        Reject(()=>ParseXenia("sample",start,trace.Replace("82001008","82001009")));
        Reject(()=>ParseXenia("sample",start,"<entry>:\n  call <fn>"));
        Reject(()=>VerifyXenia(fn,image with {Encryption=1},bytes));
        bytes[11] ^= 1;
        Reject(()=>VerifyXenia(fn,image,bytes));
    }
}
