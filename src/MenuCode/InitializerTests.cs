using System.Buffers.Binary;
using System.Text;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void InitializerTests(Action<bool> ok)
    {
        var init = new InitSite("UDialog","402000","401000");
        var plan = new MenuQuery(new string('a',64), ["Dialog"]) { Initializers = [init] };
        var data = new byte[512];
        void Put(int i, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i), value);
        byte[] code = Convert.FromHexString("b880104000a34420400033c9b890104000a35020400033c0890d48204000890d54204000a35c204000890d60204000c3");
        code.CopyTo(data, 0);
        Put(256,0x401000);
        Put(320,0x402080);
        Put(332,0x4020c0);
        Encoding.Unicode.GetBytes("intUDialogexecSelect\0").CopyTo(data,384);
        Encoding.Unicode.GetBytes("intUDialogexecDismiss\0").CopyTo(data,448);
        Segment[] regions = [new(".text",0x1000,0,256,true,false), new(".rdata",0x2000,256,256,false,true)];
        var names = MenuIndex.Analyze(data, 0x400000, 4, regions, plan.AdditionalNames(plan.Sha256)).Item1;
        var source = new Findings("demo","",plan.Sha256,"I386",0x400000,4,regions,names,[]) { Query=plan };
        var f = WithInitializers(source,data);
        ok(f.Initialized is { Length: 2 } && f.Pairs.Length == 0);
        ok(Registration(f,"intUDialogexecDismiss") == new Target("intUDialogexecDismiss",0x40204c,0x401090));
        ok(f.Initialized![0].AdjustmentWrite == 0x401018 && f.Initialized[1].ProcedureWrite == 0x401011);
        ok(WithInitializers(source with { Query = null },data).Initialized == null);
        void Reject(Findings sample)
        {
            try { WithInitializers(sample, data); }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or OverflowException)
            { ok(true); return; }
            ok(false);
        }
        Reject(source with { PointerSize = 8 });
        Reject(source with { Query = plan with { Initializers = [init,init] } });
        Reject(source with { Query = plan with { Initializers = [init with { Owner = "UScreen" }] } });
        Reject(source with { Pairs = [f.Initialized[0].Pair] });
        foreach (int offset in new[] { 0, 2, 5, 6, 10, 11, 12, 17, 18, 23, 25, 26, 32, 37, 43, 47, 256, 320, 324, 328, 332, 344, 348, 352 })
        {
            data[offset] ^= 1;
            Reject(source);
            data[offset] ^= 1;
        }
        // An independent ECX clear may be scheduled between MOV EAX,imm and MOV [addr],EAX.
        Array.Copy(data, 12, data, 10, 5);
        data[15] = 0x33; data[16] = 0xc9;
        ok(WithInitializers(source, data).Initialized![1].ProcedureWrite == 0x401011);
        data[16] = 0xc0;
        Reject(source);
        data[16] = 0xc9;
        Reject(source with { Sections = [regions[0] with { Size = code.Length - 1 }, regions[1]] });
    }
}
