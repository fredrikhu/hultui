using System.Globalization;
using System.Text.RegularExpressions;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Spelling;
using HultUI.Headless.Recording;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>Misspelled words in <see cref="TextInput"/> and <see cref="TextArea"/>: the wavy lines, read back from what
/// is drawn, and the menu on them (docs/design/SPELL-CHECK.md §3.5 and §3.6).</summary>
public class SpellCheckFieldTests
{
    private static readonly string[] Right =
        ["the", "text", "of", "a", "word", "and", "is", "here", "long", "line", "with", "many", "right", "words", "in", "it"];

    /// <summary>A field in a window, with a checker that knows <see cref="Right"/>.</summary>
    private sealed class Rig : IDisposable
    {
        public HeadlessSession Session { get; }
        public HeadlessWindow Window => Session.Window;
        public WordListSpellChecker Checker { get; } = new WordListSpellChecker("en", Right).Suggesting("teh", "the", "it");
        public Element Field { get; }

        public Rig(Element field, int width = 500, bool focus = true)
        {
            Session = HeadlessSession.Create(width, 300, options: new HeadlessOptions { RecordDrawCalls = true });
            Session.Application.SpellChecker = Checker;
            Field = field;
            Window.SetRoot(Flex.Column().Padding(20f).Children(field));
            Session.PumpFrame();
            if (focus) field.Focus();
            Settle();
        }

        /// <summary>The answers arrive in one frame and are drawn in the next.</summary>
        public void Settle() => Session.PumpFrames(3);

        public string Text => Field is TextInputElement input ? input.Text : ((TextAreaElement)Field).Text;

        private Rect CaretBoxAt(int at) => Field is TextInputElement input ? input.CaretBoxAt(at) : ((TextAreaElement)Field).CaretBoxAt(at);

        /// <summary>The words with a line under them, in the order drawn.</summary>
        public string Marked()
        {
            Settle();
            return Drawn();
        }

        public string Drawn()
        {
            Window.RenderLog.Clear();
            Session.PumpFrame(TimeSpan.Zero, forceRender: true);
            return string.Join(' ', Window.RenderLog.Named("DrawPolyline").Select(Word));
        }

        private string Word(RenderOp op)
        {
            var points = Regex.Matches(op.Args, @"\((-?[\d.]+),(-?[\d.]+)\)");
            float X(Match point) => float.Parse(point.Groups[1].Value, CultureInfo.InvariantCulture);
            float y = float.Parse(points[0].Groups[2].Value, CultureInfo.InvariantCulture);
            int start = At(X(points[0]), y), end = At(X(points[^1]), y);
            return Text[start..end];
        }

        private int At(float x, float y)
        {
            for (int i = 0; i <= Text.Length; i++)
                if (CaretBoxAt(i) is var box && Math.Abs(box.X - x) < 0.6f && y > box.Y && y < box.Bottom + 1) return i;
            throw new InvalidOperationException($"No character of \"{Text}\" starts at {x}, {y}.");
        }

        public ContextMenuElement? Menu => Window.OverlayContents.OfType<ContextMenuElement>().FirstOrDefault();

        public void RightClickAt(int position)
        {
            var box = CaretBoxAt(position);
            Window.RightClick(box.X, box.Y + box.Height / 2);
            Session.PumpFrame();
        }

        public string[] MenuLabels => [.. ItemsOf(Menu!)
            .Select(i => i.IsSeparator ? "-" : i.IsDisabled ? $"({i.Label})" : i.Label)];

        public void Choose(string label)
        {
            ItemsOf(Menu!).Single(i => i.Label == label).Action!();
            Settle();
        }

        public void Dispose() => Session.Dispose();
    }

    private static IEnumerable<ContextMenuItem> ItemsOf(ContextMenuElement menu)
    {
        for (int i = 0; menu.ItemAt(i) is { } item; i++) yield return item;
    }

    public enum Kind { Input, Area }

