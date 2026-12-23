using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.RichText;
using HultUI.Core.Styling;

namespace HultUI.Core.Builders;

/// <summary>What a toolbar button does.</summary>
public enum RichTextCommand
{
    Undo, Redo,
    Bold, Italic, Underline, Strike, Code, Link, ClearFormatting,
    Paragraph, Heading1, Heading2, Heading3,
    BulletList, NumberedList, TaskList, Quote, CodeBlock, Rule,
    AlignStart, AlignCenter, AlignEnd,
    Outdent, Indent,
    /// <summary>The toolbar's picture editor (an address and a description); through
    /// <see cref="RichTextToolbar.Execute"/>, <see cref="RichTextEditorElement.ImageRequested"/>.</summary>
    Image,
    /// <summary>A three-by-three table at the caret.</summary>
    Table,
}

/// <summary>
/// A formatting toolbar for a <see cref="RichTextEditorElement"/>: a button per command, pressed
/// while the selection has that format, and only the commands the editor's
/// <see cref="RichTextFeatures"/> allow. The link button opens an address editor against itself.
/// </summary>
/// <remarks>
/// <para>Like <see cref="FindBar"/>, an object the app keeps and builds each frame: hand it the
/// editor's <see cref="Ref{T}"/> and a callback that rebuilds. So that the buttons follow the caret,
/// wire the editor's <see cref="RichTextEditorElement.SelectionChanged"/> and
/// <see cref="RichTextEditorElement.DocumentChanged"/> to a handler that checks
/// <see cref="IsStale"/> first and rebuilds only while it says the bar on screen no longer shows
/// the editor. Every command is also on <see cref="Execute"/>, for an app that draws its own.</para>
/// <para>Most keys leave every button as it is, and the editor holds its own text and caret, so a
/// rebuild for each key is what makes typing slow: a card in Junction that rebuilt its window on
/// every character made 126 KB a character, and with the check it builds when a button
/// changes.</para>
/// <para>Build it <i>before</i> attaching the ref to the freshly built editor:
/// <see cref="Element.WithRef{T}"/> points the ref at the new element at once, and that one is
/// not the editor on screen until the rebuild is reconciled — its selection is a fresh one.</para>
/// <para>Core takes no icon library (docs/ICONS.md), so buttons are labelled with text — B, I, U,
/// S, H1 — unless <see cref="Icon"/> hands in artwork.</para>
/// </remarks>
public sealed class RichTextToolbar
{
    private readonly Ref<RichTextEditorElement> _editor;
    private readonly Action _onChanged;
    private readonly Ref<ButtonElement> _linkButton = new();
    private readonly Ref<TextInputElement> _linkField = new();
    private readonly Popover _linkPopover;
    private string _linkDraft = "";
    private readonly Ref<ButtonElement> _pictureButton = new();
    private readonly Popover _picturePopover;
    private string _pictureSource = "", _pictureAlt = "";

    public RichTextToolbar(Ref<RichTextEditorElement> editor, Action onChanged)
    {
        _editor = editor;
        _onChanged = onChanged;
        _linkPopover = new Popover(BuildLinkEditor)
        {
            AutomationId = "richtext-link-editor",
            Closed = () => { _editor.Current?.Focus(); _onChanged(); },
        };
        _picturePopover = new Popover(BuildPictureEditor)
        {
            AutomationId = "richtext-picture-editor",
            Closed = () => { _editor.Current?.Focus(); _onChanged(); },
        };
    }

    /// <summary>The buttons, in order; null draws a divider.</summary>
    public IReadOnlyList<RichTextCommand?> Commands { get; set; } = Default;

    public static readonly IReadOnlyList<RichTextCommand?> Default =
    [
        RichTextCommand.Undo, RichTextCommand.Redo, null,
        RichTextCommand.Heading1, RichTextCommand.Heading2, RichTextCommand.Heading3, null,
        RichTextCommand.Bold, RichTextCommand.Italic, RichTextCommand.Underline, RichTextCommand.Strike,
        RichTextCommand.Code, RichTextCommand.Link, null,
        RichTextCommand.BulletList, RichTextCommand.NumberedList, RichTextCommand.TaskList,
        RichTextCommand.Quote, RichTextCommand.CodeBlock, RichTextCommand.Rule, null,
        RichTextCommand.Table, RichTextCommand.Image, null,
        RichTextCommand.AlignStart, RichTextCommand.AlignCenter, RichTextCommand.AlignEnd,
    ];

