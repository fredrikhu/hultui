using HultUI.Core.Platform;
using HultUI.Core.Spelling;
using Xunit;

namespace HultUI.Core.Tests.Spelling;

/// <summary>What is known of a text's words, and how it comes to be known (docs/design/SPELL-CHECK.md §3.2 and §3.4).</summary>
public class SpellingServiceTests : ISpellingFollower
{
    private readonly Queue<Action> _work = new(), _posted = new();
    private readonly SpellingService _spelling;
    private int _changed;

    public SpellingServiceTests()
    {
        _spelling = new SpellingService(_work.Enqueue, _posted.Enqueue, Timeout.InfiniteTimeSpan)
        {
            Checker = new WordListSpellChecker("en-US", "the", "color", "of", "text", "and", "word", "receive", "relieve"),
        };
        _spelling.Follow(this);
    }

    void ISpellingFollower.SpellingChanged() => _changed++;

    private void Settle()
    {
        while (_work.TryDequeue(out var work)) work();
        while (_posted.TryDequeue(out var posted)) posted();
    }

    private bool Find(string line, string? language, IReadOnlySet<string>? right, int typingAt, List<(int, int)> marks) =>
        _spelling.FindMarks(line, language, right, typingAt, typingAt, marks, out _);

    private string Marked(string line, string? language = null, IReadOnlySet<string>? right = null, int typingAt = -1)
    {
        var marks = new List<(int Start, int Length)>();
        Find(line, language, right, typingAt, marks);
        Settle();
        Assert.True(Find(line, language, right, typingAt, marks));
        return string.Join(' ', marks.Select(m => line.Substring(m.Start, m.Length)));
    }

    [Fact]
    public void AWordIsMarked_OnceTheAnswerIsThere()
    {
        var marks = new List<(int, int)>();
        Assert.False(Find("the colr", null, null, -1, marks));
        Assert.Empty(marks);
        Assert.Equal(0, _changed);

        Settle();

        Assert.Equal(1, _changed);   // both answers in one go
        Assert.True(Find("the colr", null, null, -1, marks));
        Assert.Equal([(4, 4)], marks);
        Assert.Empty(_work);         // and nobody is asked again
    }

    [Fact]
    public void AWordIsAskedAboutOnce_HoweverOftenItIsDrawnMeanwhile()
    {
        var checker = new Counting();
        _spelling.Checker = checker;
        var marks = new List<(int, int)>();
        for (int i = 0; i < 5; i++) Find("word word word", null, null, -1, marks);
        Settle();
        Assert.Equal(["word"], checker.Asked);
    }

    [Fact]
    public void WithoutAChecker_NothingIsWrong()
    {
        _spelling.Checker = null;
        Assert.Equal("", Marked("teh colr"));
        Assert.Empty(_spelling.Suggest("teh", null));
    }

    [Fact]
    public void WithoutADictionary_NothingIsWrong_AndNothingMoreIsAsked()
    {
        Assert.Equal("", Marked("teh colr", "fr"));
        Assert.True(Find("autre chose", "fr", null, -1, []));
        Assert.Empty(_work);
    }

    [Fact]
    public void AWordIsRight_WhenAnyOfTheUsersLanguagesHasIt()
    {
        _spelling.Checker = new WordListSpellChecker("en-US", "color").Add("sv", "smör");
        Assert.Equal("colr", Marked("color smör colr"));
        // A field known to be in one language is held to that one.
        Assert.Equal("color colr", Marked("color smör colr", "sv-SE"));
    }

