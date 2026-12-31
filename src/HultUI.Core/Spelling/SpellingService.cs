using System.Runtime.ExceptionServices;
using HultUI.Core.Platform;

namespace HultUI.Core.Spelling;

/// <summary>Told on the UI thread that more is known of the words, or that one became right.</summary>
internal interface ISpellingFollower
{
    void SpellingChanged();
}

/// <summary>
/// An application's spell-checking: what is known of each word so far, and the work off the UI thread that
/// finds out about the rest. Everything here is called on the UI thread, and the
/// checker never is (docs/design/SPELL-CHECK.md §3.2).
/// </summary>
/// <param name="work">Runs the action off the UI thread, soon.</param>
/// <param name="post">Runs the action on the UI thread.</param>
/// <param name="suggestionWait">How long <see cref="Suggest"/> may hold the UI thread up.</param>
internal sealed class SpellingService(Action<Action> work, Action<Action> post, TimeSpan suggestionWait)
{
    /// <summary>The most suggestions a menu shows.</summary>
    public const int MaxSuggestions = 5;

    // A text with this many words to check, more than half of them wrong, is in another language.
    private const int MinWordsToTellLanguage = 4;

    // More distinct words than anyone's texts hold; past it what is known is let go of and asked again.
    private const int MaxKnown = 20_000;

    private sealed class Answers
    {
        public readonly Dictionary<string, bool> Known = new(StringComparer.Ordinal);
        public readonly HashSet<string> Asked = new(StringComparer.Ordinal);
        /// <summary>There is no dictionary for the language: nothing is wrong, and nothing is asked.</summary>
        public bool NoDictionary;
    }

    private readonly record struct Question(ISpellChecker Checker, string Language, string Word);

    // By language; "" is the user's own languages.
    private readonly Dictionary<string, Answers> _answers = new(StringComparer.OrdinalIgnoreCase);
    // Learned or ignored in this run: right in every language, from the click on.
    private readonly HashSet<string> _passed = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(int Start, int Length)> _words = [];
    private ISpellChecker? _checker;

    // Between the UI thread and the work: held for a moment at a time.
    private readonly Lock _gate = new();
    private readonly List<Question> _questions = [];
    private readonly Queue<Action> _jobs = new();
    private bool _scheduled;
    private List<(ISpellChecker Checker, string Language, string Word, bool Right, bool NoDictionary)> _answered = [];

    // How many words were asked about and not told yet.
    private int _open;

    // Held for as long as the checker is asked: one thread at a time.
    private readonly Lock _asking = new();
    // Under _asking: each language's dictionaries, and whose they are.
    private readonly Dictionary<string, IReadOnlyList<string>> _dictionaries = new(StringComparer.OrdinalIgnoreCase);
    private ISpellChecker? _dictionariesOf;

    /// <summary>Who is asked. Null marks nothing. Another one starts from nothing known.</summary>
    public ISpellChecker? Checker
    {
        get => _checker;
        set
        {
            if (ReferenceEquals(_checker, value)) return;
            _checker = value;
            _answers.Clear();
            _open = 0;
            lock (_gate) _questions.Clear();
            Changed();
        }
    }

    // Weakly: a window that closes, or gets another root, unmounts nothing, and its fields would stay with it.
    private readonly List<WeakReference<ISpellingFollower>> _followers = [];

    /// <summary>The fields that are told, for tests.</summary>
    internal int FollowerCount => _followers.Count(f => f.TryGetTarget(out _));

    /// <summary>Tells the follower of what changes from now on, for as long as something else holds it.</summary>
    public void Follow(ISpellingFollower follower) => _followers.Add(new(follower));

    /// <summary>Tells it no more.</summary>
    public void Unfollow(ISpellingFollower follower) =>
        _followers.RemoveAll(f => !f.TryGetTarget(out var other) || other == follower);

    private void Changed()
    {
        bool gone = false;
        for (int i = 0; i < _followers.Count; i++)
            if (_followers[i].TryGetTarget(out var follower)) follower.SpellingChanged();
            else gone = true;
        if (gone) _followers.RemoveAll(f => !f.TryGetTarget(out _));
    }

