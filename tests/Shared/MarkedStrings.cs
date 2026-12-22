using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using HultUI.Core.Localization;

namespace HultUI.Testing;

/// <summary>
/// A made-up language: every string of a <see cref="StringTable"/> in English between « and », and a
/// note of which were asked for. It is made from the table's own members as the test runs, so a string
/// added to the table is in it at once. Text a control shows without the marks did not come from a table.
/// The tables are the process's: the test project must not run tests at the same time.
/// </summary>
public static partial class MarkedStrings
{
    // The members asked for since the last Use, as "Table.Member".
    private static readonly HashSet<string> s_asked = [];
    private static readonly Dictionary<Type, StringTable> s_tables = [];

    /// <summary>What the overrides call.</summary>
    public static string? Mark(string? text, string member)
    {
        lock (s_asked) s_asked.Add(member);
        return text is null ? null : "«" + text + "»";
    }

    /// <summary>HultUI's own text is in the made-up language until the result is disposed, then in English.</summary>
    public static IDisposable Use() => new Spoken([Table(typeof(HultUIStrings))], [new HultUIStrings()]);

    /// <summary>The same with a package's table.</summary>
    public static IDisposable Use<T>() where T : StringTable, new() =>
        new Spoken([Table(typeof(HultUIStrings)), Table(typeof(T))], [new HultUIStrings(), new T()]);

    private sealed class Spoken : IDisposable
    {
        private readonly StringTable[] _english;

        public Spoken(StringTable[] marked, StringTable[] english)
        {
            _english = english;
            lock (s_asked) s_asked.Clear();
            Strings.Use(marked);
        }

        public void Dispose() => Strings.Use(_english);
    }

    /// <summary>The table's strings nothing has asked for since the last <see cref="Use()"/>.</summary>
    public static IEnumerable<string> NotAsked<T>() where T : StringTable
    {
        lock (s_asked) return [.. Virtuals(typeof(T)).Where(m => !s_asked.Contains(Key(typeof(T), m))).Select(Name).Distinct()];
    }

    private static string Name(MethodInfo method) => method.Name.StartsWith("get_", StringComparison.Ordinal) ? method.Name[4..] : method.Name;

    private static string Key(Type table, MethodInfo method) => table.Name + "." + Name(method);

    private static StringTable Table(Type table) =>
        s_tables.TryGetValue(table, out var made) ? made : s_tables[table] = (StringTable)Activator.CreateInstance(Derive(table))!;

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
            for (int i = 0; i <= parameters.Length; i++) il.Emit(OpCodes.Ldarg, (short)i);
            il.Emit(OpCodes.Call, method);
            il.Emit(OpCodes.Ldstr, Key(table, method));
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
