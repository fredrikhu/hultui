using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Core.Reactivity;
using HultUI.Core.RichText;
using HultUI.Testing;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A key HultUI names in a menu, a tooltip or a chip does what is beside it, and is named in the app's
/// language (plan 25, step 1.3c).
/// </summary>
public sealed class ShownKeysTests
{
    private sealed class German : HultUIStrings
    {
        public override string KeyCtrl => "Strg";
        public override string KeyShift => "Umschalt";
        public override string KeyDelete => "Entf";
    }

    // ── A menu item's chord ──

    [Fact]
    public void AnItemsChord_IsShownInTheAppsLanguage_AlsoByAnItemTheAppKeeps()
    {
        var item = new ContextMenuItem { Label = "Remove", Chord = new(KeyCode.Delete, KeyModifiers.Ctrl | KeyModifiers.Shift) };
        Assert.Equal("Ctrl+Shift+Delete", item.ShortcutHint);
        Assert.Same(item.ShortcutHint, item.ShortcutHint);   // a menu asks on every frame it paints
        try
        {
            Strings.Use(new German());
            Assert.Equal("Strg+Umschalt+Entf", item.ShortcutHint);
        }
        finally { Strings.Use(new HultUIStrings()); }
        Assert.Equal("Ctrl+Shift+Delete", item.ShortcutHint);
    }

    [Fact]
    public void TheAppsOwnHint_Wins_AndWithNeitherThereIsNone()
    {
        Assert.Equal("Del or Entf", new ContextMenuItem { Chord = new(KeyCode.Delete), ShortcutHint = "Del or Entf" }.ShortcutHint);
        Assert.Null(new ContextMenuItem { Label = "Remove" }.ShortcutHint);
        Assert.Null(new ContextMenuItem { Label = "Remove", Chord = null }.Chord);
    }

    /// <summary>It is drawn beside the label and part of what a reader hears.</summary>
    [Fact]
    public void AnItemsChord_IsDrawn_AndReadOut()
    {
        using var scene = new MarkedScene();
        var target = scene.Show(Box.New().Width(200).Height(100));
        target.ContextMenuItems = () => [new ContextMenuItem { Label = "Remove", Chord = new(KeyCode.Delete), Action = () => { } }];
        scene.Menu(target);
        Assert.Superset(new HashSet<string> { "drawn: Remove", "drawn: Delete", "Name: Remove, Delete" }, scene.OnScreen().ToHashSet());
    }

    // ── What HultUI's own menus and bars show is what its controls answer to ──

    private static string Text(Element editor) => editor switch
    {
        TextInputElement field => field.Text,
        TextAreaElement area => area.Text,
        _ => string.Join("\n", ((RichTextEditorElement)editor).Document.Blocks.Select(b => b.Text)),
    };

    private static string Selected(Element editor) => editor switch
    {
        TextInputElement field => field.SelectedText,
        TextAreaElement area => area.SelectedText,
        _ => $"{((RichTextEditorElement)editor).State.Selection}",
    };

    /// <summary>Every item of a text control's menu, chosen, and its chord, pressed, leave the same text,
    /// selection and clipboard, and not what was there before.</summary>
    [Theory]
    [InlineData("field")]
    [InlineData("area")]
    [InlineData("rich")]
    public void AnEditItemsKeys_DoWhatTheItemDoes(string kind)
    {
        foreach (var command in Enum.GetValues<EditCommand>())
        {
            var chosen = After(command, item => item.Action!());
            KeyChord? shown = null;
            var pressed = After(command, item => shown = item.Chord, () => shown);
            Assert.NotEqual(After(command, _ => { }), chosen);
            Assert.Equal((command, chosen), (command, pressed));
        }

        (string, string, string?) After(EditCommand command, Action<ContextMenuItem> act, Func<KeyChord?>? press = null)
        {
            using var session = HeadlessSession.Create();
            Element editor = kind switch
            {
                "field" => TextInput.New("some text").Width(300),
                "area" => TextArea.New("some text").Width(300).Height(100),
                _ => RichTextEditor.New(new RichDocument([RichBlock.Paragraph("some text")])).Width(300).Height(100),
            };
            session.Window.SetRoot(Flex.Column().Children(editor));
            session.PumpFrame();
            session.Window.Clipboard.SetText("pasted");
            editor.Focus();
            session.Window.PressKey(KeyCode.End);
            session.Window.TypeText("!");
            if (command == EditCommand.Redo) session.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
            if (command is EditCommand.Cut or EditCommand.Copy) session.Window.PressKey(KeyCode.Home, KeyModifiers.Shift);
            session.PumpFrame();

            var items = ((IReadOnlyList<ContextMenuItem>)editor.ContextMenuItems!()).Where(i => i.Command == command);
            act(Assert.Single(items));
            if (press?.Invoke() is { } chord) session.Window.PressKey(chord.Key, chord.Modifiers);
            session.PumpFrame();
            return (Text(editor), Selected(editor), session.Window.Clipboard.GetText());
        }
    }