    /// <summary>
    /// Puts the misspelled words of <paramref name="line"/> in <paramref name="marks"/>, first cleared. False when
    /// some of its words are not known yet: they are asked about, and the followers are told when they are.
    /// </summary>
    /// <param name="line">A whole line of the text (<see cref="SpellingWords.Find"/>).</param>
    /// <param name="language">The language the text is known to be in; null for the user's own.</param>
    /// <param name="right">Words that are right in this text whatever a dictionary says.</param>
    /// <param name="typedAt">Where the last character was typed; -1 for nowhere.</param>
    /// <param name="caret">Where the caret is. A word that holds both is being typed: it is not looked at yet.</param>
    /// <param name="askTyped">Asks about that word all the same, for the answer to be there when it is done.</param>
    /// <param name="marks">Gets the misspelled words, first to last.</param>
    /// <param name="typing">Whether there was a word being typed.</param>
    public bool FindMarks(ReadOnlySpan<char> line, string? language, IReadOnlySet<string>? right, int typedAt, int caret,
        List<(int Start, int Length)> marks, out bool typing, bool askTyped = false)
    {
        marks.Clear();
        typing = false;
        if (_checker is not { } checker) return true;
        var answers = AnswersFor(language);
        if (answers.NoDictionary) return true;

        _words.Clear();
        SpellingWords.Find(line, _words);
        int looked = 0, unknown = 0;
        foreach (var (start, length) in _words)
        {
            if (typedAt >= start && typedAt <= start + length && caret >= start && caret <= start + length)
            {
                typing = true;
                if (askTyped) IsRight(line.Slice(start, length), answers, checker, language ?? "", right);
                continue;
            }
            looked++;
            switch (IsRight(line.Slice(start, length), answers, checker, language ?? "", right))
            {
                case null: unknown++; break;
                case false: marks.Add((start, length)); break;
            }
        }
        // Mostly wrong: a text in a language there is no dictionary for. A word not known yet counts as
        // wrong here, or such a text would show its marks until the last answer is in.
        if (looked >= MinWordsToTellLanguage && marks.Count > 0 && (marks.Count + unknown) * 2 > looked) marks.Clear();
        return unknown == 0;
    }

    /// <summary>Waits for the words asked about so far, but not longer than a menu can.</summary>
    public void Settle()
    {
        if (_open == 0) return;
        var done = new ManualResetEventSlim();
        Do(() =>
        {
            try { AnswerAll(); }
            finally { done.Set(); }
        }, now: true);
        if (done.Wait(suggestionWait)) Take();
    }

    /// <summary>What a wrong word may have been meant to be, at most <see cref="MaxSuggestions"/>, one from each
    /// dictionary in turn. Waits for the checker, but not longer than the menu can: then there are none.</summary>
    public IReadOnlyList<string> Suggest(string word, string? language)
    {
        if (_checker is not { } checker) return [];
        IReadOnlyList<string> found = [];
        var done = new ManualResetEventSlim();
        Do(() =>
        {
            try { found = Merged(checker, language ?? "", word); }
            finally { done.Set(); }
        }, now: true);
        return done.Wait(suggestionWait) ? found : [];
    }

    /// <summary>The dictionaries a text with no language of its own is held to. Asked between the other questions:
    /// a checker answers one thread at a time.</summary>
    public Task<IReadOnlyList<string>> Dictionaries()
    {
        if (_checker is not { } checker) return Task.FromResult<IReadOnlyList<string>>([]);
        var told = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(() =>
        {
            try { told.SetResult(DictionariesFor(checker, "")); }
            catch (Exception e) { told.SetException(e); }
        });
        return told.Task;
    }

    /// <summary>Adds the word to the user's dictionary.</summary>
    public void Learn(string word, string? language)
    {
        if (_checker is not { } checker) return;
        Do(() =>
        {
            if (DictionariesFor(checker, language ?? "") is [var first, ..])
                checker.Learn(SpellingWords.Question(word), first);
        });
        Ignore(word);
    }

    /// <summary>Takes the word as right until the application closes.</summary>
    public void Ignore(string word)
    {
        _passed.Add(word);
        Changed();
    }

    private Answers AnswersFor(string? language)
    {
        if (!_answers.TryGetValue(language ?? "", out var answers)) _answers[language ?? ""] = answers = new Answers();
        return answers;
    }

