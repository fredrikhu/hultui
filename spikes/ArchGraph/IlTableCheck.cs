using System.Reflection;
using System.Reflection.Emit;

namespace ArchGraph;

/// <summary>Compares Il.Operand with System.Reflection.Emit.OpCodes' operand types (debug aid).</summary>
static class IlTableCheck
{
    public static int Run()
    {
        int bad = 0;
        foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var oc = (OpCode)f.GetValue(null)!;
            int value = (ushort)oc.Value;
            var expected = oc.OperandType switch
            {
                OperandType.InlineNone => Il.Kind.None,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => Il.Kind.Byte,
                OperandType.InlineVar => Il.Kind.Short,
                OperandType.InlineBrTarget or OperandType.InlineI or OperandType.ShortInlineR => Il.Kind.Int,
                OperandType.InlineI8 or OperandType.InlineR => Il.Kind.Long,
                OperandType.InlineSwitch => Il.Kind.Switch,
                _ => Il.Kind.Token,
            };
            var mine = Il.Operand(value);
            if (mine != expected) { bad++; Console.WriteLine($"{oc.Name} {value:X}: mine {mine}, OpCodes {expected} ({oc.OperandType})"); }
        }
        Console.WriteLine($"{bad} mismatches");
        return bad == 0 ? 0 : 1;
    }
}