    /// <summary>Every key in the formatting toolbar's tooltips does in the editor what its button does.</summary>
    [Fact]
    public void AToolbarButtonsKeys_DoWhatTheButtonDoes()
    {
        var keyed = Enum.GetValues<RichTextCommand>().Where(c => RichTextToolbar.ChordOf(c) is not null).ToList();
        Assert.Equal(15, keyed.Count);
        foreach (var command in keyed)
        {
            var before = After(command, (_, _) => { });
            var clicked = After(command, (session, _) => session.Window.FindByAutomationId("richtext-" + command.ToString().ToLowerInvariant())!.Click());
            var pressed = After(command, (session, editor) =>
            {
                editor.Focus();
                var chord = RichTextToolbar.ChordOf(command)!.Value;
                session.Window.PressKey(chord.Key, chord.Modifiers);
            });
            Assert.NotEqual(before, clicked);
            Assert.Equal((command, clicked), (command, pressed));
        }

        static string After(RichTextCommand command, Action<HeadlessSession, RichTextEditorElement> act)
        {
            using var session = HeadlessSession.Create(1200, 600);
            var editor = new Ref<RichTextEditorElement>();
            Page page = null!;
            var bar = new RichTextToolbar(editor, () => page.Refresh()) { Commands = [.. RichTextToolbar.Default, RichTextCommand.Paragraph] };
            // One heading, to be made a paragraph; the rest start from a paragraph.
            var first = command == RichTextCommand.Paragraph ? RichBlock.Heading(1, "some text") : RichBlock.Paragraph("some text");
            var text = new RichDocument([first]);
            page = new Page(() => Flex.Column().Children(bar.Build(), RichTextEditor.New(text).Height(300).OnLinkRequested(() => bar.OpenLinkEditor()).WithRef(editor)));
            session.Window.SetRoot(page.Mount());
            session.PumpFrames(2);
            editor.Current!.Focus();
            session.Window.PressKey(KeyCode.End);
            session.Window.TypeText("!");
            if (command == RichTextCommand.Redo) session.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
            editor.Current.State.SelectAll();
            page.Refresh();
            session.PumpFrames(2);
            act(session, editor.Current);
            session.PumpFrames(2);
            return $"{RichHtml.Write(editor.Current.Document.Blocks)} link editor: {bar.IsLinkEditorOpen}";
        }
    }

    /// <summary>The find bar's tooltips name keys it answers to: each, read from the button and pressed in
    /// the field, does what the button does.</summary>
    [Theory]
    [InlineData("find-case")]
    [InlineData("find-regex")]
    [InlineData("find-prev")]
    [InlineData("find-next")]
    [InlineData("find-close")]
    public void AFindButtonsKeys_DoWhatTheButtonDoes(string id)
    {
        var before = After((_, _) => { });
        var clicked = After((_, button) => button.Click());
        var pressed = After((session, button) =>
        {
            var chord = KeyChord.Parse(button.Description)!.Value;
            session.Window.FindByAutomationId("find-input")!.Element.Focus();
            session.Window.PressKey(chord.Key, chord.Modifiers);
        });
        Assert.NotEqual(before, clicked);
        Assert.Equal(clicked, pressed);

        (bool, bool, bool, int) After(Action<HeadlessSession, AccessibilityHandle> act)
        {
            using var session = HeadlessSession.Create();
            FindBar find = null!;
            var page = new Page(() => Flex.Column().Children(find.IsOpen ? find.Build() : Box.New(), Box.New())) { AfterBuild = () => find.Service() };
            find = new FindBar(page.Refresh);
            find.Search.Bind(5, 1, (_, _) => "same");
            session.Window.SetRoot(page.Mount());
            find.Open();
            find.Search.SetQuery("same");
            session.PumpFrames(2);
            act(session, new AccessibilityHandle(session.Window, id));
            session.PumpFrames(2);
            return (find.IsOpen, find.Search.MatchCase, find.Search.UseRegex, find.Search.Index);
        }
    }

    private readonly record struct AccessibilityHandle(HeadlessWindow Window, string Id)
    {
        public string? Description => Window.FindByAutomationId(Id)!.Node.Description;
        public void Click() => Window.FindByAutomationId(Id)!.Click();
    }

    private sealed class Page(Func<Element> build) : Component
    {
        public Action? AfterBuild;
        public void Refresh() => MarkDirty();
        public override Element Build() => build();
        protected internal override void OnAfterBuild() => AfterBuild?.Invoke();
    }
}