    private static Element Field(Kind kind, string text, IReadOnlySet<string>? right = null) => kind == Kind.Input
        ? TextInput.New(text).SpellCheck(right).Width(400f)
        : TextArea.New(text).SpellCheck(right).Width(400f).Height(120f);

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void AMisspelledWord_GetsAWavyLine(Kind kind)
    {
        using var rig = new Rig(Field(kind, "teh text of a wrod"));
        // Drawn as soon as the answers are there, with nothing else to draw for.
        Assert.Equal(2, rig.Window.RenderLog.Named("DrawPolyline").Count());
        Assert.Equal("teh wrod", rig.Marked());
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void WithoutSpellCheck_NothingIsMarked_AndNobodyIsAsked(Kind kind)
    {
        using var rig = new Rig(kind == Kind.Input ? TextInput.New("teh text") : TextArea.New("teh text").Height(100f));
        Assert.Equal("", rig.Marked());
        rig.RightClickAt(1);
        Assert.Equal("(Undo)", rig.MenuLabels[0]);
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void TheLine_IsTheThemesErrorColour_UnderTheBaseline(Kind kind)
    {
        using var rig = new Rig(Field(kind, "teh text"));
        rig.Marked();
        var line = Assert.Single(rig.Window.RenderLog.Named("DrawPolyline")).ToString();
        var error = rig.Session.Application.Theme.ErrorColor;
        Assert.Contains($"#{error.R:X2}{error.G:X2}{error.B:X2}", line, StringComparison.OrdinalIgnoreCase);
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void TheWordBeingTyped_IsMarkedWhenTheCaretLeavesIt(Kind kind)
    {
        using var rig = new Rig(Field(kind, ""));
        rig.Window.TypeText("the wrod");
        Assert.Equal("", rig.Marked());
        rig.Window.TypeText(" ");
        Assert.Equal("wrod", rig.Marked());
        // Back in it, to correct it: it stays until something is typed.
        rig.Window.PressKey(KeyCode.Left);
        rig.Window.PressKey(KeyCode.Left);
        Assert.Equal("wrod", rig.Marked());
        rig.Window.PressKey(KeyCode.Backspace);
        Assert.Equal("", rig.Marked());
        rig.Window.PressKey(KeyCode.Home);
        Assert.Equal("wrd", rig.Marked());
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void TheWordBeingTyped_IsMarkedWhenTheFieldLosesTheFocus(Kind kind)
    {
        using var rig = new Rig(Field(kind, ""));
        rig.Window.TypeText("the wrod");
        Assert.Equal("", rig.Marked());
        rig.Window.Window.ClearFocus();
        Assert.Equal("wrod", rig.Marked());
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void APastedText_AndAnUndoneOne_AreMarkedAtOnce(Kind kind)
    {
        using var rig = new Rig(Field(kind, "the "));
        rig.Window.Clipboard.SetText("wrod");
        rig.Window.PressKey(KeyCode.V, KeyModifiers.Ctrl);
        Assert.Equal("wrod", rig.Marked());
        rig.Window.PressKey(KeyCode.Backspace);
        rig.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal("the wrod", rig.Text);
        Assert.Equal("wrod", rig.Marked());
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void AnEditBeforeAMark_MovesIt(Kind kind)
    {
        using var rig = new Rig(Field(kind, "teh text"));
        rig.Window.PressKey(KeyCode.Home);
        rig.Window.TypeText("a ");
        Assert.Equal("teh", rig.Marked());
    }

    [Fact]
    public void AMarkedWord_ThatIsScrolledAway_IsNotDrawn()
    {
        var text = "teh " + string.Join(' ', Enumerable.Repeat("long line with many right words", 8)) + " wrod.";
        using var rig = new Rig(TextInput.New(text).SpellCheck().Width(200f));
        Assert.Equal("wrod", rig.Marked());
        rig.Window.PressKey(KeyCode.Home);
        Assert.Equal("teh", rig.Marked());
    }

    [Fact]
    public void InAnArea_OnlyTheLinesOnScreen_AreAskedAbout()
    {
        var asked = new Asked(Right);
        var lines = Enumerable.Range(0, 200).Select(i => $"the text {(char)('a' + i % 26)}{(char)('a' + i / 26)}zz");
        using var session = HeadlessSession.Create(400, 300);
        session.Application.SpellChecker = asked;
        session.Window.SetRoot(TextArea.New(string.Join('\n', lines)).SpellCheck().Height(100f));
        session.PumpFrames(3);
        Assert.InRange(asked.Words.Count, 5, 15);
        Assert.Contains("aazz", asked.Words);
    }

    [Fact]
    public void AWordOnTheSecondRowOfALine_IsMarkedThere()
    {
        using var rig = new Rig(TextArea.New("the long line with many right words in it and a wrod\nteh text").SpellCheck().Width(180f).Height(150f));
        var area = (TextAreaElement)rig.Field;
        Assert.True(area.CaretBoxAt(48).Y > area.CaretBoxAt(0).Y);
        Assert.Equal("wrod teh", rig.Marked());
    }

    [Fact]
    public void ALineThatOthersMove_KeepsItsMarks_WithoutBeingLookedAtAgain()
    {
        using var rig = new Rig(Field(Kind.Area, "teh text\nthe wrod\n\n"));
        rig.Window.PressKey(KeyCode.Home, KeyModifiers.Ctrl);
        rig.Window.PressKey(KeyCode.Enter);
        // In the very next drawing: a line whose marks were worked out anew would have them too, but one that
        // lost them while the text moved would not.
        rig.Session.PumpFrame();
        Assert.Equal("teh wrod", rig.Drawn());
    }

    [Fact]
    public void WhereTheTextIsNotTheUsersProse_NothingIsMarked()
    {
        Assert.Equal("", Marks(TextInput.New("teh text").SpellCheck().Password()));
        Assert.Equal("", Marks(TextInput.New("teh text").SpellCheck().ReadOnly()));
        Assert.Equal("", Marks(TextInput.New("teh text").SpellCheck().Kind(TextInputKind.Email)));
        Assert.Equal("", Marks(TextInput.New("teh text").SpellCheck().Enabled(false)));
        Assert.Equal("", Marks(TextArea.New("teh text").SpellCheck().Height(80f).ReadOnly()));
        Assert.Equal("", Marks(TextArea.New("teh text").SpellCheck().Height(80f).Enabled(false)));
        // A password shown for a moment is still one: its words are not for the system's checker.
        var password = TextInput.New("teh text").SpellCheck().Password();
        password.Masked = false;
        Assert.Equal("", Marks(password));

        static string Marks(Element field)
        {
            using var rig = new Rig(field.Width(300f), focus: false);
            return rig.Marked();
        }
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void WhileAnInputMethodComposes_NothingIsMarked(Kind kind)
    {
        using var rig = new Rig(Field(kind, "teh text"));
        rig.Window.Compose("ka");
        Assert.Equal("", rig.Marked());
        rig.Window.Compose("");
        Assert.Equal("teh", rig.Marked());
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void TheAppsWords_AreRight_AlsoOnesItAddsLater(Kind kind)
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "swapchain" };
        using var rig = new Rig(Field(kind, "the Swapchain and Skia", words));
        Assert.Equal("Skia", rig.Marked());
        words.Add("skia");
        Assert.Equal("", rig.Marked());
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void AFieldThatIsRebuilt_KeepsItsMarks_AndTheWordBeingTyped(Kind kind)
    {
        using var session = HeadlessSession.Create(400, 300, options: new HeadlessOptions { RecordDrawCalls = true });
        session.Application.SpellChecker = new WordListSpellChecker("en", Right);
        var host = new Host(kind);
        session.Application.SetRoot(host.Mount());
        session.PumpFrame();
        host.Field.Focus();
        session.Window.TypeText("teh wrod");
        session.PumpFrames(3);
        Assert.Equal(1, Waves());
        host.Checks = false;
        host.Rebuild();
        Assert.Equal(0, Waves());
        host.Checks = true;
        host.Rebuild();
        Assert.Equal(2, Waves());   // the typed word is not known to be one any more

        int Waves()
        {
            session.PumpFrames(3);
            session.Window.RenderLog.Clear();
            session.PumpFrame(TimeSpan.Zero, forceRender: true);
            return session.Window.RenderLog.Named("DrawPolyline").Count();
        }
    }

    private sealed class Host(Kind kind) : Component
    {
        private string _text = "";
        public bool Checks = true;
        public Element Field = null!;

        public override Element Build()
        {
            var built = Flex.Column().Padding(10f).Children(kind == Kind.Input
                ? Checks ? TextInput.New(_text).OnTextChanged(Took).SpellCheck() : TextInput.New(_text).OnTextChanged(Took)
                : Checks ? TextArea.New(_text).OnTextChanged(Took).SpellCheck().Height(80f) : TextArea.New(_text).OnTextChanged(Took).Height(80f));
            Field ??= built.Children[0];
            return built;
        }

        public void Rebuild() => MarkDirty();

        private void Took(string text) { _text = text; MarkDirty(); }
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void AFieldThatLeaves_HearsNoMoreOfWords(Kind kind)
    {
        using var rig = new Rig(Field(kind, "teh text"));
        Assert.Equal(1, rig.Session.Application.Spelling.FollowerCount);
        rig.Field.Parent!.RemoveChild(rig.Field);
        Assert.Equal(0, rig.Session.Application.Spelling.FollowerCount);
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void AWindowThatGetsAnotherRoot_LetsGoOfTheOldOnesFields(Kind kind)
    {
        using var session = HeadlessSession.Create(400, 300);
        session.Application.SpellChecker = new WordListSpellChecker("en", Right);
        ShowOne(session, kind);
        Assert.Equal(1, session.Application.Spelling.FollowerCount);
        session.Window.SetRoot(Box.New());
        session.PumpFrames(3);
        for (int i = 0; i < 3 && session.Application.Spelling.FollowerCount > 0; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.Equal(0, session.Application.Spelling.FollowerCount);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void ShowOne(HeadlessSession session, Kind kind)
        {
            session.Window.SetRoot(Flex.Column().Children(Field(kind, "teh text")));
            session.PumpFrames(3);
        }
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void TheMenuOnAMarkedWord_StartsWithWhatItMayBe(Kind kind)
    {
        using var rig = new Rig(Field(kind, "a teh text"));
        rig.RightClickAt(3);
        Assert.Equal(["the", "it", "-", "Add to dictionary", "Ignore", "-", "(Undo)"], rig.MenuLabels[..7]);
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void TheMenuKey_IsAboutTheWordAtTheCaret_AlsoOneJustTyped(Kind kind)
    {
        using var rig = new Rig(Field(kind, ""));
        rig.Window.TypeText("a teh");
        rig.Window.PressKey(KeyCode.F10, KeyModifiers.Shift);
        rig.Session.PumpFrame();
        Assert.Equal("the", rig.MenuLabels[0]);
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void TheMenuOnARightWord_IsTheUsualOne(Kind kind)
    {
        using var rig = new Rig(Field(kind, "teh text"));
        rig.RightClickAt(6);
        Assert.Equal("(Undo)", rig.MenuLabels[0]);
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void AWordWithNoSuggestions_SaysSo(Kind kind)
    {
        using var rig = new Rig(Field(kind, "the wrod"));
        rig.RightClickAt(6);
        Assert.Equal(["(No suggestions)", "-", "Add to dictionary", "Ignore", "-"], rig.MenuLabels[..5]);
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void ACorrection_IsOneUndoStep_AndIsTold(Kind kind)
    {
        var told = new List<string>();
        var field = Field(kind, "a teh text");
        if (field is TextInputElement input) input.OnTextChanged(told.Add); else ((TextAreaElement)field).OnTextChanged(told.Add);
        using var rig = new Rig(field);
        rig.RightClickAt(3);
        rig.Choose("the");
        Assert.Equal("a the text", rig.Text);
        Assert.Equal(["a the text"], told);
        Assert.Equal("", rig.Marked());
        rig.Window.PressKey(KeyCode.Escape);
        rig.Field.Focus();
        rig.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal("a teh text", rig.Text);
        Assert.Equal("teh", rig.Marked());
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void ACorrection_OfAWordThatHasChangedMeanwhile_IsNotMade(Kind kind)
    {
        using var rig = new Rig(Field(kind, "a teh text"));
        rig.RightClickAt(3);
        if (rig.Field is TextInputElement input) input.Text = "the"; else ((TextAreaElement)rig.Field).Text = "the";
        rig.Choose("the");
        Assert.Equal("the", rig.Text);
    }

    [Fact]
    public void IgnoreAndAdd_TakeTheMarksInEveryFieldAway()
    {
        using var session = HeadlessSession.Create(400, 300, options: new HeadlessOptions { RecordDrawCalls = true });
        var checker = new WordListSpellChecker("en", Right);
        session.Application.SpellChecker = checker;
        var input = TextInput.New("the swapchain");
        var area = TextArea.New("teh swapchain").Height(80f);
        session.Window.SetRoot(Flex.Column().Padding(10f).Children(input.SpellCheck(), area.SpellCheck()));
        session.PumpFrames(3);
        Assert.Equal(3, Waves());

        Choose(input, 6, "Ignore");
        Assert.Equal(1, Waves());
        Assert.Empty(checker.Learned);

        Choose(area, 1, "Add to dictionary");
        Assert.Equal(0, Waves());
        Assert.Equal(["teh"], checker.Learned);

        void Choose(Element field, int at, string label)
        {
            var box = field is TextInputElement i ? i.CaretBoxAt(at) : ((TextAreaElement)field).CaretBoxAt(at);
            session.Window.RightClick(box.X, box.Y + box.Height / 2);
            session.PumpFrame();
            var menu = session.Window.OverlayContents.OfType<ContextMenuElement>().Single();
            ItemsOf(menu).Single(i => i.Label == label).Action!();
            session.Window.PressKey(KeyCode.Escape);
        }

        int Waves()
        {
            session.PumpFrames(3);
            session.Window.RenderLog.Clear();
            session.PumpFrame(TimeSpan.Zero, forceRender: true);
            return session.Window.RenderLog.Named("DrawPolyline").Count();
        }
    }

    [Theory, InlineData(Kind.Input), InlineData(Kind.Area)]
    public void ARightClick_MovesTheCaret_ButKeepsASelectionItIsIn(Kind kind)
    {
        using var rig = new Rig(Field(kind, "a teh text"));
        rig.RightClickAt(3);
        Assert.Equal((3, 3), Selection());
        rig.Window.PressKey(KeyCode.Escape);
        rig.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        rig.RightClickAt(3);
        Assert.Equal((0, 10), Selection());
        // More than the word is selected: the menu is about that.
        Assert.Equal("(Undo)", rig.MenuLabels[0]);

        (int, int) Selection() => rig.Field is TextInputElement i ? (i.SelectionStart, i.SelectionEnd)
            : (((TextAreaElement)rig.Field).SelectionStart, ((TextAreaElement)rig.Field).SelectionEnd);
    }

    [Fact]
    public void TheMenusWords_AreTranslated()
    {
        using var rig = new Rig(Field(Kind.Input, "the wrod"));
        using var _ = HultUI.Testing.MarkedStrings.Use();
        rig.RightClickAt(6);
        Assert.Equal(["(«No suggestions»)", "-", "«Add to dictionary»", "«Ignore»"], rig.MenuLabels[..4]);
    }

    [Fact]
    public void AFieldsLanguage_IsWhatItIsHeldTo()
    {
        using var rig = new Rig(TextInput.New("the smör").SpellCheck().Width(300f));
        rig.Checker.Add("sv", "smör");
        rig.Field.Language = "sv";
        Assert.Equal("the", rig.Marked());
        // Or the language of what it is in.
        rig.Field.Language = null;
        rig.Field.Parent!.Language = "sv";
        Assert.Equal("the", rig.Marked());
    }

    private sealed class Asked(string[] right) : ISpellChecker
    {
        public readonly List<string> Words = [];
        public IReadOnlyList<string> Dictionaries => ["en"];
        public IReadOnlyList<string> DictionariesFor(string language) => ["en"];
        public bool IsRight(string word, string dictionary) { lock (Words) Words.Add(word); return right.Contains(word); }
        public IReadOnlyList<string> Suggest(string word, string dictionary) => [];
        public void Learn(string word, string dictionary) { }
    }
}