    [Fact]
    public void TheAppsWords_AreRight()
    {
        Assert.Equal("Skia", Marked("the Skia text"));
        Assert.Equal("", Marked("the Skia text", right: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "skia" }));
        Assert.Equal("", Marked("the Skia text", right: new SortedSet<string> { "Skia" }));
    }

    [Theory]
    [InlineData(7, "")]       // at its end, where one types
    [InlineData(5, "")]
    [InlineData(4, "")]
    [InlineData(8, "teh")]    // past the space
    [InlineData(-1, "teh")]
    public void TheWordBeingTyped_IsNotMarkedYet(int caret, string marked) =>
        Assert.Equal(marked, Marked("the teh text", typingAt: caret));

    [Fact]
    public void TheWordBeingTyped_IsNotAskedAboutLetterByLetter()
    {
        var checker = new Counting();
        _spelling.Checker = checker;
        for (int i = 3; i <= 8; i++) Find("the receive"[..(i + 3)], null, null, i + 3, []);
        Settle();
        Assert.Equal(["the"], checker.Asked);
    }

    [Fact]
    public void ATextThatIsMostlyWrong_IsTakenAsAnotherLanguage()
    {
        Assert.Equal("", Marked("den gamla mannen och the text"));
        Assert.Equal("mannen och", Marked("the text mannen and och"));   // two of five
        // Too few words to tell by.
        Assert.Equal("den gamla mannen", Marked("den gamla mannen"));
    }

    [Fact]
    public void ATextInAnotherLanguage_ShowsNoMarksWhileItsAnswersComeIn()
    {
        var marks = new List<(int, int)>();
        Marked("den gamla");
        // Two known to be wrong, two not known yet.
        Assert.False(Find("den gamla mannen och", null, null, -1, marks));
        Assert.Empty(marks);
    }

    [Fact]
    public void AnIgnoredWord_IsRightEverywhere_AtOnce()
    {
        Assert.Equal("swapchain", Marked("the swapchain"));
        _changed = 0;
        _spelling.Ignore("swapchain");
        Assert.Equal(1, _changed);
        Assert.Equal("", Marked("the swapchain and Swapchain"));
    }

    [Fact]
    public void ALearnedWord_IsRightAtOnce_AndGoesToTheUsersDictionary()
    {
        var checker = (WordListSpellChecker)_spelling.Checker!;
        Assert.Equal("don’tcare", Marked("the don’tcare"));
        _spelling.Learn("don’tcare", null);
        Assert.Equal("", Marked("the don’tcare"));
        Assert.Equal(["don'tcare"], checker.Learned);
    }

    [Fact]
    public void Suggestions_AreOneFromEachDictionaryInTurn()
    {
        _spelling.Checker = new Suggesting(new()
        {
            ["en"] = ["a1", "both", "a3", "a4", "a5"],
            ["sv"] = ["b1", "both", "b3"],
        });
        Assert.Equal(["a1", "b1", "both", "a3", "b3"], _spelling.Suggest("x", null));
        Assert.Equal(["b1", "both", "b3"], _spelling.Suggest("x", "sv"));
    }

    [Fact]
    public void Suggestions_WriteTheApostropheAsTheTextDoes()
    {
        _spelling.Checker = new Suggesting(new() { ["en"] = ["don't"] });
        Assert.Equal(["don’t"], _spelling.Suggest("dont’", null));
        Assert.Equal(["don't"], _spelling.Suggest("dont", null));
    }

    [Fact]
    public void ACheckerThatIsSlow_DoesNotHoldTheMenuUp()
    {
        using var release = new ManualResetEventSlim();
        var spelling = new SpellingService(w => Task.Run(w), _posted.Enqueue, TimeSpan.FromMilliseconds(20))
        {
            Checker = new Suggesting(new() { ["en"] = ["late"] }) { Before = release.Wait },
        };
        Assert.Empty(spelling.Suggest("x", null));
        release.Set();
    }

    [Fact]
    public void AnotherChecker_StartsFromNothingKnown_AndLateAnswersAreDropped()
    {
        Find("the colour", null, null, -1, []);
        while (_work.TryDequeue(out var work)) work();   // answered, and not yet told
        _spelling.Checker = new WordListSpellChecker("en-GB", "colour");
        Assert.Equal("the", Marked("the colour"));
    }

    [Fact]
    public async Task TheDictionaries_AreToldForASetting_AsTheOtherQuestionsAre()
    {
        _spelling.Checker = new WordListSpellChecker("en-GB", "the").Add("sv", "och");
        var told = _spelling.Dictionaries();
        Assert.False(told.IsCompleted);   // not on this thread
        Settle();
        Assert.Equal(["en-GB", "sv"], await told);

        _spelling.Checker = null;
        Assert.Empty(await _spelling.Dictionaries());
    }

    [Fact]
    public void ACheckerThatFails_TellsTheApp_AndMarksNothing()
    {
        _spelling.Checker = new Suggesting(new() { ["en"] = [] }) { Before = () => throw new InvalidOperationException("mine") };
        Find("the colr", null, null, -1, []);
        while (_work.TryDequeue(out var work)) work();
        Assert.Equal("mine", Assert.Throws<InvalidOperationException>(_posted.Dequeue()).Message);
        var marks = new List<(int, int)>();
        Find("the colr", null, null, -1, marks);
        Assert.Empty(marks);
    }

    private sealed class Counting : ISpellChecker
    {
        public readonly List<string> Asked = [];
        public IReadOnlyList<string> Dictionaries => ["en"];
        public IReadOnlyList<string> DictionariesFor(string language) => [];
        public bool IsRight(string word, string dictionary) { Asked.Add(word); return true; }
        public IReadOnlyList<string> Suggest(string word, string dictionary) => [];
        public void Learn(string word, string dictionary) { }
    }

    private sealed class Suggesting(Dictionary<string, string[]> of) : ISpellChecker
    {
        public Action? Before { get; init; }
        public IReadOnlyList<string> Dictionaries => [.. of.Keys];
        public IReadOnlyList<string> DictionariesFor(string language) => [language];
        public bool IsRight(string word, string dictionary) { Before?.Invoke(); return false; }
        public IReadOnlyList<string> Suggest(string word, string dictionary) { Before?.Invoke(); return of[dictionary]; }
        public void Learn(string word, string dictionary) { }
    }
}
