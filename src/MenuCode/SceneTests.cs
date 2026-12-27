using System.Buffers.Binary;
using System.Text;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void SceneTests(Action<bool> ok)
    {
        void Reject(Action work)
        {
            try { work(); ok(false); }
            catch (InvalidDataException) { ok(true); }
        }
        // Synthetic code and virtual addresses, unrelated to any installation.
        var f = new Findings("demo", "", "", "I386", 0x1000, 4,
            [new("code", 0, 0, 256, true, false), new("data", 256, 256, 256, false, true)],
            [new("OnHide", "utf-16", "data", 256, 256)], []);
        var image = new byte[512];
        Encoding.Unicode.GetBytes("OnHide\0").CopyTo(image, 256);
        void Word(int pos, int value) => BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(pos), value);
        void Code(int pos, string hex) => Convert.FromHexString(hex).CopyTo(image, pos);
        Code(0,"68"); Word(1,0x1100); Code(5,"8d8c24"); Code(12,"8915");
        Code(18,"e8"); Word(19, 150-23); Code(23,"8b08890d"); Word(27, 0x1160);
        Code(31,"8b50046a016a0168"); Code(43,"8d8c24"); Code(50,"8915"); Word(52,0x1164);
        var name = ReadSceneName(f, image, "OnHide", 0x1000);
        ok(name.Storage == 0x1160 && name.Name == "OnHide" && name.Builder == 0x1096 && name.Sha256.Length == 64);
        Reject(() => ReadSceneName(f with { PointerSize = 8 }, image, name.Name, name.Init));
        Reject(() => ReadSceneName(f with { Names = [] }, image, name.Name, name.Init));
        Reject(() => ReadSceneName(f, image, "OnToggle", name.Init));
        foreach (int i in new[] { 0, 1, 5, 12, 18, 24, 26, 27, 34, 43, 51, 52, 258 })
        {
            image[i] ^= 1;
            Reject(() => ReadSceneName(f, image, name.Name, name.Init));
            image[i] ^= 1;
        }

        Body Ops(params string[] text)
        {
            ulong at = 0x2000;
            var ops = new List<Op>();
            foreach (string bytes in text)
            {
                var op = new Op(at, bytes.Length/2, bytes, "fixture", "", "");
                ops.Add(op); at = op.Next;
            }
            return new("test", 0x2000, at, (int)(at-0x2000), "", [], [], [.. ops]);
        }
        var stack = Ops("8b16", "50", "8b8244000000", "8bce", "ffd0");
        var entry = Ops("8b17", "8b8210010000", "8bcf", "ffd0");
        ok(SceneVirtualSlot(stack, stack.Start, true) == 0x44);
        ok(SceneVirtualSlot(entry, entry.Start, false) == 0x110);
        Reject(() => SceneVirtualSlot(stack, stack.Start + 1, true));
        Reject(() => SceneVirtualSlot(entry, entry.Start, true));
        Reject(() => SceneVirtualSlot(Ops("8b17","8b8245000000","8bcf","ffd0"),0x2000,false));
        Reject(() => SceneVirtualSlot(Ops("8b17","8b8200000000","8bcf","ffd0"),0x2000,false));
        Reject(() => SceneVirtualSlot(Ops("8b17","8b8244000000","8bce","ffd0"),0x2000,false));
        Reject(() => SceneVirtualSlot(Ops("8b17","8b8244000000","8bcf","ffd1"),0x2000,false));

        var input = Ops("83be5400000000", "8dbe50000000", "7506", "837f0800", "743d", "8b0f", "85c9",
            "743c", "8b11", "8b4244", "ffd0", "f7d8", "1bc0", "83c001", "85c0", "7425", "8b0d64110000",
            "8b16","8b9248000000","6a00","8d442410","50","a160110000","57","51","50","8bce","89742420","ffd2");
        SceneNotice Notice(Body b, uint word) => ReadSceneNotice(b, b.Start, b.Start + 45, word);
        var observed = Notice(input, name.Storage);
        ok(observed.Slot == 72 && observed.Member == 80 && observed.Transfer == input.End - 2);
        Reject(() => Notice(input, name.Storage + 4));
        Reject(() => ReadSceneNotice(input, input.Start, input.Start + 46, name.Storage));
        for (int i = 0; i < input.Instructions.Length; i++)
        {
            var set = input.Instructions.ToArray();
            set[i] = set[i] with { Bytes = "00" + set[i].Bytes[2..] };
            Reject(() => Notice(input with { Instructions = set }, name.Storage));
        }
        Reject(() => Notice(input with { Instructions = input.Instructions[..^1] }, name.Storage));
    }
}
