using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HultUI.Core.Platform;
using HultUI.Core.Spelling;

namespace HultUI;

/// <summary>
/// Linux's spell-checker: Enchant 2, which GTK's apps use too, in front of the dictionaries the
/// distribution has packages for (hunspell-sv, hunspell-en-gb). The words a user adds are kept in
/// <c>~/.config/enchant</c>, for every app that uses it.
/// </summary>
/// <remarks>Loaded when the first word is asked about, not linked: a machine without the library has no
/// spell-checker, and <see cref="TryCreate"/> says why. Not thread-safe: Enchant's broker is not.</remarks>
internal sealed unsafe class EnchantSpellChecker : ISpellChecker
{
    private readonly nint _broker;
    private readonly List<string> _installed = [];
    // By language tag; 0 for one that did not open.
    private readonly Dictionary<string, nint> _open = new(StringComparer.OrdinalIgnoreCase);

    private readonly delegate* unmanaged<nint, byte*, nint> _requestDict;
    private readonly delegate* unmanaged<nint, byte*, nint, int> _check;
    private readonly delegate* unmanaged<nint, byte*, nint, nuint*, byte**> _suggest;
    private readonly delegate* unmanaged<nint, byte**, void> _freeStringList;
    private readonly delegate* unmanaged<nint, byte*, nint, void> _add;

    private EnchantSpellChecker(nint library, IEnumerable<string> userLanguages)
    {
        _requestDict = (delegate* unmanaged<nint, byte*, nint>)NativeLibrary.GetExport(library, "enchant_broker_request_dict");
        _check = (delegate* unmanaged<nint, byte*, nint, int>)NativeLibrary.GetExport(library, "enchant_dict_check");
        _suggest = (delegate* unmanaged<nint, byte*, nint, nuint*, byte**>)NativeLibrary.GetExport(library, "enchant_dict_suggest");
        _freeStringList = (delegate* unmanaged<nint, byte**, void>)NativeLibrary.GetExport(library, "enchant_dict_free_string_list");
        _add = (delegate* unmanaged<nint, byte*, nint, void>)NativeLibrary.GetExport(library, "enchant_dict_add");
        var list = (delegate* unmanaged<nint, delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, nint, void>, nint, void>)
            NativeLibrary.GetExport(library, "enchant_broker_list_dicts");

        // Never freed: the checker lives as long as the application.
        _broker = ((delegate* unmanaged<nint>)NativeLibrary.GetExport(library, "enchant_broker_init"))();
        var installed = GCHandle.Alloc(_installed);
        try { list(_broker, &OnDictionary, GCHandle.ToIntPtr(installed)); }
        finally { installed.Free(); }
        Dictionaries = SpellingLanguages.ForAll(userLanguages, _installed);
    }

    /// <summary>The checker, or null with the reason when Enchant can't be loaded here.</summary>
    public static EnchantSpellChecker? TryCreate(IEnumerable<string> userLanguages, out string? reason)
    {
        reason = null;
        if (!NativeLibrary.TryLoad("libenchant-2.so.2", out nint library))
        {
            reason = "Enchant isn't installed (the enchant2 or libenchant-2-2 package)";
            return null;
        }
        try
        {
            return new EnchantSpellChecker(library, userLanguages);
        }
        catch (EntryPointNotFoundException e)
        {
            reason = $"this Enchant is too old ({e.Message})";
            return null;
        }
    }

    // A dictionary is listed once for each provider that has it. Enchant names it as a locale: "sv_SE", "sr_Latn_RS".
    // Aspell's variants ("en-variant_0", "en_GB-ize") are left out: the plain one is listed beside them.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDictionary(byte* name, byte* provider, byte* description, byte* file, nint installed)
    {
        var all = (List<string>)GCHandle.FromIntPtr(installed).Target!;
        if (Marshal.PtrToStringUTF8((nint)name) is not { } tag || tag.AsSpan().ContainsAny('-', '@', '.')) return;
        tag = tag.Replace('_', '-');
        if (!all.Contains(tag)) all.Add(tag);
    }

    public IReadOnlyList<string> Dictionaries { get; }

    public IReadOnlyList<string> DictionariesFor(string language) => SpellingLanguages.For(language, _installed);

    public bool IsRight(string word, string dictionary)
    {
        if (Open(dictionary) is not (var dict and not 0)) return true;
        using var text = new Utf8(word);
        // 0 is right, above it wrong, below it an error: no answer is no mark.
        return _check(dict, text.Pointer, text.Length) <= 0;
    }

    public IReadOnlyList<string> Suggest(string word, string dictionary)
    {
        if (Open(dictionary) is not (var dict and not 0)) return [];
        using var text = new Utf8(word);
        nuint count = 0;
        byte** found = _suggest(dict, text.Pointer, text.Length, &count);
        if (found is null) return [];
        var all = new string[count];
        for (nuint i = 0; i < count; i++) all[i] = Marshal.PtrToStringUTF8((nint)found[i])!;
        _freeStringList(dict, found);
        return all;
    }

    public void Learn(string word, string dictionary)
    {
        if (Open(dictionary) is not (var dict and not 0)) return;
        using var text = new Utf8(word);
        _add(dict, text.Pointer, text.Length);
    }

    private nint Open(string dictionary)
    {
        if (_open.TryGetValue(dictionary, out nint dict)) return dict;
        using var tag = new Utf8(dictionary.Replace('-', '_'));
        return _open[dictionary] = _requestDict(_broker, tag.Pointer);
    }

    private readonly ref struct Utf8(string text)
    {
        public readonly byte* Pointer = (byte*)Marshal.StringToCoTaskMemUTF8(text);
        public nint Length => (nint)MemoryMarshal.CreateReadOnlySpanFromNullTerminated(Pointer).Length;
        public void Dispose() => Marshal.FreeCoTaskMem((nint)Pointer);
    }
}
