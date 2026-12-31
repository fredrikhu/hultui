using System.Text.RegularExpressions;
using HultUI;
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