    /// <summary>Artwork for a command's button; null, or a null result, keeps its text label.</summary>
    public Func<RichTextCommand, Element?>? Icon { get; set; }

    public float ButtonSize { get; set; } = 28f;

    /// <summary>Whether the link editor is open.</summary>
    public bool IsLinkEditorOpen => _linkPopover.IsOpen;

    /// <summary>Which of a bar's buttons are there, pressed and enabled, a bit per command.</summary>
    private readonly record struct BarState(ulong Available, ulong Active, ulong Enabled);

    private BarState _built;

    /// <summary>
    /// True when a build now would make other buttons than the last one made: one pressed or
    /// released, enabled or disabled, come or gone. A typed character or a caret move that
    /// changes none of them needs no rebuild for the bar's sake.
    /// </summary>
    public bool IsStale => StateOf(_editor.Current) != _built;

    private BarState StateOf(RichTextEditorElement? editor)
    {
        BarState state = default;
        if (editor is null) return state;
        // By index: IsStale asks on every key, and a foreach over the list's interface boxes an enumerator.
        var commands = Commands;
        for (int i = 0; i < commands.Count; i++)
        {
            if (commands[i] is not { } c || !IsAvailable(editor, c)) continue;
            ulong bit = 1UL << (int)c;
            state = new BarState(state.Available | bit,
                IsActive(editor, c) ? state.Active | bit : state.Active,
                !editor.ReadOnly && IsEnabled(editor, c) ? state.Enabled | bit : state.Enabled);
        }
        return state;
    }

    public Element Build()
    {
        var editor = _editor.Current;
        _built = StateOf(editor);
        var row = Flex.Row(gap: 2).AlignItems(AlignItems.Center).FlexWrap(FlexWrap.Wrap)
            .AccessibleName(HultUIStrings.Current.FormattingToolbar).AutomationId("richtext-toolbar");
        row.Role = Accessibility.AccessibilityRole.Group;
        // Built before its editor is on screen (a page's first build), the bar has no editor to
        // ask, and every button is off until the editor says its selection moved. A reader reached
        // the bar first and found nothing to press: TalkBack read its buttons as one stop of
        // disabled names (the Fluent sample, a Galaxy S25). Once laid out, the editor is there,
        // and the owner builds the bar again. The handler goes with the next build.
        if (editor is null)
            row.OnLayoutChanged(_ => { if (_editor.Current is not null && IsStale) _onChanged(); });

        bool lastWasDivider = true;
        foreach (var command in Commands)
        {
            if (command is not { } c)
            {
                if (!lastWasDivider) row.AddChild(Divider());
                lastWasDivider = true;
                continue;
            }
            if (editor is not null && !IsAvailable(editor, c)) continue;
            row.AddChild(BuildButton(editor, c));
            lastWasDivider = false;
        }
        return row;
    }

    private Element Divider() =>
        Box.New().Width(1).Height(ButtonSize - 8).Margin(new Thickness(0, 4, 0, 4))
            .Background(new Color(128, 128, 128, 90));

    private ButtonElement BuildButton(RichTextEditorElement? editor, RichTextCommand command)
    {
        bool active = editor is not null && IsActive(editor, command);
        bool enabled = editor is not null && !editor.ReadOnly && IsEnabled(editor, command);
        var button = Button.New(active ? ButtonVariant.Secondary : ButtonVariant.Ghost)
            // At least square, wider for a label that needs it (H2 in a wide face): a fixed
            // width wrapped it onto two lines.
            .MinWidth(Dimension.Px(ButtonSize)).Height(Dimension.Px(ButtonSize))
            .Padding(new Thickness(0, 4, 0, 4))
            .Enabled(enabled)
            .Tooltip(TooltipOf(command))
            .AccessibleName(NameOf(command))
            .AutomationId("richtext-" + command.ToString().ToLowerInvariant());
        button.AccessibleToggled = IsToggle(command) ? active : null;
        button.AccessibleDescription = KeysOf(command);

        if (Icon?.Invoke(command) is { } icon)
            button.AddChild(icon);
        else
        {
            button.AddChild(Label(command));
            button.AccessibleName = SpokenNameOf(command);
        }

        button.OnClick(_ =>
        {
            if (_editor.Current is not { } e) return;
            if (command == RichTextCommand.Link)
            {
                OpenLinkEditor();
                return;
            }
            if (command == RichTextCommand.Image)
            {
                OpenPictureEditor();
                return;
            }
            bool done = Execute(e, command);
            e.Focus();
            // What a button that is no toggle did, said: a reader hears a toggle's new state, but
            // of an insertion only the click. A horizontal rule went in with TalkBack's sound and
            // no words (the Fluent sample, a Galaxy S25).
            if (done && DoneWords(command) is { } words) e.Announce(words);
            _onChanged();
        });
        if (command == RichTextCommand.Link) button.WithRef(_linkButton);
        if (command == RichTextCommand.Image) button.WithRef(_pictureButton);
        return button;
    }

