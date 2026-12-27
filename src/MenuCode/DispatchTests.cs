using System.Buffers.Binary;
using System.Text;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void DispatchTests(Action<bool> ok)
    {
        const uint start = 0x400000;
        byte[] data = new byte[640];
        Findings f = new("sample", "", "", "I386", start, 4, [new("code", 0, 0, 352, true, false), new("data", 352, 352, 288, false, true)], [], []);
        void Set(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at, 4), value);
        void RegistrationRecord(int i, int name, string text, int parent)
        {
            Encoding.ASCII.GetBytes(text + "\0").CopyTo(data, name);
            foreach (int a in new[] { 0, 5, 10, 15, 20, 25, 34, 39, 44, 49 }) data[i + a] = 0x68;
            data[i + 30] = data[i + 32] = 0x6a;
            Set(i + 11, start + 0xf0); Set(i + 26, start + (uint)name); Set(i + 35, 500 - (uint)i);
            Set(i + 45, start + (uint)parent); Set(i + 50, start + 500 + (uint)i);
            data[i + 54] = 0xe8; Set(i + 55, 300 - (uint)i - 59);
            new byte[] { 0x83, 0xc4, 0x30, 0xc3 }.CopyTo(data, i + 59);
        }
        RegistrationRecord(0, 352, "MenuChoice", 64);
        RegistrationRecord(64, 368, "MenuPanel", 128);
        RegistrationRecord(128, 384, "MenuList", 192);
        Encoding.Unicode.GetBytes("SelectItem\0").CopyTo(data, 416);
        ok(ReadLabel(f, data, start + 416, 12) == "SelectItem");
        ok(ReadLabel(f, data, start + 416, 5) == null);
        ok(ReadLabel(f, data, start + 5, 8) == null);
        var records = RegistrationPath(f, data, start, start + 128);
        ok(records.Select(r => r.Name).SequenceEqual(new[] { "MenuChoice", "MenuPanel", "MenuList" }));
        ok(records[1].Size == 436 && records[0].Registrar == start + 300);
        void Reject(Action act) { try { act(); ok(false); } catch (InvalidDataException) { ok(true); } }
        void Invalid(int at, byte val)
        {
            var corrupt = data.ToArray(); corrupt[at] = val;
            Reject(() => RegistrationPath(f, corrupt, start, start + 128));
        }
        Invalid(45, 0); Invalid(54, 0xe9); Invalid(64 + 55, 1); Invalid(35, 1); Invalid(59, 0x90); Invalid(352, 1);
        Reject(() => RegistrationPath(f with { PointerSize = 8 }, data, start, start + 128));
        Op[] ops = [new(10,2,"8b06","MOV","EAX,dword ptr [ESI]","load"),new(12,2,"8bce","MOV","ECX,ESI","this"),
                  new(14,6,"ff9014010000","CALL","dword ptr [EAX + 0x114]","slot call"),
                  new(20,5,"e807000000","CALL","0x20","direct call")];
        var body = new Body("test", 10, 25, 15, "", [], [], ops);
        Reject(() => SlotUse(body, 0x114));
        Op[] header = [new(2,1,"56","PUSH","ESI","PUSH ESI"), new(3,5,"6800104000","PUSH","0x401000","key"),
                     new(8,2,"8bf1","MOV","ESI,ECX","save receiver")];
        body = body with { Start = 2, Size = 23, Instructions = [.. header, .. ops] };
        ok(SlotUse(body, 0x114).Address == 14);
        Reject(() => SlotUse(body with { Instructions = [.. header, new(10, 2, "8bf2", "MOV", "ESI,EDX", "other"), .. ops] }, 0x114));
        Reject(() => SlotUse(body, 0x118));
        Reject(() => SlotUse(body with { Instructions = [.. header, ops[0], ops[1] with { Bytes = "8bcb" }, ops[2]] }, 0x114));
        ok(DirectUse(body, 32));
        CheckDirectTarget(body, 32);
        Reject(() => CheckDirectTarget(body, 33));
        Reject(() => CheckDirectTarget(body with { End = 33 }, 32));
        Reject(() => CheckDirectTarget(body with { Instructions = [ops[3] with { Bytes = "e803000000" }] }, 32));
        ok(!DirectUse(body, 0x22));
        ok(!DirectUse(body with { Instructions = [ops[3] with { Bytes = "e805000000" }] }, 32));
        ok(!DirectUse(body with { End = 48, Instructions = [ops[3] with { Bytes = "e907000000", Mnemonic = "JMP" }] }, 32));
    }
}
