using System.Runtime.InteropServices;
using HultUI.Core.Platform;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>The application's spell-checker, and the systems' own with the dictionaries of the machine the test
/// runs on (docs/design/SPELL-CHECK.md §3.1).</summary>
public class SpellCheckerTests
{
    [Fact]
    public void AHeadlessSession_HasNoneUntilTheTestGivesOne()
    {
        using var session = HeadlessSession.Create();
        Assert.Null(session.Application.SpellChecker);

        var mine = new WordListSpellChecker("en", "the");
        session.Application.SpellChecker = mine;
        Assert.Same(mine, session.Application.SpellChecker);
    }

    [Fact]
    public void InAHeadlessSession_TheAnswersAreThereAfterAFrame()
    {
        using var session = HeadlessSession.Create();
        session.Application.SpellChecker = new WordListSpellChecker("en", "the", "text").Suggesting("teh", "the");
        var spelling = session.Application.Spelling;
        var marks = new List<(int Start, int Length)>();

        Assert.False(spelling.FindMarks("teh text", null, null, -1, -1, marks, out _));
        session.PumpFrame();
        Assert.True(spelling.FindMarks("teh text", null, null, -1, -1, marks, out _));
        Assert.Equal([(0, 3)], marks);

        // Suggestions are for a menu that opens now: no frame between, also with work waiting for one.
        spelling.FindMarks("another", null, null, -1, -1, marks, out _);
        Assert.Equal(["the"], spelling.Suggest("teh", null));
    }

    [Theory]
    [InlineData("en_US.UTF-8", null, null, null, null, "en-US")]
    [InlineData("en_US.UTF-8", "sv:en_GB", null, null, null, "sv en-GB en-US")]
    [InlineData("en_US.UTF-8", null, "sv_SE.UTF-8", null, null, "en-US sv-SE")]
    [InlineData("en_US.UTF-8", null, "sv_SE.UTF-8", "de_DE", null, "de-DE sv-SE")]
    [InlineData("en_US.UTF-8", null, "sv_SE.UTF-8", "de_DE", "fr_FR", "fr-FR")]
    [InlineData("C.UTF-8", null, "", null, null, "")]
    [InlineData("POSIX", null, null, null, null, "")]
    [InlineData("ca_ES@valencia", null, null, null, null, "ca-ES")]
    [InlineData(null, null, null, null, null, "")]
    public void OnLinux_TheUsersLanguages_AreTheLocales(string? lang, string? language, string? time, string? messages, string? all, string tags)
    {
        var found = UserLanguages.OnLinux(name => name switch
        {
            "LANG" => lang, "LANGUAGE" => language, "LC_TIME" => time, "LC_MESSAGES" => messages, "LC_ALL" => all, _ => null,
        });
        Assert.Equal(tags, string.Join(' ', found));
    }

    [SystemDictionaryFact("en-US")]
    public void TheSystemsChecker_KnowsAWordFromAMistake()
    {
        var checker = Create("en-US")!;
        Assert.Equal(["en-US"], checker.Dictionaries);
        foreach (var right in new[] { "the", "The", "receive", "color", "don't", "naive" })
            Assert.True(checker.IsRight(right, "en-US"), right);
        foreach (var wrong in new[] { "teh", "recieve", "colour", "qwxyz" })
            Assert.False(checker.IsRight(wrong, "en-US"), wrong);
        Assert.Contains("receive", checker.Suggest("recieve", "en-US"));
    }

    [SystemDictionaryFact("en-US")]
    public void ALanguageTheSystemLacks_IsNoMistake()
    {
        var checker = Create("tlh", "en-US")!;   // Klingon
        Assert.Equal(["en-US"], checker.Dictionaries);
        Assert.Empty(checker.DictionariesFor("tlh"));
        Assert.True(checker.IsRight("teh", "tlh"));
        Assert.Empty(checker.Suggest("teh", "tlh"));
        checker.Learn("teh", "tlh");
    }

    [SystemDictionaryFact("en-US", "en-GB")]
    public void EnglishInACountryWithoutADictionary_IsRightBothWays()
    {
        // Windows says it supports en-SE, and hands out the American one.
        var checker = Create("en-SE")!;
        Assert.Equal(["en-US", "en-GB"], checker.Dictionaries);
        Assert.True(checker.IsRight("colour", "en-GB"));
        Assert.False(checker.IsRight("colour", "en-US"));
        // One who chose British is held to it.
        Assert.Equal(["en-GB"], Create("en-GB")!.Dictionaries);
        Assert.False(checker.IsRight("color", "en-GB"));
    }

