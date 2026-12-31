using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.RichText;
using HultUI.Platform.Accessibility.Linux;
using Xunit;

namespace HultUI.Platform.Accessibility.Linux.Tests;

/// <summary>
/// A client's caret and selection (AT-SPI's SetCaretOffset, AddSelection, SetSelection and
/// RemoveSelection): what each asks for, and which texts take it. All four were refused, so Orca could
/// not route the caret to a braille cell, nor follow what it reads with the caret.
/// </summary>
public class AtSpiSelectionTests
{
    private static readonly AccessibleText Plain = new("hello world", caret: 3);
    private static readonly AccessibleText Selected = new("hello world", caret: 2, selectionStart: 2, selectionEnd: 5);

    [Fact]
    public void ASelectionIsAdded_OnlyWhereThereIsNone()
    {
        Assert.Equal((6, 11), AtSpiText.AddSelection(Plain, 6, 11));
        Assert.Equal((6, 11), AtSpiText.AddSelection(Plain, 6, -1));   // -1 is the end, as in GetText
        Assert.Null(AtSpiText.AddSelection(Selected, 6, 11));          // one at a time
    }

    [Fact]
    public void ASelectionIsChanged_OnlyTheOneThereIs()
    {
        Assert.Equal((6, 11), AtSpiText.SetSelection(Selected, 0, 6, 11));
        Assert.Equal((6, 11), AtSpiText.SetSelection(Selected, 0, 6, -1));
        Assert.Null(AtSpiText.SetSelection(Selected, 1, 6, 11));
        Assert.Null(AtSpiText.SetSelection(Plain, 0, 6, 11));
    }

    [Fact]
    public void ASelectionIsRemoved_AndTheCaretStays()
    {
        Assert.Equal((2, 2), AtSpiText.RemoveSelection(Selected, 0));
        Assert.Null(AtSpiText.RemoveSelection(Selected, 1));
        Assert.Null(AtSpiText.RemoveSelection(Plain, 0));
    }

    private sealed class Host : IAccessibilityActionHost, IAccessibilityEditActions
    {
        public readonly List<(ElementId Id, int Anchor, int Caret)> Selections = [];

        public void SetSelection(ElementId id, int anchor, int caret, Action? done = null)
        {
            Selections.Add((id, anchor, caret));
            done?.Invoke();
        }

        public void InvokeElement(ElementId id) { }
        public void ToggleElement(ElementId id) { }
        public void SelectElement(ElementId id) { }
        public void FocusElement(ElementId id) { }
        public void SetValue(ElementId id, string value) { }
        public void ScrollBy(ElementId id, float dx, float dy) { }
        public void LongPress(ElementId id) { }
        public void Dismiss(ElementId id) { }
    }

    /// <summary>A host that routes the plain actions only.</summary>
    private sealed class PlainHost : IAccessibilityActionHost
    {
        public void InvokeElement(ElementId id) { }
        public void ToggleElement(ElementId id) { }
        public void SelectElement(ElementId id) { }
        public void FocusElement(ElementId id) { }
    }

    /// <summary>Whether the bridge takes a selection in the element's text, and how often it said that
    /// it was made.</summary>
    private static (bool Taken, int Done) Ask(Element element, IAccessibilityActionHost host)
    {
        var root = BoxElement.New();
        root.AddChild(element);
        using var bridge = new LinuxAccessibilityBridge(host, connect: false);
        bridge.Publish(AccessibilityTreeBuilder.Build(root));
        IAtSpiTree tree = bridge;
        var node = tree.Find(AtSpiAccessible.PathFor(element.Id))!;
        // Not refused for want of a text: a client gets that far with each of these.
        Assert.Contains(AtSpiConstants.TextInterface, node.Interfaces);
        int done = 0;
        return (tree.SetSelection(node, 1, 3, () => done++), done);
    }

    public static TheoryData<string> Fields => ["input", "area", "read-only area", "editor", "read-only editor"];

    [Theory]
    [MemberData(nameof(Fields))]
    public void AField_TakesASelection_ReadOnlyOrNot(string which)
    {
        Element field = which switch
        {
            "input" => TextInput.New("hello"),
            "area" => TextArea.New("hello"),
            "read-only area" => TextArea.New("hello").ReadOnly(),
            "editor" => RichTextEditor.New(RichDocument.FromPlainText("hello")),
            _ => RichTextEditor.New(RichDocument.FromPlainText("hello")).ReadOnly(),
        };
        var host = new Host();
        Assert.Equal((true, 1), Ask(field, host));
        Assert.Equal([(field.Id, 1, 3)], host.Selections);
    }

    [Fact]
    public void ASelectableLabel_TakesASelection()
    {
        var label = TextElement.New("hello").Selectable();
        var host = new Host();
        Assert.Equal((true, 1), Ask(label, host));
        Assert.Equal([(label.Id, 1, 3)], host.Selections);
    }

    private sealed class Words : IAccessibleTextSource
    {
        public AccessibleText? AccessibleText { get; } = new("hello", caret: 0);
    }

    public static TheoryData<string> Others => ["password", "disabled", "disabled label", "canvas", "terminal"];

    [Theory]
    [MemberData(nameof(Others))]
    public void APassword_AFieldOrALabelDisabled_ACanvasAndATerminal_Refuse(string which)
    {
        // A terminal's screen is a document with a text of its own, as this canvas is.
        var canvas = CanvasElement.New().AccessibleRole(which == "terminal" ? AccessibilityRole.Document : AccessibilityRole.Image);
        canvas.TextSource = new Words();
        var disabled = TextInput.New("hello");
        disabled.AccessibleEnabled = false;
        var host = new Host();
        Assert.Equal((false, 0), Ask(which switch
        {
            "password" => TextInput.New("hello").Password(),
            "disabled" => disabled,
            "disabled label" => TextElement.New("hello").Selectable().AccessibleEnabled(false),
            _ => canvas,
        }, host));
        Assert.Empty(host.Selections);
    }

    [Fact]
    public void AHostThatCannotSelect_IsAnsweredNo()
    {
        Assert.Equal((false, 0), Ask(TextInput.New("hello"), new PlainHost()));
    }
}