    // B in bold, I in italic, U underlined, S struck: the label shows what the button does.
    private static Element Label(RichTextCommand command)
    {
        var text = Text.New(LabelOf(command)).FontSize(13).MaxLines(1);
        return command switch
        {
            RichTextCommand.Bold => text.FontWeight(FontWeight.Bold),
            RichTextCommand.Italic => text.Italic(),
            RichTextCommand.Underline => text.Underline(),
            RichTextCommand.Strike => text.Strikethrough(),
            RichTextCommand.Code or RichTextCommand.CodeBlock => text.FontFamily("monospace"),
            RichTextCommand.Heading1 or RichTextCommand.Heading2 or RichTextCommand.Heading3 => text.FontWeight(FontWeight.SemiBold),
            _ => text,
        };
    }

    // ── The link editor ──

    /// <summary>Opens the address editor against the link button: filled with the link the caret
    /// is in, if any. What Ctrl+K should do — wire it with
    /// <see cref="RichTextEditorExtensions.OnLinkRequested"/>.</summary>
    public void OpenLinkEditor()
    {
        if (_editor.Current is not { } e || _linkButton.Current is not { } anchor) return;
        _linkDraft = e.State.LinkRangeAt(e.State.Selection.Focus)?.Target ?? e.State.SelectionMarks.Link ?? "";
        _linkPopover.AccessibleName = HultUIStrings.Current.Link;
        _linkPopover.Open(anchor);
        _onChanged();
    }

    private Element BuildLinkEditor()
    {
        var field = TextInput.New(_linkDraft)
            .PlaceholderText("https://")
            .OnTextChanged(t => _linkDraft = t)
            .Width(Dimension.Px(260))
            .AccessibleName(HultUIStrings.Current.Address)
            .AutomationId("richtext-link-address");
        field.OnKeyDown(k =>
        {
            if (k.Key == KeyCode.Enter) { ApplyLink(); k.StopPropagation = true; }
        });
        field.WithRef(_linkField);

        bool inLink = _editor.Current is { } e && e.State.LinkRangeAt(e.State.Selection.Focus) is not null;
        var apply = Button.New(HultUIStrings.Current.Apply).OnClick(_ => ApplyLink()).AutomationId("richtext-link-apply");
        var remove = Button.New(HultUIStrings.Current.Remove, ButtonVariant.Secondary).Enabled(inLink)
            .OnClick(_ => { _editor.Current?.State.SetLink(null); _linkPopover.Close(); })
            .AutomationId("richtext-link-remove");

        return Flex.Row(gap: 8).AlignItems(AlignItems.Center).Padding(10).Children(field, apply, remove);
    }

    // With a selection, the selection becomes the link; inside a link, the link changes; at a
    // bare caret, the address goes in as its own text.
    private void ApplyLink()
    {
        string target = _linkDraft.Trim();
        if (_editor.Current is { } e && target.Length > 0)
        {
            var s = e.State;
            if (!s.SetLink(target) && s.Selection.IsCollapsed)
                s.InsertLink(target, target);
        }
        _linkPopover.Close();
    }

    // ── The picture editor ──

    /// <summary>Whether the picture editor is open.</summary>
    public bool IsPictureEditorOpen => _picturePopover.IsOpen;

