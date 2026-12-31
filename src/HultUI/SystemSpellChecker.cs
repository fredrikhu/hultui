using System.Globalization;
using System.Runtime.InteropServices;
using HultUI.Core.Platform;
using HultUI.Core.Spelling;

namespace HultUI;

/// <summary>
/// The machine's own spell-checker: Windows' (<see cref="WindowsSpellChecker"/>), Enchant on Linux
/// (<see cref="EnchantSpellChecker"/>), and none elsewhere, or where Enchant is not installed. Found on the first
/// question, off the UI thread: loading a dictionary takes from 3 to 60 ms (docs/design/SPELL-CHECK.md §7).
/// </summary>
internal sealed class SystemSpellChecker : ISpellChecker
{
    // Read here, on the UI thread: a pool thread need not have the culture an app set on this one.
    private readonly string _shownIn = CultureInfo.CurrentUICulture.Name;
    private readonly Lazy<ISpellChecker?> _checker;

    public SystemSpellChecker() => _checker = new(Find, LazyThreadSafetyMode.ExecutionAndPublication);

    private ISpellChecker? Find()
    {
        if (OperatingSystem.IsWindows()) return WindowsSpellChecker.TryCreate([.. UserLanguages.OnWindows(), _shownIn]);
        if (OperatingSystem.IsLinux()) return EnchantSpellChecker.TryCreate([.. UserLanguages.OnLinux(Environment.GetEnvironmentVariable), _shownIn], out _);
        return null;
    }

    public IReadOnlyList<string> Dictionaries => _checker.Value?.Dictionaries ?? [];
    public IReadOnlyList<string> DictionariesFor(string language) => _checker.Value?.DictionariesFor(language) ?? [];
    public bool IsRight(string word, string dictionary) => _checker.Value?.IsRight(word, dictionary) ?? true;
    public IReadOnlyList<string> Suggest(string word, string dictionary) => _checker.Value?.Suggest(word, dictionary) ?? [];
    public void Learn(string word, string dictionary) => _checker.Value?.Learn(word, dictionary);
}

/// <summary>The languages a user told the system they use, as language tags, the likeliest first.</summary>
internal static class UserLanguages
{
    private static readonly Guid IidGlobalizationPreferences = new("01BF4326-ED37-4E96-B0E9-C1340D1EA158");

    /// <summary>
    /// From the environment, as gettext reads it: LANGUAGE's list, then the locale of messages. Then the
    /// locale of dates: someone in Sweden with an English desktop has LANG=en_US and LC_TIME=sv_SE, and
    /// writes both.
    /// </summary>
    public static List<string> OnLinux(Func<string, string?> variable)
    {
        var tags = new List<string>();
        foreach (var name in variable("LANGUAGE")?.Split(':') ?? []) Add(name);
        var all = variable("LC_ALL");
        Add(First(all, variable("LC_MESSAGES"), variable("LANG")));
        Add(First(all, variable("LC_TIME"), variable("LANG")));
        return tags;

        static string? First(params ReadOnlySpan<string?> values)
        {
            foreach (var value in values)
                if (!string.IsNullOrEmpty(value)) return value;
            return null;
        }

        // "sv_SE.UTF-8", "ca_ES@valencia". "C" and "POSIX" are no language.
        void Add(string? locale)
        {
            if (locale is null) return;
            int end = locale.AsSpan().IndexOfAny('.', '@');
            var tag = (end < 0 ? locale : locale[..end]).Replace('_', '-');
            if (tag.Length is 0 or 1 || tag == "POSIX" || tags.Contains(tag)) return;
            tags.Add(tag);
        }
    }

    /// <summary>The list in Settings, Time &amp; language, Language. Empty when Windows does not say.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static List<string> OnWindows()
    {
        var tags = new List<string>();
        try
        {
            var preferences = WindowsToasts.WinRt.Factory<IGlobalizationPreferencesStatics>(
                "Windows.System.UserProfile.GlobalizationPreferences", IidGlobalizationPreferences);
            preferences.get_Languages(out var languages);
            languages.get_Size(out uint count);
            for (uint i = 0; i < count; i++)
            {
                languages.GetAt(i, out nint tag);
                tags.Add(WindowsToasts.WinRt.Take(tag));
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            // A Windows without the class (Server Core): the language the system is shown in is left.
        }
        return tags;
    }
}
