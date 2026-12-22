using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using HultUI.Core.Localization;

namespace HultUI.Headless.Tests;

/// <summary>
/// A made-up language: every string of a <see cref="StringTable"/> in English between « and », and a
/// note of which were asked for. It is made from the table's own members as the test runs, so a string
/// added to the table is in it at once. Text a control shows without the marks did not come from the table.
/// </summary>
public static partial class MarkedStrings
{
    /// <summary>The members asked for since the last <see cref="Use"/>.</summary>
    public static readonly HashSet<string> Asked = [];

    /// <summary>What the overrides call.</summary>
    public static string Mark(string text, string member)
    {
        lock (Asked) Asked.Add(member);
        return "«" + text + "»";
    }

    private static readonly HultUIStrings Table = (HultUIStrings)Activator.CreateInstance(Derive(typeof(HultUIStrings)))!;

    /// <summary>The app is in the made-up language until the result is disposed, then in English.</summary>
    public static IDisposable Use()
    {
        lock (Asked) Asked.Clear();
        Strings.Use(Table);
        return new English();
    }

    private sealed class English : IDisposable
    {
        public void Dispose() => Strings.Use(new HultUIStrings());
    }

    /// <summary>The table's strings, as <see cref="Asked"/> names them.</summary>
    public static IEnumerable<string> Members => Virtuals(typeof(HultUIStrings)).Select(Name).Distinct();

    private static string Name(MethodInfo method) => method.Name.StartsWith("get_", StringComparison.Ordinal) ? method.Name[4..] : method.Name;

    private static IEnumerable<MethodInfo> Virtuals(Type table) =>
        table.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(m => m is { IsVirtual: true, IsFinal: false } && m.ReturnType == typeof(string));

    private static Type Derive(Type table)
    {
        var type = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Marked"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("Marked").DefineType("Marked" + table.Name, TypeAttributes.Public, table);
        foreach (var method in Virtuals(table))
        {
            var parameters = method.GetParameters();
            var over = type.DefineMethod(method.Name, MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
                typeof(string), [.. parameters.Select(p => p.ParameterType)]);
            var il = over.GetILGenerator();
            for (int i = 0; i <= parameters.Length; i++) il.Emit(OpCodes.Ldarg, i);
            il.Emit(OpCodes.Call, method);
            il.Emit(OpCodes.Ldstr, Name(method));
            il.Emit(OpCodes.Call, typeof(MarkedStrings).GetMethod(nameof(Mark))!);
            il.Emit(OpCodes.Ret);
            type.DefineMethodOverride(over, method);
        }
        return type.CreateType();
    }

    /// <summary>What of <paramref name="text"/> is outside the marks and has letters in it; null when
    /// nothing is. The names of keys are left out: they are translated with the shortcuts (plan 25, step
    /// 1.3c).</summary>
    public static string? Unmarked(string text)
    {
        string rest = text, before;
        do { before = rest; rest = Marked().Replace(rest, ""); } while (rest != before);
        rest = Keys().Replace(rest, "");
        return rest.Any(char.IsLetter) ? rest : null;
    }

    [GeneratedRegex("«[^«»]*»")]
    private static partial Regex Marked();

    [GeneratedRegex(@"\b((Ctrl|Alt|Shift)(\+(Ctrl|Alt|Shift|Enter|[A-Z0-9]\b))*|Esc|Enter|[np](?= / ))\b")]
    private static partial Regex Keys();
}