    /// <summary>Opens the picture editor against the Picture button: an address and the words
    /// for what it shows, filled from the picture selected, if any. The address is whatever the
    /// editor's <see cref="RichTextEditorElement.ImageResolver"/> reads. Wire the context menu's
    /// Change picture to it with <see cref="RichTextEditorExtensions.OnImageRequested"/>; an app
    /// with a picker of its own leaves <see cref="RichTextCommand.Image"/> out of
    /// <see cref="Commands"/> and wires that instead.</summary>
    public void OpenPictureEditor()
    {
        if (_editor.Current is not { } e || _pictureButton.Current is not { } anchor) return;
        var current = e.State.CurrentImage?.Image;
        _pictureSource = current?.Source ?? "";
        _pictureAlt = current?.Alt ?? "";
        _picturePopover.AccessibleName = HultUIStrings.Current.Picture;
        _picturePopover.Open(anchor);
        _onChanged();
    }

    private Element BuildPictureEditor()
    {
        bool changing = _editor.Current?.State.CurrentImage is not null;
        var source = TextInput.New(_pictureSource)
            .PlaceholderText(HultUIStrings.Current.Address)
            .OnTextChanged(t => _pictureSource = t)
            .Width(Dimension.Px(260))
            .AccessibleName(HultUIStrings.Current.Address)
            .AutomationId("richtext-picture-source");
        var alt = TextInput.New(_pictureAlt)
            .PlaceholderText(HultUIStrings.Current.PictureDescriptionPlaceholder)
            .OnTextChanged(t => _pictureAlt = t)
            .Width(Dimension.Px(260))
            .AccessibleName(HultUIStrings.Current.PictureDescription)
            .AutomationId("richtext-picture-alt");
        foreach (var field in new[] { source, alt })
            field.OnKeyDown(k =>
            {
                if (k.Key == KeyCode.Enter) { ApplyPicture(); k.StopPropagation = true; }
            });
        var apply = Button.New(changing ? HultUIStrings.Current.Apply : HultUIStrings.Current.Insert).OnClick(_ => ApplyPicture()).AutomationId("richtext-picture-apply");
        return Flex.Column(gap: 8).Padding(10).Children(source, alt, Flex.Row(gap: 8).Children(apply));
    }

    // On a picture, it changes; anywhere else a new one goes in at the caret.
    private void ApplyPicture()
    {
        string source = _pictureSource.Trim();
        if (_editor.Current is { } e && source.Length > 0)
        {
            var s = e.State;
            if (s.CurrentImage is { } current)
                s.SetImage(current.Block, current.Image with { Source = source, Alt = _pictureAlt.Trim() });
            else
                s.InsertImage(new RichImage(source, _pictureAlt.Trim()));
        }
        _picturePopover.Close();
    }

    // ── Commands ──

    /// <summary>Whether the editor's features allow <paramref name="command"/>.</summary>
    public static bool IsAvailable(RichTextEditorElement editor, RichTextCommand command)
    {
        var f = editor.Features;
        return command switch
        {
            RichTextCommand.Bold => f.Allows(RichTextFeatures.Bold),
            RichTextCommand.Italic => f.Allows(RichTextFeatures.Italic),
            RichTextCommand.Underline => f.Allows(RichTextFeatures.Underline),
            RichTextCommand.Strike => f.Allows(RichTextFeatures.Strike),
            RichTextCommand.Code => f.Allows(RichTextFeatures.InlineCode),
            RichTextCommand.Link => f.Allows(RichTextFeatures.Links),
            RichTextCommand.Heading1 or RichTextCommand.Heading2 or RichTextCommand.Heading3 => f.Allows(RichTextFeatures.Headings),
            RichTextCommand.BulletList or RichTextCommand.NumberedList => f.Allows(RichTextFeatures.Lists),
            RichTextCommand.TaskList => f.Allows(RichTextFeatures.TaskLists),
            RichTextCommand.Quote => f.Allows(RichTextFeatures.Quotes),
            RichTextCommand.CodeBlock => f.Allows(RichTextFeatures.CodeBlocks),
            RichTextCommand.Rule => f.Allows(RichTextFeatures.Rules),
            RichTextCommand.AlignStart or RichTextCommand.AlignCenter or RichTextCommand.AlignEnd => f.Allows(RichTextFeatures.Alignment),
            RichTextCommand.Image => f.Allows(RichTextFeatures.Images),
            RichTextCommand.Table => f.Allows(RichTextFeatures.Tables),
            _ => true,
        };
    }