    private bool? IsRight(ReadOnlySpan<char> word, Answers answers, ISpellChecker checker, string language,
        IReadOnlySet<string>? right)
    {
        if (answers.Known.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(word, out bool known))
            return known || _passed.GetAlternateLookup<ReadOnlySpan<char>>().Contains(word) || Has(right, word);
        if (answers.Asked.GetAlternateLookup<ReadOnlySpan<char>>().Contains(word)) return null;
        var question = word.ToString();
        answers.Asked.Add(question);
        _open++;
        lock (_gate) _questions.Add(new(checker, language, question));
        Start();
        return null;
    }

    private static bool Has(IReadOnlySet<string>? words, ReadOnlySpan<char> word) =>
        words is not null && (words is HashSet<string> set && set.TryGetAlternateLookup<ReadOnlySpan<char>>(out var lookup)
            ? lookup.Contains(word)
            : words.Contains(word.ToString()));

    private void Do(Action job, bool now = false)
    {
        lock (_gate) _jobs.Enqueue(job);
        // Someone waits for it: not behind a scheduler that this thread itself has to drive.
        if (now) _ = Task.Run(Work);
        else Start();
    }

    private void Start()
    {
        lock (_gate)
        {
            if (_scheduled) return;
            _scheduled = true;
        }
        work(Work);
    }

    // ──── Off the UI thread ────

    private void Work()
    {
        lock (_asking)
        {
            while (true)
            {
                Action? job;
                lock (_gate)
                {
                    _scheduled = false;
                    if (!_jobs.TryDequeue(out job) && _questions.Count == 0) return;
                }
                try
                {
                    if (job is not null) job();
                    else AnswerAll();
                }
                catch (Exception e)
                {
                    // The application's own checker failed: its exception, told like any other of its code.
                    var info = ExceptionDispatchInfo.Capture(e);
                    post(info.Throw);
                }
            }
        }
    }

    private void AnswerAll()
    {
        Question[] questions;
        lock (_gate)
        {
            questions = [.. _questions];
            _questions.Clear();
        }
        if (questions.Length == 0) return;
        var answers = new List<(ISpellChecker, string, string, bool, bool)>(questions.Length);
        foreach (var question in questions)
        {
            var dictionaries = DictionariesFor(question.Checker, question.Language);
            bool right = dictionaries.Count == 0;
            var word = SpellingWords.Question(question.Word);
            for (int i = 0; i < dictionaries.Count && !right; i++) right = question.Checker.IsRight(word, dictionaries[i]);
            answers.Add((question.Checker, question.Language, question.Word, right, dictionaries.Count == 0));
        }
        lock (_gate) _answered.AddRange(answers);
        post(Take);
    }

    private IReadOnlyList<string> Merged(ISpellChecker checker, string language, string word)
    {
        var lists = new List<IReadOnlyList<string>>();
        foreach (var dictionary in DictionariesFor(checker, language))
            lists.Add(checker.Suggest(SpellingWords.Question(word), dictionary));
        var merged = new List<string>();
        for (int i = 0; merged.Count < MaxSuggestions && lists.Exists(l => i < l.Count); i++)
            foreach (var list in lists)
            {
                if (i >= list.Count || merged.Count == MaxSuggestions) continue;
                // As the text writes its apostrophes.
                var suggestion = word.Contains('’') ? list[i].Replace('\'', '’') : list[i];
                if (!merged.Contains(suggestion)) merged.Add(suggestion);
            }
        return merged;
    }

    private IReadOnlyList<string> DictionariesFor(ISpellChecker checker, string language)
    {
        if (_dictionariesOf != checker)
        {
            _dictionaries.Clear();
            _dictionariesOf = checker;
        }
        if (!_dictionaries.TryGetValue(language, out var found))
            _dictionaries[language] = found = language.Length == 0 ? checker.Dictionaries : checker.DictionariesFor(language);
        return found;
    }

    // ──── Back on it ────

    private void Take()
    {
        List<(ISpellChecker Checker, string Language, string Word, bool Right, bool NoDictionary)> answered;
        lock (_gate)
        {
            if (_answered.Count == 0) return;   // Settle was before it
            (answered, _answered) = (_answered, []);
        }
        bool any = false;
        foreach (var (checker, language, word, right, noDictionary) in answered)
        {
            if (checker != _checker) continue;   // asked of the one before
            var of = AnswersFor(language);
            if (of.Asked.Remove(word)) _open--;
            if (of.Known.Count >= MaxKnown) of.Known.Clear();
            of.Known[word] = right;
            of.NoDictionary = noDictionary;
            any = true;
        }
        if (any) Changed();
    }
}
