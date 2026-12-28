using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Pictures pasted into the rich text editor as data (docs/plans/16-rich-text-editor.md, stage 9): the app
/// stores them, the editor holds the place meanwhile, and the document never has a picture without one.
/// </summary>
public class RichTextPictureTests
{
    private static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3];

    /// <summary>An editor with the caret at the end of its text, whose pictures the test stores by hand.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(width: 600, height: 400, options: new HeadlessOptions { RecordDrawCalls = true });
        public readonly RichTextEditorElement Editor;
        public readonly List<RichDocument> Changes = [];
        public readonly List<(RichImageData Data, CancellationToken Cancelled, TaskCompletionSource<RichImage?> Stored)> Asked = [];
        public readonly List<Exception> Failures = [];
        public HeadlessWindow Window => Session.Window;
        public RichEditState State => Editor.State;
        public void Dispose() => Session.Dispose();

        public Rig(params RichBlock[] blocks) : this(null, blocks) { }

        public Rig(Action<RichTextEditorElement>? configure, params RichBlock[] blocks)
        {
            Editor = RichTextEditor.New(new RichDocument(blocks)).Width(400).Height(240)
                .OnImagePasted((data, cancelled) =>
                {
                    var stored = new TaskCompletionSource<RichImage?>();
                    Asked.Add((data, cancelled, stored));
                    return stored.Task;
                }, Failures.Add);
            Editor.DocumentChanged = Changes.Add;
            configure?.Invoke(Editor);
            Window.SetRoot(Flex.Column().Children(Editor));
            Session.PumpFrame();
            Window.Click(Editor);
            Caret(Editor.Document.End);
            Session.PumpFrame();
        }

        public void Caret(RichPosition at) => State.Select(RichSelection.Caret(at));

        /// <summary>Ctrl+V with a picture on the clipboard.</summary>
        public void PastePicture(string format = ClipboardFormats.Png)
        {
            Window.Clipboard.SetData(new Dictionary<string, byte[]> { [format] = Png });
            Window.PressKey(KeyCode.V, KeyModifiers.Ctrl);
            Session.PumpFrame();
        }

        /// <summary>The app has stored the picture asked for as the <paramref name="n"/>th.</summary>
        public void Store(int n, string? source)
        {
            Asked[n].Stored.SetResult(source is null ? null : new RichImage(source));
            Session.PumpFrames(2);
        }

        public string Text => string.Join("|", State.Document.Blocks.Select(b => b.Kind == BlockKind.Image ? $"<{b.Image!.Source}>" : b.Text));

        /// <summary>The lines drawn where pictures are to be.</summary>
        public int Lines
        {
            get
            {
                Window.RenderLog.Clear();
                Editor.MarkPaintDirty();
                Session.PumpFrame();
                return Window.RenderLog.Named("DrawText").Count(o => o.Args.Contains(HultUIStrings.Current.AddingPicture));
            }
        }
    }

    private static RichBlock P(string text) => RichBlock.Paragraph(text);

    // ── What is pasted ──

    [Fact]
    public void APicture_IsTheApps_ToStore_AndGoesInWhereItWasPasted()
    {
        using var rig = new Rig(P("ab"), P("cd"));
        rig.Caret(new RichPosition(0, 2));
        rig.PastePicture();
        var (data, cancelled, _) = Assert.Single(rig.Asked);
        Assert.Equal(Png, data.Bytes);
        Assert.Equal("image/png", data.MimeType);
        Assert.False(cancelled.IsCancellationRequested);
        // Until it is stored the document is as it was: what is saved now has no picture without an address.
        Assert.Equal("ab|cd", rig.Text);
        Assert.Empty(rig.Changes);

        rig.Store(0, "cat.png");
        Assert.Equal("ab|<cat.png>||cd", rig.Text);
        Assert.Equal(RichSelection.Caret(2, 0), rig.State.Selection);
        Assert.Same(rig.State.Document, Assert.Single(rig.Changes));
        Assert.False(cancelled.IsCancellationRequested);
        rig.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal("ab|cd", rig.Text);
    }

    /// <summary>An app that has it stored when it answers, on a disk say: one edit, over the selection, as a
    /// picture from a picker goes in.</summary>
    [Fact]
    public void AnAppThatAnswersAtOnce_ReplacesTheSelectionInOneStep()
    {
        using var rig = new Rig(e => e.ImagePasted = (_, _) => Task.FromResult<RichImage?>(new RichImage("cat.png")), P("abcd"));
        rig.State.Select(new RichPosition(0, 1), new RichPosition(0, 3));
        rig.PastePicture();
        Assert.Equal("a|<cat.png>|d", rig.Text);
        Assert.Single(rig.Changes);
        Assert.Equal(new RichImage("cat.png"), rig.State.CurrentImage!.Value.Image);
        rig.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal("abcd", rig.Text);
    }

    /// <summary>Word and Excel put a picture of the text beside it.</summary>
    [Fact]
    public void Text_IsPastedBeforeAPicture_AndPlainTextAlone()
    {
        using var rig = new Rig(P(""));
        rig.Window.Clipboard.SetData(new Dictionary<string, byte[]> { [ClipboardFormats.Png] = Png, [ClipboardFormats.PlainText] = "cells"u8.ToArray() });
        rig.Editor.Paste();
        Assert.Equal("cells", rig.Text);

        rig.Window.Clipboard.SetData(new Dictionary<string, byte[]> { [ClipboardFormats.Png] = Png });
        rig.Editor.Paste(plainText: true);
        Assert.Empty(rig.Asked);

        rig.PastePicture(ClipboardFormats.Jpeg);
        Assert.Equal("image/jpeg", Assert.Single(rig.Asked).Data.MimeType);
    }

    [Fact]
    public void NoPicture_WhereNoneCanGo()
    {
        bool MenuPastes(Rig rig) => ((ITouchTextEditing)rig.Editor).TouchEditItems().Single(i => i.Command == EditCommand.Paste) is { IsDisabled: false };

        using (var rig = new Rig(P("a")))
        {
            rig.Window.Clipboard.SetData(new Dictionary<string, byte[]> { [ClipboardFormats.Png] = Png });
            Assert.True(MenuPastes(rig));
        }
        foreach (var configure in new Action<RichTextEditorElement>[]
        {
            e => e.ImagePasted = null,
            e => e.Features = RichTextFeatures.All & ~RichTextFeatures.Images,
            e => e.ReadOnly = true,
        })
        {
            using var rig = new Rig(configure, P("a"));
            rig.PastePicture();
            Assert.Empty(rig.Asked);
            Assert.Equal("a", rig.Text);
            if (!rig.Editor.ReadOnly) Assert.False(MenuPastes(rig));
        }
        // A table's cell holds text alone.
        using (var rig = new Rig(RichBlock.Cell(0, 0, "x")))
        {
            rig.PastePicture();
            Assert.Empty(rig.Asked);
            Assert.False(MenuPastes(rig));
        }
    }

    // ── While it is stored ──

    [Fact]
    public void WhatIsTypedMeanwhile_GoesAfterIt_AndKeepsTheCaret()
    {
        using var rig = new Rig(P("ab"));
        rig.PastePicture();
        rig.Window.TypeText("cd");
        rig.Window.PressKey(KeyCode.Enter);
        rig.Window.TypeText("ef");
        rig.Caret(new RichPosition(0, 0));
        rig.Window.TypeText("x");
        rig.Store(0, "cat.png");
        Assert.Equal("xab|<cat.png>|cd|ef", rig.Text);
        Assert.Equal(RichSelection.Caret(0, 1), rig.State.Selection);
    }

    [Fact]
    public void WhatItIsPastedOver_GoesAtOnce()
    {
        using var rig = new Rig(P("abcd"));
        rig.State.Select(new RichPosition(0, 1), new RichPosition(0, 3));
        rig.PastePicture();
        Assert.Equal("ad", rig.Text);
        rig.Store(0, "cat.png");
        Assert.Equal("a|<cat.png>|d", rig.Text);
    }

    /// <summary>Two at one place stand as they were pasted, whichever is stored first, and so do two with
    /// text typed between them.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Pictures_StandInTheOrderTheyWerePasted(bool typed, bool secondFirst)
    {
        using var rig = new Rig(P("ab"));
        rig.PastePicture();
        if (typed) rig.Window.TypeText("cd");
        rig.PastePicture();
        rig.Store(secondFirst ? 1 : 0, secondFirst ? "2" : "1");
        rig.Store(secondFirst ? 0 : 1, secondFirst ? "1" : "2");
        Assert.Equal(typed ? "ab|<1>|cd|<2>|" : "ab|<1>|<2>|", rig.Text);
        Assert.Equal(RichSelection.Caret(rig.State.Document.BlockCount - 1, 0), rig.State.Selection);
        Assert.Equal(0, rig.Lines);
    }

    /// <summary>The one that waits goes in when the one before it is given up.</summary>
    [Fact]
    public void APictureThatWaits_DoesNotWaitForOneThatFailed()
    {
        using var rig = new Rig(P("ab"));
        rig.PastePicture();
        rig.PastePicture();
        rig.Store(1, "2");
        Assert.Equal("ab", rig.Text);
        rig.Asked[0].Stored.SetException(new IOException("no room"));
        rig.Session.PumpFrames(2);
        Assert.Equal("no room", Assert.Single(rig.Failures).Message);
        Assert.Equal("ab|<2>|", rig.Text);
    }

    /// <summary>A line marks the place: under the text it is pasted after, over the text it is pasted before.
    /// The rest makes room for it, and it is as tall as the one of a picture that is loading.</summary>
    [Fact]
    public void ALine_MarksThePlace()
    {
        using var rig = new Rig(P("ab"), P("cd"));
        float Top(int block) => rig.Editor.CaretBounds(new RichPosition(block, 0)).Y;
        float first = Top(0), second = Top(1);
        rig.Caret(new RichPosition(0, 1));
        rig.PastePicture();
        Assert.Equal(1, rig.Lines);
        Assert.Equal(first, Top(0));
        float line = Top(1) - second;
        Assert.True(line > second - first, $"{line}");

        rig.Caret(new RichPosition(0, 0));
        rig.PastePicture();
        Assert.Equal(2, rig.Lines);
        Assert.Equal((first + line, second + 2 * line), (Top(0), Top(1)));

        rig.Store(0, null);
        rig.Store(1, null);
        Assert.Equal(0, rig.Lines);
        Assert.Equal((first, second), (Top(0), Top(1)));
        Assert.Empty(rig.Changes);
    }

    [Fact]
    public void AnEditorAsTallAsItsDocument_MakesRoomForTheLine()
    {
        using var rig = new Rig(e => { e.AutoHeight(20, 500); e.Height(Dimension.Auto); }, P("ab"));
        rig.Session.PumpFrame();
        float Height() => rig.Editor.Layout.AbsoluteBorderBox.Height;
        float before = Height();
        rig.PastePicture();
        rig.Session.PumpFrame();
        float waiting = Height();
        Assert.True(waiting > before + 20, $"{before} to {waiting}");
        rig.Store(0, null);
        rig.Session.PumpFrame();
        Assert.Equal(before, Height());
    }

    // ── Called off ──

    /// <summary>Undo takes the paste back, not what was typed before it; after another edit it is that
    /// edit's.</summary>
    [Fact]
    public void Undo_CallsOffThePictureJustPasted()
    {
        using var rig = new Rig(P("ab"));
        rig.Window.TypeText("c");
        rig.PastePicture();
        rig.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        rig.Session.PumpFrame();
        Assert.Equal(("abc", true, 0), (rig.Text, rig.Asked[0].Cancelled.IsCancellationRequested, rig.Lines));
        rig.Store(0, "late.png");
        Assert.Equal("abc", rig.Text);

        // The toolbar's Undo too, where it is the only thing to undo.
        rig.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal(("ab", false), (rig.Text, rig.Editor.CanUndo));
        int looks = 0;
        rig.Editor.SelectionChanged = () => looks++;
        rig.PastePicture();
        Assert.Equal((true, false, 1), (rig.Editor.CanUndo, rig.State.CanUndo, looks));
        Assert.True(RichTextToolbar.Execute(rig.Editor, RichTextCommand.Undo));
        Assert.Equal((false, 2), (rig.Editor.CanUndo, looks));
        Assert.True(rig.Asked[1].Cancelled.IsCancellationRequested);
        rig.Window.TypeText("c");

        rig.PastePicture();
        rig.Window.TypeText("d");
        rig.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal(("abc", false), (rig.Text, rig.Asked[2].Cancelled.IsCancellationRequested));
        rig.Store(2, "cat.png");
        Assert.Equal("abc|<cat.png>|", rig.Text);
    }

    [Fact]
    public void AnotherDocument_ReadOnly_AndLeavingTheWindow_CallItOff()
    {
        void CalledOff(string expected, Action<Rig> how)
        {
            using var rig = new Rig(P("ab"));
            rig.PastePicture();
            how(rig);
            rig.Session.PumpFrame();
            Assert.True(rig.Asked[0].Cancelled.IsCancellationRequested);
            rig.Asked[0].Stored.SetResult(new RichImage("late.png"));
            rig.Session.PumpFrames(2);
            Assert.Equal(expected, rig.Text);
            Assert.Empty(rig.Failures);
        }
        CalledOff("other", r => r.Editor.Document = new RichDocument([P("other")]));
        CalledOff("other", r => r.State.Load(new RichDocument([P("other")])));
        CalledOff("ab", r => r.Editor.ReadOnly = true);
        CalledOff("ab", r => r.Editor.IsEnabled = false);
        CalledOff("ab", r => r.Editor.Parent!.RemoveChild(r.Editor));
    }

    [Fact]
    public void AFailure_IsTheApps_AndACancellationIsNone()
    {
        using var rig = new Rig(P("ab"));
        rig.PastePicture();
        rig.Asked[0].Stored.SetException(new IOException("no room"));
        rig.Session.PumpFrames(2);
        Assert.IsType<IOException>(Assert.Single(rig.Failures));
        rig.PastePicture();
        rig.Asked[1].Stored.SetCanceled();
        rig.Session.PumpFrames(2);
        rig.Editor.ImagePasted = (_, _) => throw new InvalidOperationException("at once");
        rig.PastePicture();
        Assert.Equal(["no room", "at once"], rig.Failures.Select(f => f.Message));
        Assert.Equal(("ab", 0), (rig.Text, rig.Lines));
        Assert.Empty(rig.Changes);
    }

    // ── What the user sees and hears of it ──

    /// <summary>The view stays where it was scrolled to, unless the caret was in it.</summary>
    [Fact]
    public void AnArrivingPicture_DoesNotTakeTheViewBackToTheCaret()
    {
        using var rig = new Rig([.. Enumerable.Range(0, 60).Select(i => P($"line {i}"))]);
        rig.Caret(new RichPosition(2, 0));
        rig.Session.PumpFrame();
        rig.PastePicture();
        var box = rig.Editor.Layout.AbsoluteContentBox;
        rig.Window.Wheel(box.X + 20, box.Y + 20, 0, -20);
        rig.Session.PumpFrame();
        float caret = rig.Editor.CaretBounds(new RichPosition(40, 0)).Y;
        rig.Store(0, "cat.png");
        Assert.Equal(caret, rig.Editor.CaretBounds(new RichPosition(41, 0)).Y);
    }

    [Fact]
    public void AScreenReader_IsToldAPictureIsBeingAdded()
    {
        using var rig = new Rig(P("ab"));
        var bridge = rig.Window.InstallAccessibilityBridge();
        rig.Session.PumpFrames(2);
        rig.PastePicture();
        rig.Session.PumpFrames(2);
        Assert.Equal([HultUIStrings.Current.AddingPicture], bridge.Announcements.Select(a => a.Text));
    }
}
