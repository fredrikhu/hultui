using System.Globalization;
using System.Text.RegularExpressions;
using HultUI;
using HultUI.Core.Platform;
using Junction.Git;

namespace Junction;

/// <summary>
/// Spell-checking in what is written here for other people to read: commit messages, merge requests, and
/// review comments. A repository has a language of its own, which no dictionary knows, and its file names hold much of
/// it: with their words taken as right, 81 % of this repository's own commit messages are without a mark, and
/// 65 % without them (docs/design/SPELL-CHECK.md §3.3).
/// </summary>
public partial class JunctionApp
{
    // Past this many new files (a checkout nobody ignored), the words are not worth the time on the UI thread.
    private const int MaxNewFilesRead = 500;

    private readonly KeyedAsyncLoader<string, bool> _wordLoaders = new(false, comparer: PathComparer);

    /// <summary>The words of each repository's file names. A set only grows, so a field that has it need not be told.</summary>
    private readonly Dictionary<string, HashSet<string>> _repoWords = new(PathComparer);

    /// <summary>The machine's own checker, kept for when the setting is turned on again.</summary>
    private readonly ISpellChecker? _spellChecker;

    /// <summary>The languages checked, named; null until they are known. Asked for once, by the Options.</summary>
    private string[]? _spellingLanguages;
    private bool _askedSpellingLanguages;

    /// <summary>Off is an application without a checker: every field follows at once, those in a kept row of a
    /// diff too, and nothing is asked.</summary>
    private void FollowSpellingSetting() => _app.SpellChecker = _settings.General.CheckSpelling ? _spellChecker : null;

    private void ToggleCheckSpelling()
    {
        _settings.General.CheckSpelling = !_settings.General.CheckSpelling;
        FollowSpellingSetting();
        Persist();
        MarkDirty();
    }

    /// <summary>What the setting says under its name. The languages are the point: someone who writes a language
    /// with no dictionary sees no marks, and would take it that all is right.</summary>
    private string SpellingDescription()
    {
        const string what = "Underline misspelled words in commit messages, merge requests and comments.";
        if (!_settings.General.CheckSpelling) return what;
        if (!_askedSpellingLanguages)
        {
            _askedSpellingLanguages = true;
            LoadSpellingLanguages();
        }
        return _spellingLanguages is { } languages ? what + " " + SpellingLanguagesText(languages, OperatingSystem.IsWindows()) : what;
    }

    private async void LoadSpellingLanguages()
    {
        var tags = await _app.GetSpellingDictionariesAsync();
        _spellingLanguages = [.. tags.Select(LanguageName).Distinct()];
        MarkDirty();
    }

    internal static string SpellingLanguagesText(string[] languages, bool windows)
    {
        var other = windows ? "add it in Windows' language settings" : "install its Hunspell dictionary";
        return languages switch
        {
            [] when windows => "Nothing is checked now: Windows has no dictionary for your languages. Add one in its language settings and start Junction again.",
            [] => "Nothing is checked now: no dictionary was found for your languages. Install Enchant and your language's Hunspell dictionary, and start Junction again.",
            [var one] => $"Checked: {one}. For another language, {other} and start Junction again.",
            _ => $"Checked: {string.Join(", ", languages[..^1])} and {languages[^1]}. For another language, {other} and start Junction again.",
        };
    }

    /// <summary>"en-GB": English (United Kingdom). The tag itself for a language .NET has no name for.</summary>
    internal static string LanguageName(string tag)
    {
        try { return CultureInfo.GetCultureInfo(tag).EnglishName; }
        catch (CultureNotFoundException) { return tag; }
    }

    /// <summary>The words that are right in a text about the repository. Read from the index the first time, off the
    /// UI thread; the build that asks is made again when they are there.</summary>
    private IReadOnlySet<string> RepoWords(string path)
    {
        var words = RepoWordSet(path);
        var loader = _wordLoaders.For(path);
        HashSet<string>? read = null;
        loader.Load(path, () =>
        {
            read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddWordsOf(System.IO.Path.GetFileName(path.TrimEnd('/', '\\')), read);
            AddWordsOf(RepoFor(path).FileNames(), read);
            return true;
        }, onLoaded: _ => words.UnionWith(read!));
        _ = loader.Value;
        return words;
    }

    /// <summary>A file that is new is in no index yet, and the commit that adds it names it.</summary>
    private void TakeWordsOfNewFiles(string path, ChangesData data)
    {
        var words = RepoWordSet(path);
        foreach (var file in data.Staged.Concat(data.Unstaged)
            .Where(f => f.Kind is FileChangeKind.Added or FileChangeKind.Untracked or FileChangeKind.Renamed).Take(MaxNewFilesRead))
            AddWordsOf(file.Path, words);
    }

    private HashSet<string> RepoWordSet(string path)
    {
        if (!_repoWords.TryGetValue(path, out var words))
            _repoWords[path] = words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return words;
    }

    /// <summary>"src/HultUI.Core/TextAreaElement.cs": Core, Text, Area, Element. Two letters are no word to learn
    /// from a file name, as none that short is checked.</summary>
    internal static void AddWordsOf(string names, HashSet<string> words)
    {
        var known = words.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var match in WordInName().EnumerateMatches(names))
            if (match.Length > 2) known.Add(names.AsSpan(match.Index, match.Length));
    }

    [GeneratedRegex(@"\p{Lu}+(?!\p{Ll})|\p{Lu}?\p{Ll}+")]
    private static partial Regex WordInName();
}
