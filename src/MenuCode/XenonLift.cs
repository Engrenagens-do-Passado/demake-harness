using System.Buffers.Binary;
using System.Text;

namespace helengine.demake.unreal3;

internal static partial class Program
{
    // A caller-selected window can include padding, data, and multiple routines.
    // Keep every word visible, including instructions after an apparent return.
    static string XenonLift(uint address, byte[] code)
    {
        if (code.Length == 0 || ((address | (uint)code.Length) & 3) != 0 ||
            (ulong)address + (uint)code.Length > 1UL << 32)
            throw new InvalidDataException("Expected a nonempty, aligned PowerPC range in the 32-bit guest.");

        var labels = new HashSet<uint>();
        var lines = new string[code.Length / 4];
        int gaps = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            uint pc = address + (uint)i * 4;
            uint word = BinaryPrimitives.ReadUInt32BigEndian(code.AsSpan(4 * i));
            string? statement = XenonStatement(pc, word, address, code.Length, labels);
            if (statement is null)
            {
                statement = $"unsupported(0x{word:X8});";
                gaps++;
            }
            lines[i] = $"    {statement,-48} // {pc:X8}  {word:X8}";
        }
        var result = new StringBuilder();
        result.AppendLine($"// PowerPC BE | C++ pseudocode | {lines.Length} words | unsupported: {gaps}");
        result.AppendLine("// Linear window. Reachability, function boundaries and types are unverified.");
        result.AppendLine("// Implicit CPU state: 64-bit GPRs, 32-bit guest addresses, big-endian memory.");
        result.AppendLine("// Linked branches are possible calls. Branches to LR are possible returns.");
        result.AppendLine($"void window_{address:X8}()").AppendLine("{");
        for (int i = 0; i < lines.Length; i++)
        {
            uint pc = address + (uint)i * 4;
            if (labels.Contains(pc)) result.AppendLine($"L_{pc:X8}:");
            result.AppendLine(lines[i]);
        }
        return result.AppendLine("}").ToString();
    }

    static string? XenonStatement(uint pc, uint word, uint start, int length, HashSet<uint> labels)
    {
        int opcode = (int)(word >> 26);
        int t = (int)(word >> 21 & 31), a = (int)(word >> 16 & 31), b = (int)(word >> 11 & 31);
        int xo = (int)(word >> 1 & 1023);
        int immediate = unchecked((short)word);
        bool bit = (word & 1) != 0;
        string baseReg = a == 0 ? "0" : $"r{a}";
        string offset = immediate < 0 ? $"- {-immediate}" : $"+ {immediate}";
        string ea = a == 0 ? $"0x{unchecked((uint)immediate):X8}" : immediate == 0 ? baseReg : $"{baseReg} {offset}";

        if (word == 0x60000000) return "/* nop */";
        if (opcode is 16 or 18 || (opcode == 19 && xo is 16 or 528))
        {
            var conditions = new List<string>();
            if (opcode != 18)
            {
                if ((t & 4) == 0)
                {
                    if (opcode == 19 && xo == 528) return null;
                    conditions.Add((t & 2) == 0 ? "--ctr != 0" : "--ctr == 0");
                }
                if ((t & 16) == 0)
                {
                    // The fourth bit can be SO or unordered, depending on the producer.
                    string field = (a & 3) switch { 0 => "lt", 1 => "gt", 2 => "eq", _ => "bit3" };
                    conditions.Add(((t & 8) == 0 ? "!" : "") + $"cr{a >> 2}.{field}");
                }
            }
            string test = conditions.Count == 0 ? "" : $"if ({string.Join(" && ", conditions)}) ";
            string link = bit ? $"lr = 0x{unchecked(pc + 4):X8}; " : "";
            if (opcode == 19)
            {
                if ((b & ~3) != 0 || (xo == 16 && bit)) return null;
                if (xo == 16) return test + "return; /* via lr */";
                return link + test + (bit ? "call_indirect(ctr & ~3);" : "jump_guest(ctr & ~3);");
            }
            // LI/BD include two implied zero bits. Extend before adding the current PC.
            int displacement = opcode == 18 ? ((int)(word << 6) >> 6) & ~3 : immediate & ~3;
            uint target = unchecked(((word & 2) == 0 ? pc : 0u) + (uint)displacement);
            // The common bl .+4 idiom gets the PC via LR and falls through.
            if (bit && target == unchecked(pc + 4) && test.Length == 0) return link.TrimEnd();
            if (bit) return link + test + $"sub_{target:X8}();";
            if (target < start || target - start >= length) return test + $"jump_guest(0x{target:X8});";
            labels.Add(target);
            return test + $"goto L_{target:X8};";
        }
        if (opcode is 10 or 11 || (opcode == 31 && xo is 0 or 32 && !bit))
        {
            if ((t & 2) != 0) return null;
            bool unsigned = opcode == 10 || (opcode == 31 && xo == 32);
            string type = (unsigned ? "u" : "s") + ((t & 1) == 0 ? "32" : "64");
            string rhs = opcode == 31 ? $"r{b}" : (unsigned ? (word & 65535).ToString() : immediate.ToString());
            return $"cr{t >> 2} = compare_{type}(r{a}, {rhs});";
        }
        if (opcode is >= 32 and <= 45 or >= 48 and <= 55)
        {
            bool store = (opcode & 4) != 0, update = (opcode & 1) != 0;
            if (update && (a == 0 || (!store && opcode < 48 && a == t))) return null;
            string reg = opcode < 48 ? $"r{t}" : $"f{t}";
            string size = (opcode & ~1) switch
            {
                32 or 36 => "u32", 34 or 38 => "u8", 40 or 44 => "u16", 42 => "s16",
                48 or 52 => "f32", _ => "f64"
            };
            string operation = store ? $"store_{size}({ea}, {reg});" : $"{reg} = load_{size}({ea});";
            return update ? $"{operation} r{a} = {ea};" : operation;
        }
        if (opcode is 58 or 62 && (word & 3) == 0)
            return opcode == 58 ? $"r{t} = load_u64({ea});" : $"store_u64({ea}, r{t});";

        if (opcode == 7) return $"r{t} = r{a} * {immediate};";
        if (opcode == 8) return $"r{t} = sub_with_carry({immediate}, r{a}, xer.ca);";
        if (opcode == 14) return a == 0 ? $"r{t} = {immediate};" : $"r{t} = {ea};";
        if (opcode == 15)
        {
            string value = $"sign_extend_32(0x{immediate << 16:X8})";
            return a == 0 ? $"r{t} = {value};" : $"r{t} = r{a} + {value};";
        }
        if (opcode is >= 24 and <= 29)
        {
            uint mask = (word & 65535) << ((opcode & 1) * 16);
            string op = opcode switch { 24 or 25 => "|", 26 or 27 => "^", _ => "&" };
            return XenonAssign(a, $"r{t} {op} 0x{mask:X}", opcode >= 28);
        }
        if (opcode == 20)
            return XenonAssign(a, $"ppc_rlwimi(r{a}, r{t}, {b}, {xo >> 5}, {xo & 31})", bit);
        if (opcode == 21)
        {
            int begin = xo >> 5, end = xo & 31;
            string value = begin == 0 && end == 31 - b ? $"uint32_t(r{t}) << {b}" :
                end == 31 && begin == 32 - b ? $"uint32_t(r{t}) >> {begin}" :
                $"ppc_rlwinm(r{t}, {b}, {begin}, {end})";
            return XenonAssign(a, value, bit);
        }
        if (opcode == 19 && xo == 193 && !bit && t == a && a == b) return $"clear_cr_bit({t});";
        if (opcode == 19 && xo == 449 && !bit) return $"set_cr_bit({t}, cr_bit({a}) | cr_bit({b}));";
        // Keep floating-point operations symbolic. Do not assume the host rounding or exception mode.
        if (opcode == 63 && !bit)
        {
            if (xo == 0 && (t & 3) == 0) return $"cr{t >> 2} = ppc_fcmpu(f{a}, f{b});";
            if (xo == 72 && a == 0) return $"f{t} = f{b};";
            if (xo == 12 && a == 0) return $"f{t} = ppc_frsp(f{b});";
            if (xo == 15 && a == 0) return $"f{t} = ppc_fctiwz(f{b});";
            if (xo is 20 or 21) return $"f{t} = ppc_{(xo == 20 ? "fsub" : "fadd")}(f{a}, f{b});";
        }
        if (opcode == 59 && !bit)
        {
            if ((xo & 31) == 25 && b == 0) return $"f{t} = ppc_fmuls(f{a}, f{xo >> 5});";
            if (xo is 20 or 21) return $"f{t} = ppc_{(xo == 20 ? "fsubs" : "fadds")}(f{a}, f{b});";
        }
        if (opcode != 31) return null;

        if (xo == 19 && a == 0 && b == 0 && !bit) return $"r{t} = pack_cr();";
        if (xo == 144 && !bit && (word & 0x00100800) == 0)
            return $"write_cr_fields(0x{(word >> 12) & 255:X2}, r{t});";
        if (!bit && b == 0 && a is 8 or 9 && xo is 339 or 467)
        {
            string reg = a == 8 ? "lr" : "ctr";
            return xo == 339 ? $"r{t} = {reg};" : $"{reg} = r{t};";
        }
        if (xo == 371 && !bit && b == 8 && a is 12 or 13)
            return a == 12 ? $"r{t} = read_timebase();" : $"r{t} = read_timebase() >> 32;";
        string indexed = a == 0 ? $"r{b}" : $"r{a} + r{b}";
        return xo switch
        {
            26 when b == 0 => XenonAssign(a, $"countl_zero(uint32_t(r{t}))", bit),
            8 => XenonAssign(t, $"sub_with_carry(r{b}, r{a}, xer.ca)", bit),
            10 => XenonAssign(t, $"add_with_carry(r{a}, r{b}, xer.ca)", bit),
            136 => XenonAssign(t, $"add_extended(~r{a}, r{b}, xer.ca)", bit),
            138 => XenonAssign(t, $"add_extended(r{a}, r{b}, xer.ca)", bit),
            23 when !bit => $"r{t} = load_u32({indexed});",
            151 when !bit => $"store_u32({indexed}, r{t});",
            40 => XenonAssign(t, $"r{b} - r{a}", bit),
            266 => XenonAssign(t, $"r{a} + r{b}", bit),
            235 => XenonAssign(t, $"sign_extend_32(r{a} * r{b})", bit),
            11 => XenonAssign(t, $"mul_high_u32(r{a}, r{b})", bit),
            459 => XenonAssign(t, $"divide_u32(r{a}, r{b})", bit),
            24 => XenonAssign(a, $"ppc_slw(r{t}, r{b})", bit),
            536 => XenonAssign(a, $"ppc_srw(r{t}, r{b})", bit),
            28 => XenonAssign(a, $"r{t} & r{b}", bit),
            316 => XenonAssign(a, $"r{t} ^ r{b}", bit),
            444 => XenonAssign(a, t == b ? $"r{t}" : $"r{t} | r{b}", bit),
            _ => null
        };
    }

    static string XenonAssign(int reg, string value, bool record) =>
        $"r{reg} = {value};" + (record ? $" cr0 = compare_s64(r{reg}, 0);" : "");
}
