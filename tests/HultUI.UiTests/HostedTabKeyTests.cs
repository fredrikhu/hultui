using System.Windows.Forms;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.WinForms;
using Xunit;

namespace HultUI.UiTests;

/// <summary>
/// Tab in a <see cref="HultUIControl"/>, from where WinForms hands it over: the focused element has it first, then
/// the tree, then the form.
/// </summary>
/// <remarks>
/// The form is never shown, so this takes neither the foreground nor the focus, and the control is told that it has
/// it. <see cref="WinFormsHostSampleTests"/> covers the way from the message to here, on a desktop nobody is using.
/// </remarks>
[Collection("ui")] // one Application per process
public sealed class HostedTabKeyTests
{
    private sealed class FocusedControl : HultUIControl
    {
        public override bool Focused => true;
        public bool Press(Keys key) => ProcessDialogKey(key);
    }

    [UiFact]
    public void Tab_IsTheFocusedElements_ThenTheTrees_ThenTheForms()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { Run(); }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("see the inner exception", failure);
    }

    private static void Run()
    {
        using var guard = ForegroundGuard.Begin();
        int heard = 0;
        var first = TextInput.New().OnKeyDown(e => heard += e.Key == KeyCode.Tab ? 1 : 0);
        var code = TextArea.New("a\nb").TabIndents();
        var last = TextInput.New();
        var control = new FocusedControl { Width = 400, Height = 300, RootFactory = () => Flex.Column(gap: 8).Children(first, code, last) };
        using var form = new Form { Width = 440, Height = 360, ShowInTaskbar = false };
        try
        {
            form.Controls.Add(control);
            _ = form.Handle;
            _ = control.Handle;   // mounts the tree
            var window = control.Window ?? throw new InvalidOperationException("the control did not mount");

            Assert.True(window.FocusEdge(first: true));
            Assert.Same(first, window.FocusedElement);
            Assert.True(control.Press(Keys.Tab));
            Assert.Equal(1, heard);
            Assert.Same(code, window.FocusedElement);

            code.CursorPosition = 0;
            Assert.True(control.Press(Keys.Tab));
            Assert.Equal("    a\nb", code.Text);
            Assert.True(control.Press(Keys.Tab | Keys.Shift));
            Assert.Equal("a\nb", code.Text);
            Assert.Same(code, window.FocusedElement);

            // Not the tree's, and not an indent.
            control.Press(Keys.Tab | Keys.Control);
            Assert.Equal("a\nb", code.Text);
            Assert.Same(code, window.FocusedElement);

            window.SendInput(new InputEvent.KeyInput(KeyCode.Escape, KeyModifiers.None, IsDown: true, IsRepeat: false));
            Assert.True(control.Press(Keys.Tab));
            Assert.Same(last, window.FocusedElement);

            // Nothing further: the form's, with no focus left behind.
            Assert.False(control.Press(Keys.Tab));
            Assert.Null(window.FocusedElement);
        }
        finally
        {
            control.Dispose();
            HultUIApplicationHost.Application?.Dispose();   // the next test's application needs the process to itself
        }
    }
}
