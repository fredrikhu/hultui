using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Tab completion in a combo box: what a known answer does to the text, when Tab completes and
/// when it moves on, a request that is pending, slow, hung, cancelled, late or failing, the
/// busy mark, and that the answer is applied on the UI thread and survives a rebuild.
/// </summary>
public sealed class ComboBoxCompletionTests
{
    private sealed class Rig : IDisposable
    {
        public readonly HeadlessSession Session;
        public readonly ComboBoxElement Combo;
        public readonly ButtonElement Next = Button.New("Next");
        public readonly List<KeyCode> AncestorKeys = [];
        public readonly List<CompletionRequest> Requests = [];
        public CancellationToken LastToken;
        public TaskCompletionSource<CompletionResult>? Pending;
        public int Changed;

        /// <summary>A rig whose source answers <paramref name="answer"/> at once, or, when it is
        /// null, waits for the test to complete <see cref="Pending"/>.</summary>
        public Rig(string text, Func<CompletionRequest, CompletionResult>? answer = null, HeadlessOptions? options = null)
        {
            Session = HeadlessSession.Create(500, 300, options: options);
            Combo = ComboBox.New(text).OnTextChanged(_ => Changed++).Width(Dimension.Px(300))
                .CompleteWith((request, ct) =>
                {
                    Requests.Add(request);
                    LastToken = ct;
                    if (answer is not null) return Task.FromResult(answer(request));
                    Pending = new TaskCompletionSource<CompletionResult>();
                    return Pending.Task;
                });
            Session.Window.SetRoot(Flex.Column().Padding(new Thickness(20)).OnKeyDown(e => AncestorKeys.Add(e.Key))
                .Children(Combo, Next));
            Session.PumpFrame();
            Combo.Focus();
            Session.PumpFrame();
        }

        public HeadlessWindow Window => Session.Window;

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Window.PressKey(key, modifiers);
            Session.PumpFrame();
        }

