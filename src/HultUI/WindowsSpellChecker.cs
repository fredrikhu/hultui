using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using HultUI.Core.Platform;
using HultUI.Core.Spelling;
using HultUI.WindowsToasts;

namespace HultUI;

/// <summary>
/// Windows' spell-checker (spellcheck.h, Windows 8 and later). Its dictionaries come with the languages in Windows'
/// settings, and the words a user adds are kept in their profile, for every app that uses it.
/// </summary>
/// <remarks>
/// <para>In process and free-threaded: made and called on pool threads. It is asked about words, never
/// sentences, where it would mark parts of paths and repeated words.</para>
/// <para><c>IsSupported</c> is not used. It says yes to a region that has no dictionary, and
/// <c>CreateSpellChecker</c> then answers with another region's: American for "en-SE". Only
/// <c>SupportedLanguages</c> says what is there.</para>
/// <para>Every answer is read from its HRESULT. .NET would throw a different exception for each: a language that is
/// not there is an <see cref="ArgumentException"/>.</para>
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsSpellChecker : ISpellChecker
{
    private static readonly Guid SpellCheckerFactory = new("7AB36653-1796-484B-BDFA-E74F1DB7C1DC");
    private static readonly Guid IidSpellCheckerFactory = new("8E018A9D-2415-4677-BF08-794EA61F94BB");
    private const uint InProcessServer = 1;

    private readonly ISpellCheckerFactory _factory;
    private readonly IReadOnlyList<string> _installed;
    private readonly Dictionary<string, IWindowsSpellChecker?> _open = new(StringComparer.OrdinalIgnoreCase);

    private WindowsSpellChecker(ISpellCheckerFactory factory, IReadOnlyList<string> installed, IEnumerable<string> userLanguages)
    {
        _factory = factory;
        _installed = installed;
        Dictionaries = SpellingLanguages.ForAll(userLanguages, _installed);
    }

    /// <summary>The checker, or null on a Windows without one (Server Core).</summary>
    public static WindowsSpellChecker? TryCreate(IEnumerable<string> userLanguages)
    {
        if (CoCreateInstance(SpellCheckerFactory, 0, InProcessServer, IidSpellCheckerFactory, out nint made) < 0) return null;
        try
        {
            var factory = (ISpellCheckerFactory)WinRt.Wrappers.GetOrCreateObjectForComInstance(made, CreateObjectFlags.None);
            return factory.SupportedLanguages(out var installed) < 0 || installed is null ? null
                : new WindowsSpellChecker(factory, Strings(installed), userLanguages);
        }
        finally
        {
            Marshal.Release(made);
        }
    }

    public IReadOnlyList<string> Dictionaries { get; }

    public IReadOnlyList<string> DictionariesFor(string language) => SpellingLanguages.For(language, _installed);

    // No answer is no mark. S_OK and an error, or S_FALSE at the end of them, which is at once for a right word.
    public bool IsRight(string word, string dictionary) =>
        Open(dictionary) is not { } checker || checker.Check(word, out var errors) < 0 || errors is null
        || errors.Next(out var error) != 0 || error is null;

    public IReadOnlyList<string> Suggest(string word, string dictionary) =>
        Open(dictionary) is { } checker && checker.Suggest(word, out var found) >= 0 && found is not null ? Strings(found) : [];

    /// <summary>Windows writes the word to the user's list on disk, and its checkers read it from there: one asked in the
    /// moment after may not know it yet. Where the list cannot be written the word is right until the app closes.</summary>
    public void Learn(string word, string dictionary) => Open(dictionary)?.Add(word);

    // Null for a language that is not there, or was removed since.
    private IWindowsSpellChecker? Open(string dictionary)
    {
        if (_open.TryGetValue(dictionary, out var open)) return open;
        return _open[dictionary] = _factory.CreateSpellChecker(dictionary, out open) < 0 ? null : open;
    }

    private static List<string> Strings(IEnumString strings)
    {
        var all = new List<string>();
        while (strings.Next(1, out nint text, out uint got) == 0 && got == 1)
        {
            all.Add(Marshal.PtrToStringUni(text)!);
            Marshal.FreeCoTaskMem(text);
        }
        return all;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint made);
}

// The methods in the order of the Windows SDK's spellcheck.h, up to the last one HultUI calls; the IIDs are from it too.

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("8E018A9D-2415-4677-BF08-794EA61F94BB")]
internal partial interface ISpellCheckerFactory
{
    [PreserveSig]
    int SupportedLanguages(out IEnumString? languages);
    [PreserveSig]
    int IsSupported(string languageTag, out int supported);
    [PreserveSig]
    int CreateSpellChecker(string languageTag, out IWindowsSpellChecker? checker);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B")]
internal partial interface IWindowsSpellChecker
{
    [PreserveSig]
    int LanguageTag(out string? tag);
    [PreserveSig]
    int Check(string text, out IEnumSpellingError? errors);
    [PreserveSig]
    int Suggest(string word, out IEnumString? suggestions);
    [PreserveSig]
    int Add(string word);
}

[GeneratedComInterface, Guid("803E3BD4-2828-4410-8290-418D1D73C762")]
internal partial interface IEnumSpellingError
{
    [PreserveSig]
    int Next(out ISpellingError? value);
}

[GeneratedComInterface, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3")]
internal partial interface ISpellingError
{
    uint StartIndex();
    uint Length();
}

[GeneratedComInterface, Guid("00000101-0000-0000-C000-000000000046")]
internal partial interface IEnumString
{
    [PreserveSig]
    int Next(uint count, out nint text, out uint got);
}

// windows.system.userprofile.h
[GeneratedComInterface, Guid("01BF4326-ED37-4E96-B0E9-C1340D1EA158")]
internal partial interface IGlobalizationPreferencesStatics : IInspectable
{
    void get_Calendars(out nint value);
    void get_Clocks(out nint value);
    void get_Currencies(out nint value);
    void get_Languages(out IStringVectorView value);
}

/// <summary>IVectorView&lt;String&gt;: its parameterized IID from the SDK header.</summary>
[GeneratedComInterface, Guid("2F13C006-A03A-5F69-B090-75A43E33423E")]
internal partial interface IStringVectorView : IInspectable
{
    void GetAt(uint index, out nint item);
    void get_Size(out uint size);
}