    // In a table, nothing that makes a block: a cell is a cell.
    private static bool IsEnabled(RichTextEditorElement editor, RichTextCommand command) => command switch
    {
        RichTextCommand.Undo => editor.State.CanUndo,
        RichTextCommand.Redo => editor.State.CanRedo,
        RichTextCommand.Paragraph or RichTextCommand.Heading1 or RichTextCommand.Heading2 or RichTextCommand.Heading3
            or RichTextCommand.BulletList or RichTextCommand.NumberedList or RichTextCommand.TaskList
            or RichTextCommand.Quote or RichTextCommand.CodeBlock or RichTextCommand.Rule
            or RichTextCommand.Image or RichTextCommand.Table
            or RichTextCommand.Outdent or RichTextCommand.Indent => editor.State.CurrentTable is null,
        _ => true,
    };

    /// <summary>What a reader is told a command that is no toggle did; null for a toggle, whose new
    /// state it hears, and for one that opens an editor of its own.</summary>
    private static string? DoneWords(RichTextCommand command) => command switch
    {
        RichTextCommand.Undo => HultUIStrings.Current.Undone,
        RichTextCommand.Redo => HultUIStrings.Current.Redone,
        RichTextCommand.Rule => HultUIStrings.Current.RuleInserted,
        RichTextCommand.Table => HultUIStrings.Current.TableInserted,
        RichTextCommand.Indent => HultUIStrings.Current.Indented,
        RichTextCommand.Outdent => HultUIStrings.Current.Outdented,
        RichTextCommand.ClearFormatting => HultUIStrings.Current.FormattingCleared,
        _ => null,
    };

    private static bool IsToggle(RichTextCommand command) =>
        command is not (RichTextCommand.Undo or RichTextCommand.Redo or RichTextCommand.Rule
            or RichTextCommand.Outdent or RichTextCommand.Indent or RichTextCommand.ClearFormatting
            or RichTextCommand.Image or RichTextCommand.Table);

    /// <summary>Whether the selection already has what <paramref name="command"/> makes: a
    /// button drawn pressed.</summary>
    public static bool IsActive(RichTextEditorElement editor, RichTextCommand command)
    {
        var s = editor.State;
        var marks = s.SelectionMarks;
        return command switch
        {
            RichTextCommand.Bold => marks.Has(InlineStyle.Bold),
            RichTextCommand.Italic => marks.Has(InlineStyle.Italic),
            RichTextCommand.Underline => marks.Has(InlineStyle.Underline),
            RichTextCommand.Strike => marks.Has(InlineStyle.Strike),
            RichTextCommand.Code => marks.Has(InlineStyle.Code),
            RichTextCommand.Link => marks.Link is not null || s.LinkRangeAt(s.Selection.Focus) is not null && s.Selection.IsCollapsed,
            RichTextCommand.Paragraph => s.SelectionIs(BlockKind.Paragraph),
            RichTextCommand.Heading1 => s.SelectionIs(BlockKind.Heading, 1),
            RichTextCommand.Heading2 => s.SelectionIs(BlockKind.Heading, 2),
            RichTextCommand.Heading3 => s.SelectionIs(BlockKind.Heading, 3),
            RichTextCommand.BulletList => s.SelectionIs(BlockKind.BulletItem),
            RichTextCommand.NumberedList => s.SelectionIs(BlockKind.NumberedItem),
            RichTextCommand.TaskList => s.SelectionIs(BlockKind.TaskItem),
            RichTextCommand.Quote => s.SelectionIs(BlockKind.Quote),
            RichTextCommand.CodeBlock => s.SelectionIs(BlockKind.CodeBlock),
            RichTextCommand.AlignStart => s.CurrentBlock.Align == BlockAlign.Start,
            RichTextCommand.AlignCenter => s.CurrentBlock.Align == BlockAlign.Center,
            RichTextCommand.AlignEnd => s.CurrentBlock.Align == BlockAlign.End,
            _ => false,
        };
    }

