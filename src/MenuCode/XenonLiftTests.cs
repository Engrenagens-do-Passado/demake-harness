namespace helengine.demake.unreal3;

internal static partial class Program
{
    static void XenonLiftTests(Action<bool> check)
    {
        static string LiftHex(string words) => XenonLift(0x82000000, Convert.FromHexString(words.Replace(" ", "")));
        string leaf = LiftHex("8064FFFC 38630002 90640008 4E800020");
        check(leaf.Contains("r3 = load_u32(r4 - 4);"));
        check(leaf.Contains("r3 = r3 + 2;"));
        check(leaf.Contains("store_u32(r4 + 8, r3);"));
        check(leaf.Contains("return; /* via lr */") && leaf.Contains("8200000C  4E800020"));
        string loop = LiftHex("2C03FFFF 4082FFFC 4BFFFFF1 48000012");
        check(loop.Contains("cr0 = compare_s32(r3, -1);"));
        check(loop.Contains("L_82000000:") && loop.Contains("if (!cr0.eq) goto L_82000000;"));
        check(loop.Contains("lr = 0x8200000C; sub_81FFFFF8();"));
        check(loop.Contains("jump_guest(0x00000010);"));
        string pic = LiftHex("48000005 7C6802A6");
        check(pic.Contains("lr = 0x82000004;") && !pic.Contains("sub_"));
        string shift = LiftHex("57C6F0BF 554A103A 4200FFF8");
        check(shift.Contains("r6 = uint32_t(r30) >> 2; cr0 = compare_s64(r6, 0);"));
        check(shift.Contains("r10 = uint32_t(r10) << 2;"));
        check(shift.Contains("if (--ctr != 0) goto L_82000000;"));
        string fields = LiftHex("3880FFFF 3C608200 7C852378 9421FFE0 7C0802A6 7C0803A6");
        check(fields.Contains("r4 = -1;") && fields.Contains("r3 = sign_extend_32(0x82000000);"));
        check(fields.Contains("r5 = r4;"));
        check(fields.Contains("store_u32(r1 - 32, r1); r1 = r1 - 32;"));
        check(fields.Contains("r0 = lr;") && fields.Contains("lr = r0;"));
        string arithmetic = LiftHex("7CC80034 20E80020 516A801E 7E328810 7D2F4910 7F7FD814");
        check(arithmetic.Contains("r8 = countl_zero(uint32_t(r6));"));
        check(arithmetic.Contains("r7 = sub_with_carry(32, r8, xer.ca);"));
        check(arithmetic.Contains("r10 = ppc_rlwimi(r10, r11, 16, 0, 15);"));
        check(arithmetic.Contains("r17 = sub_with_carry(r17, r18, xer.ca);"));
        check(arithmetic.Contains("r9 = add_extended(~r15, r9, xer.ca);"));
        check(arithmetic.Contains("r27 = add_with_carry(r31, r27, xer.ca);"));
        check(LiftHex("7F5ED114").Contains("r26 = add_extended(r30, r26, xer.ca);"));
        string cr = LiftHex("7D800026 7D810120 7D808120 4C411382");
        check(cr.Contains("r12 = pack_cr();") && cr.Contains("write_cr_fields(0x10, r12);"));
        check(cr.Contains("write_cr_fields(0x08, r12);") && cr.Contains("set_cr_bit(2, cr_bit(1) | cr_bit(2));"));
        string fp = LiftHex("FC0C4800 FC006090 EC0001F2 EC00402A FC00001E FD8C0028 FD806018 ED8C5028");
        check(fp.Contains("cr0 = ppc_fcmpu(f12, f9);") && fp.Contains("f0 = f12;"));
        check(fp.Contains("f0 = ppc_fmuls(f0, f7);") && fp.Contains("f0 = ppc_fadds(f0, f8);"));
        check(fp.Contains("f0 = ppc_fctiwz(f0);") && fp.Contains("f12 = ppc_fsub(f12, f0);"));
        check(fp.Contains("f12 = ppc_frsp(f12);") && fp.Contains("f12 = ppc_fsubs(f12, f10);"));
        check(LiftHex("FC006091 7CC80834 7D900026").Contains("unsupported: 3"));
        string gaps = LiftHex("00000000 84630004 4E800020 60000000");
        check(gaps.Contains("unsupported: 2") && gaps.Contains("unsupported(0x84630004);"));
        check(gaps.Contains("8200000C  60000000"));
        foreach (var pair in new[] { (0u, 0), (0u, 3), (2u, 4), (0xFFFFFFFCu, 8) })
        {
            try { XenonLift(pair.Item1, new byte[pair.Item2]); check(false); }
            catch (InvalidDataException) { check(true); }
        }
    }
}
