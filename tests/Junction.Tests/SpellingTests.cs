using System.Reflection;
using HultUI.Core.Reactivity;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Headless;
using Xunit;

namespace Junction.Tests;

/// <summary>Spell-checking in a commit message: the marks, and the words of the repository, which are right.</summary>
public class SpellingTests
{
    [Theory]
    [InlineData("src/HultUI.Core/TextAreaElement.cs", "src Hult Core Text Area Element")]
    [InlineData("a/readme.md\0lib/swap_chain-v2.c\0", "readme lib swap chain")]
    [InlineData("HTTPServer.java", "HTTP Server java")]
    [InlineData("smörgås.txt", "smörgås txt")]
    [InlineData("12/__.x", "")]
    public void AFileNamesWords(string names, string words)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        JunctionApp.AddWordsOf(names, found);
        Assert.Equal(words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(), found.Order());
    }

    [Fact]
    public void ACommitMessage_IsChecked_AndTheRepositorysWordsAreRight()
    {
        Hosted((repo, session, app) =>
        {
            var summary = Field<TextInputElement>(app, "_summaryRef");
            Assert.True(summary.SpellCheck);
            Assert.True(Field<TextAreaElement>(app, "_descRef").SpellCheck);
            session.PumpUntil(() => summary.SpellCheckWords!.Contains("swapchain"), TimeSpan.FromSeconds(15));

            summary.Focus();
            session.Window.TypeText("the swapchain wrod ");
            Assert.Equal(1, Marks(session));

            // Named as soon as the working tree has it, before it is committed.
            session.Window.TypeText("and flimflam ");
            Assert.Equal(2, Marks(session));
            repo.Write("src/FlimflamView.cs", "new\n");
            typeof(JunctionApp).GetMethod("RefreshAll", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, []);
            session.PumpUntil(() => summary.SpellCheckWords!.Contains("flimflam"), TimeSpan.FromSeconds(15));
            Assert.Equal(1, Marks(session));
        });
    }

    [Fact]
    public void AMarkedWord_IsCorrectedFromItsMenu_InTheMessageThatIsCommitted()
    {
        Hosted((_, session, app) =>
        {
            var summary = Field<TextInputElement>(app, "_summaryRef");
            summary.Focus();
            session.Window.TypeText("the teh");
            session.Window.PressKey(KeyCode.F10, KeyModifiers.Shift);
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Enter);   // the first item, which the menu key opens on
            session.PumpFrames(3);
            Assert.Equal("the the", summary.Text);
            Assert.Equal("the the", (string)typeof(JunctionApp).GetField("_commitSummary", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!);
        });
    }

    [Fact]
    public void TheSetting_SaysWhichLanguagesAreChecked_AndTurnsTheMarksOffAtOnce()
    {
        Hosted((_, session, app) =>
        {
            var settings = (JunctionSettingsData)typeof(JunctionApp).GetField("_settings", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;
            var summary = Field<TextInputElement>(app, "_summaryRef");
            summary.Focus();
            session.Window.TypeText("the wrod ");
            Assert.Equal(1, Marks(session));

            app.OpenOptions(OptionsSection.General);
            session.PumpUntil(() => Says(session, "Checked: English."), TimeSpan.FromSeconds(15));

            Toggle();
            Assert.False(settings.General.CheckSpelling);
            Assert.False(Says(session, "Checked:"));
            Assert.Null(session.Application.SpellChecker);
            Assert.Equal(0, Marks(session));

            Toggle();
            Assert.True(settings.General.CheckSpelling);
            Assert.True(Says(session, "Checked: English."));
            Assert.Equal(1, Marks(session));

            void Toggle()
            {
                session.Window.Click(LayoutProbe.Descendants<Element>(Root(session), e => e.AccessibleName == "Check spelling").Single());
                session.PumpFrames(3);
            }
        });

        static bool Says(HeadlessSession session, string text) =>
            LayoutProbe.Descendants<TextElement>(Root(session), t => t.Content.Contains(text)).Any();
    }

    [Fact]
    public void TurnedOff_ItStaysOffInTheNextRun()
    {
        Hosted((_, session, app) =>
        {
            Assert.Null(session.Application.SpellChecker);
            var summary = Field<TextInputElement>(app, "_summaryRef");
            summary.Focus();
            session.Window.TypeText("the wrod ");
            Assert.Equal(0, Marks(session));
        }, checks: false);
        var kept = new JunctionSettingsData { General = { CheckSpelling = false } }.Clone();
        Assert.False(kept.General.CheckSpelling);
    }

    [Fact]
    public void TheLanguages_AsTheSettingSaysThem()
    {
        Assert.Equal("English (United Kingdom)", JunctionApp.LanguageName("en-GB"));
        Assert.StartsWith("Checked: English (United States), English (United Kingdom) and Swedish. For another language, add it in Windows",
            JunctionApp.SpellingLanguagesText(["English (United States)", "English (United Kingdom)", "Swedish"], windows: true));
        Assert.Contains("install its Hunspell dictionary and start", JunctionApp.SpellingLanguagesText(["English (United States)"], windows: false));
        Assert.StartsWith("Nothing is checked now", JunctionApp.SpellingLanguagesText([], windows: true));
        Assert.Contains("Install Enchant", JunctionApp.SpellingLanguagesText([], windows: false));
    }

    private static Element Root(HeadlessSession session) =>
        (Element)typeof(HultUI.Window).GetField("_root", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session.Window.Window)!;

    private static T Field<T>(JunctionApp app, string name) where T : Element =>
        ((Ref<T>)typeof(JunctionApp).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!).Current!;

    private static int Marks(HeadlessSession session)
    {
        session.PumpFrames(4);
        session.Window.RenderLog.Clear();
        session.PumpFrame(TimeSpan.Zero, forceRender: true);
        return session.Window.RenderLog.Named("DrawPolyline").Count();
    }

    private static void Hosted(Action<TempRepo, HeadlessSession, JunctionApp> body, bool checks = true)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        repo.Write("src/Swapchain.cs", "one\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-m", "a starting point");
        repo.Write("src/Swapchain.cs", "two\n");

        var settings = new JunctionSettingsData
        {
            RepositoryPaths = [repo.Path],
            ActiveRepoPath = repo.Path,
            Workspaces = [new WorkspaceData { Id = "w1", Name = "Tests", RepoPaths = [repo.Path] }],
            ActiveWorkspaceId = "w1",
            General = { CheckSpelling = checks },
        };

        using var session = HeadlessSession.Create(1440, 900, options: new HeadlessOptions { RecordDrawCalls = true });
        session.Application.SpellChecker = new WordListSpellChecker("en", "the", "and").Suggesting("teh", "the");
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, settings);
            session.Application.SetRoot(app.Mount());
            session.PumpFrame();
            session.Window.PressKey(KeyCode.Digit4);
            session.PumpUntil(() => app.View == JunctionView.Changes, TimeSpan.FromSeconds(15));
            session.PumpFrames(6);
            body(repo, session, app);
        }
        finally { app?.Dispose(); }
    }
}
