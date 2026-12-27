using System.Buffers.Binary;
using System.Text.RegularExpressions;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    // x86 only. Require cmp index, imm8 / ja default / jmp [index*4+table].
    // Some builds load an unrelated register between cmp and ja.
    sealed record JumpProof(ulong Branch, ulong Table, ulong Default, ulong[] Cases);
    static JumpProof ReadCases(Op op, SortedDictionary<ulong, Op> visited, ulong start, byte[] bytes, int offset, int maxBytes)
    {
        var error = new InvalidDataException($"Unproven jump table at 0x{op.Address:x}.");
        var sib = Convert.FromHexString(op.Bytes);
        if (sib.Length != 7 || sib[0] != 0xff || sib[1] != 0x24 || sib[2] is not (0x85 or 0x8d)) throw error;
        int reg = (sib[2] >> 3) & 7;
        Op Prev(Op curr) => visited.Values.SingleOrDefault(v => v.Next == curr.Address) ?? throw error;
        var guard = Prev(op);
        if (guard.Mnemonic != "JA" || guard.Direct is not ulong fallback) throw error;
        var cmp = Prev(guard);
        if (cmp.Mnemonic == "MOV" && cmp.Bytes.Equals("8b16", StringComparison.OrdinalIgnoreCase)) cmp = Prev(cmp);
        var enc = Convert.FromHexString(cmp.Bytes);
        if (cmp.Mnemonic != "CMP" || enc.Length != 3 || enc[0] != 0x83 || enc[1] != (0xf8 + reg) || enc[2] > 31) throw error;
        ulong table = BinaryPrimitives.ReadUInt32LittleEndian(sib.AsSpan(3));
        int n = enc[2] + 1;
        if (table < op.Next || table - start > (ulong)maxBytes || (long)(table - start) + n * 4 > maxBytes || (table & 3) != 0) throw error;
        var arr = new ulong[n];
        for (int i = 0; i < n; i++)
        {
            arr[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(checked(offset + (int)(table - start) + 4 * i)));
            if (arr[i] < op.Next || arr[i] >= table) throw error;
        }
        if (fallback < op.Next || fallback >= table) throw error;
        return new(op.Address, table, fallback, arr);
    }
    static void SwitchTests(Action<bool> ok)
    {
        var buf = Convert.FromHexString("83f8017709ff248510100000c3c3c3900c1000000d100000");
        Op[] asm = [new(0x1000,3,"83f801","CMP","EAX,0x1","CMP EAX,0x1"),
                  new(0x1003,2,"7709","JA","0x100e","JA 0x100e"),
                  new(0x1005,7,"ff248510100000","JMP","dword ptr [EAX*0x4 + 0x1010]","JMP dword ptr [EAX*0x4 + 0x1010]"),
                  new(0x100c,1,"c3","RET","","RET"),new(0x100d,1,"c3","RET","","RET"),new(0x100e,1,"c3","RET","","RET")];
        Body Run(Op[] ops, byte[] data) => Walk("test", 0x1000, ops, data, 0, data.Length, true);
        var good = Run(asm, buf);
        ok(good.Exits.Length == 3 && good.Size == 15 && good.Switches!.Single().Cases.SequenceEqual(new ulong[] { 0x100c, 0x100d }));
        void Invalid(Op[] list, byte[] data)
        {
            try { Run(list, data); ok(false); } catch (InvalidDataException) { ok(true); }
        }
        Invalid(asm, buf[..^1]);
        var corrupt = buf.ToArray(); corrupt[16] = 0x10; Invalid(asm, corrupt);
        Invalid([asm[0], asm[1] with { Mnemonic = "JGE" }, .. asm[2..]], buf);
        var wrong = buf.ToArray(); wrong[1] = 0xf9; Invalid([asm[0] with { Bytes = "83f901" }, .. asm[1..]], wrong);
        try { Walk("x64", 0x1000, asm, buf, 0, buf.Length); ok(false); } catch (InvalidDataException) { ok(true); }
    }
}
