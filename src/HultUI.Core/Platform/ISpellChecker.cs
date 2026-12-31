namespace HultUI.Core.Platform;

/// <summary>
/// Says whether a word is spelled right and what it may have been meant to be: the system's
/// spell-checker, or an application's own (<c>Application.SpellChecker</c>). It is asked about one word at a
/// time; which words of a text are worth asking about is HultUI's to say (docs/design/SPELL-CHECK.md §3.3).
/// </summary>
/// <remarks>
/// <para><b>Threads.</b> Every member is called off the UI thread, by one thread at a time and not always
/// the same one. A slow answer holds nothing up: the text is drawn, and marked once the answer is there.</para>
/// <para>A dictionary is named by its language tag, as in <c>Element.Language</c>: "en-GB", "sv".</para>
/// </remarks>
public interface ISpellChecker
{
    /// <summary>The dictionaries for the languages this user writes, the likeliest first. A word is right
    /// when any of them has it. Empty when there is none, and then nothing is marked. Read once.</summary>
    IReadOnlyList<string> Dictionaries { get; }

    /// <summary>The dictionaries for a text known to be in <paramref name="language"/>: usually one, more when
    /// only other regions of the language have one, none when there is none for it.</summary>
    IReadOnlyList<string> DictionariesFor(string language);

    /// <summary>Whether <paramref name="dictionary"/> has the word.</summary>
    bool IsRight(string word, string dictionary);

    /// <summary>What a wrong word may have been meant to be, the likeliest first.</summary>
    IReadOnlyList<string> Suggest(string word, string dictionary);

    /// <summary>Adds the word to the user's own words, for good. Does nothing where they cannot be kept.</summary>
    void Learn(string word, string dictionary);
}

/// <summary>A spell-checker that knows the words it is given: for tests, which then depend on no dictionary
/// of the machine they run on, and for an application with a word list of its own.</summary>
public sealed class WordListSpellChecker : ISpellChecker
{
    private readonly object _lock = new();
    private readonly List<string> _dictionaries = [];
    private readonly Dictionary<string, HashSet<string>> _words = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string[]> _suggestions = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _learned = [];

    /// <summary>One dictionary, with <paramref name="words"/>. Upper and lower case are the same.</summary>
    public WordListSpellChecker(string language, params string[] words) => Add(language, words);

    /// <summary>Adds words to a dictionary, or another dictionary.</summary>
    public WordListSpellChecker Add(string language, params string[] words)
    {
        lock (_lock)
        {
            if (!_words.TryGetValue(language, out var known))
            {
                _words[language] = known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _dictionaries.Add(language);
            }
            known.UnionWith(words);
        }
        return this;
    }

    /// <summary>What to suggest for a wrong word.</summary>
    public WordListSpellChecker Suggesting(string word, params string[] suggestions)
    {
        lock (_lock) _suggestions[word] = suggestions;
        return this;
    }

    /// <summary>The words <see cref="Learn"/> was given, oldest first.</summary>
    public IReadOnlyList<string> Learned { get { lock (_lock) return [.. _learned]; } }

    public IReadOnlyList<string> Dictionaries { get { lock (_lock) return [.. _dictionaries]; } }

    public IReadOnlyList<string> DictionariesFor(string language)
    {
        lock (_lock) return Spelling.SpellingLanguages.For(language, _dictionaries);
    }

    public bool IsRight(string word, string dictionary)
    {
        lock (_lock) return _words.TryGetValue(dictionary, out var known) && known.Contains(word);
    }

    public IReadOnlyList<string> Suggest(string word, string dictionary)
    {
        lock (_lock)
            return !_suggestions.TryGetValue(word, out var all) ? []
                : Array.FindAll(all, s => _words.TryGetValue(dictionary, out var known) && known.Contains(s));
    }

    public void Learn(string word, string dictionary)
    {
        Add(dictionary, word);
        lock (_lock) _learned.Add(word);
    }
}