    [SystemDictionaryFact("sv-SE")]
    public void SwedishIsCheckedInSwedish()
    {
        var checker = Create("sv-SE")!;
        Assert.True(checker.IsRight("smör", "sv-SE"));
        Assert.False(checker.IsRight("smröggås", "sv-SE"));
        Assert.Contains("smörgås", checker.Suggest("smörgos", "sv-SE"));
    }

    [SystemDictionaryFact("en-US", WritesToTheUsersWords = true)]
    public void ALearnedWord_IsKept()
    {
        string? folder = null;
        if (OperatingSystem.IsLinux())
        {
            // Enchant reads the C library's environment, which .NET's own setter does not write.
            folder = Directory.CreateTempSubdirectory("hultui-enchant").FullName;
            Assert.Equal(0, SetEnv("ENCHANT_CONFIG_DIR", folder, 1));
        }
        try
        {
            var word = "hultword" + string.Concat(Guid.NewGuid().ToString("N").Where(char.IsAsciiLetter));
            var checker = Create("en-US")!;
            Assert.False(checker.IsRight(word, "en-US"));
            checker.Learn(word, "en-US");
            // Windows' checkers read it from the user's list, and need not have yet.
            for (int i = 0; OperatingSystem.IsWindows() && i < 100 && !checker.IsRight(word, "en-US"); i++) Thread.Sleep(100);
            Assert.True(checker.IsRight(word, "en-US"), WindowsLists(word));
            // Not only by the checker that was told: by the next app too.
            Assert.True(Create("en-US")!.IsRight(word, "en-US"), WindowsLists(word));
            if (folder is not null) Assert.Contains(word, File.ReadAllText(Path.Combine(folder, "en_US.dic")));
        }
        finally
        {
            if (folder is not null)
            {
                UnsetEnv("ENCHANT_CONFIG_DIR");
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    // Where the word is, for a failure on a machine that cannot be looked at.
    private static string WindowsLists(string word)
    {
        if (!OperatingSystem.IsWindows()) return "";
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Spelling");
        if (!Directory.Exists(folder)) return $"There is no {folder}.";
        return string.Join('\n', Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => $"{f}: {new FileInfo(f).Length} bytes, {(File.ReadAllText(f).Contains(word) ? "with" : "without")} the word"));
    }

    [WindowsFact]
    public void WindowsSaysWhichLanguagesTheUserHas()
    {
        if (!OperatingSystem.IsWindows()) return;
        var tags = UserLanguages.OnWindows();
        Assert.NotEmpty(tags);
        Assert.All(tags, t => Assert.Matches("^[A-Za-z]{2,3}(-[A-Za-z0-9-]+)?$", t));
    }

    [Fact]
    public void TheSystemsChecker_AnswersOnAnyMachine()
    {
        ISpellChecker checker = new SystemSpellChecker();
        foreach (var dictionary in checker.Dictionaries) checker.IsRight("word", dictionary);
        Assert.True(checker.IsRight("teh", "tlh"));
    }

    private static ISpellChecker? Create(params string[] userLanguages) =>
        OperatingSystem.IsWindows() ? WindowsSpellChecker.TryCreate(userLanguages)
        : OperatingSystem.IsLinux() ? EnchantSpellChecker.TryCreate(userLanguages, out _) : null;

    [DllImport("libc", EntryPoint = "setenv")]
    private static extern int SetEnv(string name, string value, int overwrite);

    [DllImport("libc", EntryPoint = "unsetenv")]
    private static extern int UnsetEnv(string name);

    /// <summary>Runs where the system's spell-checker has the dictionaries, and says which is missing elsewhere.</summary>
    private sealed class SystemDictionaryFactAttribute : FactAttribute
    {
        public SystemDictionaryFactAttribute(params string[] dictionaries)
        {
            var checker = Create();
            foreach (var dictionary in dictionaries)
                if (checker is null || checker.DictionariesFor(dictionary) is not [var found] || found != dictionary)
                    Skip = $"This machine has no {dictionary} dictionary (Ubuntu: libenchant-2-2 and hunspell-{dictionary.ToLowerInvariant()}).";
        }

        /// <summary>The test adds a word for good. On Linux it does so in a folder of its own; on Windows only a
        /// machine that is thrown away after will do.</summary>
        public bool WritesToTheUsersWords
        {
            get => false;
            set
            {
                if (value && OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
                    Skip = "Adds a word to this user's dictionary: CI only.";
            }
        }
    }
}