    /// <summary>Does <paramref name="command"/> to the editor's selection. The link command needs
    /// an address, which only the toolbar's editor (or the app's) can ask for: here it removes
    /// the link the selection is in, if any.</summary>
    public static bool Execute(RichTextEditorElement editor, RichTextCommand command)
    {
        if (editor.ReadOnly) return false;
        var s = editor.State;
        return command switch
        {
            RichTextCommand.Undo => s.Undo(),
            RichTextCommand.Redo => s.Redo(),
            RichTextCommand.Bold => s.ToggleStyle(InlineStyle.Bold),
            RichTextCommand.Italic => s.ToggleStyle(InlineStyle.Italic),
            RichTextCommand.Underline => s.ToggleStyle(InlineStyle.Underline),
            RichTextCommand.Strike => s.ToggleStyle(InlineStyle.Strike),
            RichTextCommand.Code => s.ToggleStyle(InlineStyle.Code),
            RichTextCommand.Link => s.SetLink(null),
            RichTextCommand.ClearFormatting => s.ClearFormatting(),
            RichTextCommand.Paragraph => s.SetBlockKind(BlockKind.Paragraph),
            RichTextCommand.Heading1 => s.ToggleBlockKind(BlockKind.Heading, 1),
            RichTextCommand.Heading2 => s.ToggleBlockKind(BlockKind.Heading, 2),
            RichTextCommand.Heading3 => s.ToggleBlockKind(BlockKind.Heading, 3),
            RichTextCommand.BulletList => s.ToggleBlockKind(BlockKind.BulletItem),
            RichTextCommand.NumberedList => s.ToggleBlockKind(BlockKind.NumberedItem),
            RichTextCommand.TaskList => s.ToggleBlockKind(BlockKind.TaskItem),
            RichTextCommand.Quote => s.ToggleBlockKind(BlockKind.Quote),
            RichTextCommand.CodeBlock => s.ToggleBlockKind(BlockKind.CodeBlock),
            RichTextCommand.Rule => s.InsertRule(),
            RichTextCommand.AlignStart => s.SetAlign(BlockAlign.Start),
            RichTextCommand.AlignCenter => s.SetAlign(BlockAlign.Center),
            RichTextCommand.AlignEnd => s.SetAlign(BlockAlign.End),
            RichTextCommand.Outdent => s.Outdent(),
            RichTextCommand.Indent => s.Indent(),
            RichTextCommand.Table => s.InsertTable(),
            RichTextCommand.Image => editor.ImageRequested is { } request && Run(request),
            _ => false,
        };
    }

    private static bool Run(Action action)
    {
        action();
        return true;
    }

    public static string LabelOf(RichTextCommand command) => command switch
    {
        RichTextCommand.Undo => "↶",
        RichTextCommand.Redo => "↷",
        RichTextCommand.Bold => HultUIStrings.Current.BoldLetter,
        RichTextCommand.Italic => HultUIStrings.Current.ItalicLetter,
        RichTextCommand.Underline => HultUIStrings.Current.UnderlineLetter,
        RichTextCommand.Strike => HultUIStrings.Current.StrikethroughLetter,
        RichTextCommand.Code => "<>",
        RichTextCommand.Link => HultUIStrings.Current.Link,   // no emoji: it has its own colours, not the theme's
        RichTextCommand.ClearFormatting => HultUIStrings.Current.ClearFormattingLetters,
        RichTextCommand.Paragraph => "¶",
        RichTextCommand.Heading1 => HultUIStrings.Current.HeadingLetters(1),
        RichTextCommand.Heading2 => HultUIStrings.Current.HeadingLetters(2),
        RichTextCommand.Heading3 => HultUIStrings.Current.HeadingLetters(3),
        RichTextCommand.BulletList => "•",
        RichTextCommand.NumberedList => "1.",
        RichTextCommand.TaskList => "☐",
        RichTextCommand.Quote => "❝",
        RichTextCommand.CodeBlock => "{}",
        RichTextCommand.Rule => "—",
        RichTextCommand.AlignStart => "⇤",
        RichTextCommand.AlignCenter => "≡",
        RichTextCommand.AlignEnd => "⇥",
        RichTextCommand.Outdent => "⇠",
        RichTextCommand.Indent => "⇢",
        RichTextCommand.Image => HultUIStrings.Current.PictureLetters,
        RichTextCommand.Table => HultUIStrings.Current.TableLetters,
        _ => command.ToString(),
    };