        public void Dispose() => Session.Dispose();
    }

    private static CompletionResult Items(int start, params string[] texts) =>
        new(start, texts.Select(t => new CompletionItem(t)).ToList());

    [Fact]
    public void OneKnownItem_CompletesOnTab_InOneUndoStep()
    {
        using var rig = new Rig("/us", _ => Items(1, "usr/"));

        rig.Press(KeyCode.Tab);

        Assert.Equal("/usr/", rig.Combo.Text);
        Assert.Equal(5, rig.Combo.CursorPosition);
        Assert.True(rig.Combo.IsFocused);
        Assert.Equal(1, rig.Changed);
        rig.Combo.Undo();
        Assert.Equal("/us", rig.Combo.Text);
    }

    [Fact]
    public void SeveralItems_TakeTheirCommonPrefix_ThenASecondTabListsThem()
    {
        using var rig = new Rig("d", _ => Items(0, "docs/", "downloads/"));

        rig.Press(KeyCode.Tab);
        Assert.Equal("do", rig.Combo.Text);
        Assert.False(rig.Combo.IsOpen);

        rig.Press(KeyCode.Tab);
        Assert.Equal(ComboListKind.Completions, rig.Combo.OpenList);
        Assert.Single(rig.Requests);   // the second Tab used the answer it had

        rig.Press(KeyCode.Down);
        Assert.Equal("downloads/", rig.Combo.HighlightedText);
        rig.Press(KeyCode.Enter);

        Assert.Equal("downloads/", rig.Combo.Text);
        Assert.False(rig.Combo.IsOpen);
        Assert.Empty(rig.AncestorKeys);
    }

    [Fact]
    public void NoItems_TabMovesOn()
    {
        using var rig = new Rig("zz", _ => CompletionResult.Empty);

        rig.Press(KeyCode.Tab);

        Assert.True(rig.Next.IsFocused);
        Assert.Equal("zz", rig.Combo.Text);
    }

    [Fact]
    public void APendingRequest_KeepsTheFocus_ShowsTheRingAfterTheDelay_AndAppliesItsAnswer()
    {
        using var rig = new Rig("/us", options: HeadlessOptions.DeterministicRecording());
        rig.Session.PumpFrame();
        int dotsBefore = rig.Window.RenderLog.Named("DrawRoundedRect").Count();

        rig.Window.PressKey(KeyCode.Tab);
        Assert.True(rig.Combo.IsFocused);
        Assert.True(rig.Combo.IsCompleting);

        rig.Session.PumpFrame(TimeSpan.FromMilliseconds(349));
        Assert.False(rig.Combo.IsBusy);
        rig.Session.PumpFrame(TimeSpan.FromMilliseconds(2));
        Assert.True(rig.Combo.IsBusy);
        rig.Session.PumpFrame();
        Assert.True(rig.Window.RenderLog.Named("DrawRoundedRect").Count() >= dotsBefore + 3);

        rig.Pending!.SetResult(Items(1, "usr/"));
        rig.Session.PumpFrame();

        Assert.Equal("/usr/", rig.Combo.Text);
        Assert.False(rig.Combo.IsBusy);
        Assert.False(rig.Combo.IsCompleting);
        Assert.True(rig.Combo.IsFocused);
    }

    [Fact]
    public void AHungSource_CannotKeepTabInTheField()
    {
        using var rig = new Rig("/mnt/dead");

        rig.Press(KeyCode.Tab);
        Assert.True(rig.Combo.IsFocused);

        rig.Press(KeyCode.Tab);

        Assert.True(rig.Next.IsFocused);
        Assert.True(rig.LastToken.IsCancellationRequested);
        Assert.False(rig.Combo.IsCompleting);
    }

    [Fact]
    public void ALateEmptyAnswer_ChangesNothing_AndTheNextTabMovesOn()
    {
        using var rig = new Rig("zz");

        rig.Press(KeyCode.Tab);
        rig.Pending!.SetResult(CompletionResult.Empty);
        rig.Session.PumpFrame();

        Assert.Equal("zz", rig.Combo.Text);
        Assert.True(rig.Combo.IsFocused);

        rig.Press(KeyCode.Tab);
        Assert.True(rig.Next.IsFocused);
        Assert.Single(rig.Requests);
    }

    [Fact]
    public void TypingDuringARequest_CancelsIt_AndItsLateAnswerIsIgnored()
    {
        using var rig = new Rig("/us");
        rig.Press(KeyCode.Tab);
        var first = rig.Pending!;

        rig.Window.TypeText("r");
        rig.Session.PumpFrame();
        Assert.True(rig.LastToken.IsCancellationRequested);
        Assert.False(rig.Combo.IsCompleting);

        first.SetResult(Items(1, "usr/"));
        rig.Session.PumpFrame();
        Assert.Equal("/usr", rig.Combo.Text);
    }

    [Fact]
    public void EscapeWhilePending_Cancels_AndReachesTheAncestor()
    {
        using var rig = new Rig("/us");
        rig.Press(KeyCode.Tab);

        rig.Press(KeyCode.Escape);

        Assert.True(rig.LastToken.IsCancellationRequested);
        Assert.False(rig.Combo.IsCompleting);
        Assert.Equal([KeyCode.Escape], rig.AncestorKeys);
    }

    [Fact]
    public void ASourceThatThrows_IsReported_AndTheTextIsKept()
    {
        using var rig = new Rig("/us", _ => throw new IOException("gone"));
        Exception? failed = null;
        rig.Combo.CompletionFailed = e => failed = e;

        rig.Press(KeyCode.Tab);

        Assert.IsType<IOException>(failed);
        Assert.Equal("/us", rig.Combo.Text);
        Assert.False(rig.Combo.IsCompleting);
        Assert.True(rig.Next.IsFocused);   // ended at once as no items, so Tab moved on
    }

    [Fact]
    public void AFaultedTask_IsReportedToo()
    {
        using var rig = new Rig("/us");
        Exception? failed = null;
        rig.Combo.CompletionFailed = e => failed = e;
        rig.Press(KeyCode.Tab);

        rig.Pending!.SetException(new IOException("gone"));
        rig.Session.PumpFrame();

        Assert.IsType<IOException>(failed);
        Assert.False(rig.Combo.IsCompleting);
    }

    [Theory]
    [InlineData("/us", 0, 3)]   // a selection
    [InlineData("/us", 1, 1)]   // the caret before the end
    [InlineData("", 0, 0)]      // an empty value
    public void TabMovesOn_WithoutAskingTheSource(string text, int anchor, int caret)
    {
        using var rig = new Rig(text, _ => Items(0, "x"));
        rig.Combo.Select(anchor, caret);

        rig.Press(KeyCode.Tab);

        Assert.True(rig.Next.IsFocused);
        Assert.Empty(rig.Requests);
    }

    [Fact]
    public void WithTabCompletesOff_TabMovesOn_ButCompleteAsyncStillCompletes()
    {
        using var rig = new Rig("/us", _ => Items(1, "usr/"));
        rig.Combo.TabCompletes = false;

        Assert.True(rig.Combo.CompleteAsync().IsCompleted);
        Assert.Equal("/usr/", rig.Combo.Text);

        rig.Press(KeyCode.Tab);
        Assert.True(rig.Next.IsFocused);
        Assert.Single(rig.Requests);
    }

    [Fact]
    public void TheItemReplacesTheRangeFromReplaceStart()
    {
        using var rig = new Rig("ls do", r => Items(3, "docs/"));

        rig.Press(KeyCode.Tab);

        Assert.Equal("ls docs/", rig.Combo.Text);
        Assert.Equal(new CompletionRequest("ls do", 5), Assert.Single(rig.Requests));
    }

    [Fact]
    public void AcceptingACompletion_AfterTheCaretMoved_ClosesTheListAndChangesNothing()
    {
        using var rig = new Rig("d", _ => Items(0, "docs/", "downloads/"));
        rig.Press(KeyCode.Tab);
        rig.Press(KeyCode.Tab);
        Assert.True(rig.Combo.IsOpen);

        rig.Press(KeyCode.Home);
        rig.Press(KeyCode.Enter);

        Assert.False(rig.Combo.IsOpen);
        Assert.Equal("do", rig.Combo.Text);
    }

    [Fact]
    public void AnAnswerFromAnotherThread_IsAppliedOnTheSessionsThread()
    {
        using var rig = new Rig("/us");
        int thread = -1;
        rig.Combo.TextChanged = _ => thread = Environment.CurrentManagedThreadId;
        rig.Press(KeyCode.Tab);
        var pending = rig.Pending!;

        _ = Task.Run(() => pending.SetResult(Items(1, "usr/")));
        rig.Session.PumpUntil(() => !rig.Combo.IsCompleting);

        Assert.Equal("/usr/", rig.Combo.Text);
        Assert.Equal(Environment.CurrentManagedThreadId, thread);
    }

    [Fact]
    public void ARebuild_KeepsTheOpenList_AndThePendingRequest()
    {
        using var session = HeadlessSession.Create(500, 300);
        var form = new Form();
        var root = form.Mount();
        session.Application.SetRoot(root);
        session.PumpFrames(2);
        var combo = Find(root);
        combo.Focus();
        session.PumpFrame();

        session.Window.PressKey(KeyCode.F4);
        session.PumpFrame();
        Assert.True(combo.IsOpen);
        form.Rebuild();
        session.PumpFrames(2);

        Assert.Same(combo, Find(root));
        Assert.True(combo.IsOpen);
        Assert.True(combo.AccessibleExpanded);
        Assert.True(session.Window.FindByRole(Core.Accessibility.AccessibilityRole.ComboBox)!.Node.Expanded);

        session.Window.PressKey(KeyCode.Escape);
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();
        Assert.True(combo.IsCompleting);
        form.Rebuild();
        session.PumpFrames(2);
        Assert.True(combo.IsCompleting);
        Assert.False(form.Token.IsCancellationRequested);
    }

    [Fact]
    public void ARebuildWithAnEqualNewString_KeepsThePendingAnswer_AndTheNextTabLists()
    {
        using var session = HeadlessSession.Create(500, 300);
        var form = new TwoItemForm();
        var root = form.Mount();
        session.Application.SetRoot(root);
        session.PumpFrames(2);
        var combo = Find(root);
        combo.Focus();
        session.PumpFrame();

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();
        form.Rebuild();                     // hands the field "d" again, as a new string
        session.PumpFrames(2);
        form.Pending!.SetResult(Items(0, "docs/", "downloads/"));
        session.PumpFrame();
        Assert.Equal("do", combo.Text);

        form.Rebuild();
        session.PumpFrames(2);
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();
        Assert.Equal(ComboListKind.Completions, combo.OpenList);
        Assert.Equal(1, form.Calls);

        form.Rebuild();
        session.PumpFrames(2);
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrame();
        Assert.Equal("docs/", combo.Text);
    }

    private sealed class TwoItemForm : Component
    {
        private string _value = "d";
        public TaskCompletionSource<CompletionResult>? Pending;
        public int Calls;

        public override Element Build() =>
            Box.New().Padding(10f).Children(
                ComboBox.New(new string(_value.AsSpan())).OnTextChanged(v => _value = v)
                    .CompleteWith((_, _) =>
                    {
                        Calls++;
                        Pending = new TaskCompletionSource<CompletionResult>();
                        return Pending.Task;
                    }));

        public void Rebuild() => MarkDirty();
    }

    [Fact]
    public void AnAnswerThatArrivesWhileComposing_LeavesThePreedit()
    {
        using var rig = new Rig("/us");
        rig.Press(KeyCode.Tab);
        rig.Window.Compose("ni");
        rig.Session.PumpFrame();

        rig.Pending!.SetResult(Items(1, "usr/"));
        rig.Session.PumpFrame();

        Assert.True(rig.Combo.IsComposing);
        Assert.Equal("/us", rig.Combo.Text);
    }

    [Fact]
    public void AnItemThatIsAlreadyThere_LetsTabMoveOn()
    {
        using var rig = new Rig("/usr/", _ => Items(1, "usr/"));

        rig.Press(KeyCode.Tab);

        Assert.True(rig.Next.IsFocused);
        Assert.Equal(0, rig.Changed);
    }

    [Fact]
    public void AnExceptionFromTextChanged_WhileApplyingALateAnswer_IsNotLost()
    {
        using var rig = new Rig("/us");
        rig.Combo.TextChanged = _ => throw new InvalidOperationException("handler");
        rig.Press(KeyCode.Tab);
        rig.Pending!.SetResult(Items(1, "usr/"));

        var thrown = Assert.ThrowsAny<Exception>(() => rig.Session.PumpFrames(2));
        Assert.Contains("handler", thrown.ToString());
    }

    private sealed class Form : Component
    {
        private string _value = "/tmp";
        public CancellationToken Token;

        public override Element Build() =>
            Box.New().Padding(10f).Children(
                ComboBox.New(_value).OnTextChanged(v => _value = v).History(History)
                    .CompleteWith((_, ct) =>
                    {
                        Token = ct;
                        return new TaskCompletionSource<CompletionResult>().Task;
                    }));

        private static readonly string[] History = ["/tmp", "/usr"];

        public void Rebuild() => MarkDirty();
    }

    private static ComboBoxElement Find(Element root)
    {
        if (root is ComboBoxElement combo) return combo;
        foreach (var child in root.Children)
            if (TryFind(child) is { } found) return found;
        throw new InvalidOperationException("no combo box");

        static ComboBoxElement? TryFind(Element e)
        {
            if (e is ComboBoxElement c) return c;
            foreach (var child in e.Children)
                if (TryFind(child) is { } found) return found;
            return null;
        }
    }
}
