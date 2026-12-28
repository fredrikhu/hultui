using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Reactivity;
using HultUI.Core.RichText;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Controls that had no name, or said nothing of what they showed (plan 25, step 0.5): a spinner, a
/// question in a dialog, a toolbar button that shows letters its name lacks.
/// </summary>
public sealed class SpokenNamesTests
{
    private static List<AccessibilityNode> Nodes(HeadlessSession session)
    {
        session.PumpFrame();
        return [.. Walk(session.Window.AccessibilityTree)];
        static IEnumerable<AccessibilityNode> Walk(AccessibilityNode n) => n.Children.SelectMany(Walk).Prepend(n);
    }

    [Fact]
    public void ASpinner_HasAName_AndSaysItOnceItHasTurnedForASecond()
    {
        using var session = HeadlessSession.Create(300, 200);
        var bridge = session.Window.InstallAccessibilityBridge();
        session.Window.SetRoot(Flex.Row().Children(Spinner.New(), Spinner.New().AccessibleName("Fetching origin")));
        session.PumpFrame();
        Assert.Equal(["Loading", "Fetching origin"],
            Nodes(session).Where(n => n.Role == AccessibilityRole.ProgressBar).Select(n => n.Name));

        session.PumpFrame(TimeSpan.FromMilliseconds(800));
        Assert.Empty(bridge.Announcements);
        session.PumpFrame(TimeSpan.FromMilliseconds(300));
        session.PumpFrames(200);   // turning on: once each

        Assert.Equal(["Loading", "Fetching origin"], bridge.Announcements.Select(a => a.Text));
    }

    [Fact]
    public void ASpinnerGoneWithinTheSecond_SaysNothing()
    {
        using var session = HeadlessSession.Create(300, 200);
        var bridge = session.Window.InstallAccessibilityBridge();
        var row = Flex.Row().Children(Spinner.New());
        session.Window.SetRoot(row);
        session.PumpFrame();
        session.PumpFrame(TimeSpan.FromMilliseconds(500));

        row.ReplaceChildren(TextElement.New("Done"));
        session.PumpFrame(TimeSpan.FromSeconds(3));

        Assert.Empty(bridge.Announcements);
    }

    [Fact]
    public void ADialogsQuestion_IsItsDescription()
    {
        using var session = HeadlessSession.Create(600, 400);
        session.Window.SetRoot(Box.New());
        session.PumpFrame();

        _ = Dialog.Confirm(session.Window.Window, "Delete branch", "This cannot be undone.");

        var dialog = Nodes(session).Single(n => n.Role == AccessibilityRole.Dialog);
        Assert.Equal(("Delete branch", "This cannot be undone."), (dialog.Name, dialog.Description));
    }

    [Fact]
    public void AToolbarButton_HasTheLettersItShowsInItsName_AndItsKeysInItsDescription()
    {
        var toolbar = new RichTextToolbar(new Ref<RichTextEditorElement>(), () => { }).Build();
        var buttons = toolbar.Children.OfType<ButtonElement>().ToList();
        ButtonElement Of(RichTextCommand command) =>
            buttons.Single(b => b.AutomationId == "richtext-" + command.ToString().ToLowerInvariant());

        Assert.Equal("Heading 1 (H1)", Of(RichTextCommand.Heading1).AccessibleName);
        Assert.Equal("Ctrl+Alt+1", Of(RichTextCommand.Heading1).AccessibleDescription);
        // Any that shows letters: its name has them.
        Assert.All(buttons.Where(b => b.Label.Length > 0 && b.Label.All(char.IsLetterOrDigit)),
            b => Assert.Contains(b.Label, b.AccessibleName!, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Artwork shows no letters, so the name needs none.</summary>
    [Fact]
    public void AToolbarButton_WithAnIcon_KeepsItsPlainName()
    {
        var toolbar = new RichTextToolbar(new Ref<RichTextEditorElement>(), () => { }) { Icon = _ => Box.New().Width(16).Height(16) }.Build();
        Assert.Contains(toolbar.Children.OfType<ButtonElement>(), b => b.AccessibleName == "Heading 1");
    }
}
