namespace Lattice.Core.Reading;

/// <summary>Operand sizes of the IL opcodes (ECMA-335 partition III), and what a token operand
/// means. Checked against <c>System.Reflection.Emit.OpCodes</c> by the tests.</summary>
internal static class Il
{
    public enum Operand { None, Byte, Short, Int, Long, Token, Switch }

    /// <summary>The operand of <paramref name="op"/>: a one-byte opcode, or <c>0xFE00 | second byte</c>.</summary>
    public static Operand Of(int op) => op switch
    {
        >= 0x0E and <= 0x13 => Operand.Byte,             // ldarg.s .. stloc.s
        0x1F => Operand.Byte,                             // ldc.i4.s
        0x20 or 0x22 => Operand.Int,                      // ldc.i4, ldc.r4
        0x21 or 0x23 => Operand.Long,                     // ldc.i8, ldc.r8
        0x27 or 0x28 or 0x29 => Operand.Token,            // jmp, call, calli
        >= 0x2B and <= 0x37 => Operand.Byte,              // short branches
        >= 0x38 and <= 0x44 => Operand.Int,               // long branches
        0x45 => Operand.Switch,
        0x6F or >= 0x70 and <= 0x75 => Operand.Token,     // callvirt, cpobj, ldobj, ldstr, newobj, castclass, isinst
        0x79 or >= 0x7B and <= 0x81 => Operand.Token,     // unbox, ldfld .. stobj
        0x8C or 0x8D or 0x8F => Operand.Token,            // box, newarr, ldelema
        0xA3 or 0xA4 or 0xA5 => Operand.Token,            // ldelem, stelem, unbox.any
        0xC2 or 0xC6 or 0xD0 => Operand.Token,            // refanyval, mkrefany, ldtoken
        0xDD => Operand.Int,                              // leave
        0xDE => Operand.Byte,                             // leave.s
        0xFE06 or 0xFE07 => Operand.Token,                // ldftn, ldvirtftn
        >= 0xFE09 and <= 0xFE0E => Operand.Short,         // ldarg .. stloc
        0xFE12 or 0xFE19 => Operand.Byte,                 // unaligned., no.
        0xFE15 or 0xFE16 or 0xFE1C => Operand.Token,      // initobj, constrained., sizeof
        _ => Operand.None,
    };

    /// <summary>What a token after <paramref name="op"/> is a reference of; None for the two whose
    /// token names no type (a user string, a call site's signature).</summary>
    public static RefKind KindOf(int op) => op switch
    {
        0x72 or 0x29 => RefKind.None,                     // ldstr, calli
        0x28 or 0x6F or 0x27 or 0xFE06 or 0xFE07 => RefKind.Calls,
        0x73 or 0x8D => RefKind.Creates,
        _ => RefKind.Uses,
    };
}