    /// <summary>The command's name in the app's language (<see cref="HultUIStrings"/>).</summary>
    public static string NameOf(RichTextCommand command)
    {
        var s = HultUIStrings.Current;
        return command switch
        {
            RichTextCommand.Undo => s.Undo,
            RichTextCommand.Redo => s.Redo,
            RichTextCommand.Bold => s.Bold,
            RichTextCommand.Italic => s.Italic,
            RichTextCommand.Underline => s.Underline,
            RichTextCommand.Strike => s.Strikethrough,
            RichTextCommand.Code => s.InlineCode,
            RichTextCommand.Link => s.Link,
            RichTextCommand.ClearFormatting => s.ClearFormatting,
            RichTextCommand.Paragraph => s.Paragraph,
            RichTextCommand.Heading1 => s.Heading(1),
            RichTextCommand.Heading2 => s.Heading(2),
            RichTextCommand.Heading3 => s.Heading(3),
            RichTextCommand.BulletList => s.BulletedList,
            RichTextCommand.NumberedList => s.NumberedList,
            RichTextCommand.TaskList => s.TaskList,
            RichTextCommand.Quote => s.Quote,
            RichTextCommand.CodeBlock => s.CodeBlock,
            RichTextCommand.Rule => s.HorizontalRule,
            RichTextCommand.AlignStart => s.AlignLeft,
            RichTextCommand.AlignCenter => s.AlignCenter,
            RichTextCommand.AlignEnd => s.AlignRight,
            RichTextCommand.Outdent => s.Outdent,
            RichTextCommand.Indent => s.Indent,
            RichTextCommand.Image => s.Picture,
            RichTextCommand.Table => s.Table,
            _ => command.ToString(),
        };
    }

    /// <summary>The name with the letters the button shows, where they are not in it: someone who
    /// presses buttons by saying what they see says "H1" (WCAG 2.5.3). A translation may put any letters
    /// on a button, or leave "B" on one it named "Fet".</summary>
    private static string SpokenNameOf(RichTextCommand command)
    {
        string name = NameOf(command), label = LabelOf(command);
        bool letters = label.Length > 0 && char.IsLetter(label[0]);
        return letters && (command == RichTextCommand.Image || !name.Contains(label, StringComparison.OrdinalIgnoreCase))
            ? $"{name} ({label})" : name;
    }

    public static string TooltipOf(RichTextCommand command) =>
        KeysOf(command) is { } keys ? $"{NameOf(command)} ({keys})" : NameOf(command);

    private static string? KeysOf(RichTextCommand command) => ChordOf(command)?.ToDisplayString();

    /// <summary>The keys of <see cref="RichTextEditorElement"/> that do the same as the button; null for none.</summary>
    internal static KeyChord? ChordOf(RichTextCommand command)
    {
        const KeyModifiers Ctrl = KeyModifiers.Ctrl, CtrlAlt = Ctrl | KeyModifiers.Alt, CtrlShift = Ctrl | KeyModifiers.Shift;
        return command switch
        {
            RichTextCommand.Undo => new(KeyCode.Z, Ctrl),
            RichTextCommand.Redo => new(KeyCode.Y, Ctrl),
            RichTextCommand.Bold => new(KeyCode.B, Ctrl),
            RichTextCommand.Italic => new(KeyCode.I, Ctrl),
            RichTextCommand.Underline => new(KeyCode.U, Ctrl),
            RichTextCommand.Strike => new(KeyCode.X, CtrlShift),
            RichTextCommand.Code => new(KeyCode.E, Ctrl),
            RichTextCommand.Link => new(KeyCode.K, Ctrl),
            RichTextCommand.Heading1 => new(KeyCode.Digit1, CtrlAlt),
            RichTextCommand.Heading2 => new(KeyCode.Digit2, CtrlAlt),
            RichTextCommand.Heading3 => new(KeyCode.Digit3, CtrlAlt),
            RichTextCommand.Paragraph => new(KeyCode.Digit0, CtrlAlt),
            RichTextCommand.NumberedList => new(KeyCode.Digit7, CtrlShift),
            RichTextCommand.BulletList => new(KeyCode.Digit8, CtrlShift),
            RichTextCommand.TaskList => new(KeyCode.Digit9, CtrlShift),
            _ => null,
        };
    }
}
