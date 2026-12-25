// The AT-SPI bridge is Linux's, but with its signals recorded instead of sent it runs anywhere: nothing
// here reaches a bus.
#pragma warning disable CA1416
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Platform.Accessibility.Linux;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// What Orca needs to say what changes in the focused control, each heard in Orca 50.3 (plan 25, step 3.6).
/// At every key it looks for the active window among each application's children, and with none it forgets
/// what has the focus: the controls were the application's children, and a check box, a slider, a number
/// field and a radio button changed without a word. It reads a radio button by its checked state, a combo box
/// by its <c>valuetext</c>, and a field by its text.
/// </summary>
public class A11yAtSpiWindowTests
{
    private sealed class Signals : IAtSpiSignals
    {
        public readonly List<string> Lines = [];
        private static string Short(string path) => path[(path.LastIndexOf('/') + 1)..];
        public void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd) => Lines.Add($"children-changed:{(isAdd ? "add" : "remove")} {Short(parentPath)} {Short(childPath)}");
        public void EmitPropertyChange(string path, string atSpiProperty, string newValue) => Lines.Add($"property-change:{atSpiProperty} {Short(path)} {newValue}");
        public void EmitValueChanged(string path, double value) => Lines.Add($"property-change:accessible-value {Short(path)}");
        public void EmitRoleChange(string path, uint role) => Lines.Add($"property-change:accessible-role {Short(path)}");
        public void EmitAttributeChange(string path, string attribute, string value) => Lines.Add($"attributes-changed:{attribute} {Short(path)} {value}");
        public void EmitStateChanged(string path, string state, bool active) => Lines.Add($"state-changed:{state} {Short(path)} {(active ? 1 : 0)}");
        public void EmitTextChanged(string path, bool insert, int offset, string text) => Lines.Add($"text-changed:{(insert ? "insert" : "delete")} {Short(path)} {offset} {text}");
        public void EmitTextCaretMoved(string path, int offset) => Lines.Add($"text-caret-moved {Short(path)}");
        public void EmitTextSelectionChanged(string path) => Lines.Add($"text-selection-changed {Short(path)}");
        public void EmitAnnouncement(string path, string text, int politeness) => Lines.Add($"announcement {Short(path)} {text}");
        public void EmitWindowEvent(string member, string path, string title) => Lines.Add($"window:{member} {Short(path)} {title}");
        public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) => Lines.Add($"cache-add {Short(node.Path)}");
        public void EmitCacheRemove(string path) => Lines.Add($"cache-remove {Short(path)}");
    }

    private sealed class Rig : IDisposable
    {
        public HeadlessSession Session { get; } = HeadlessSession.Create(600, 500);
        public readonly Signals Signals = new();
        public readonly IAtSpiTree Tree;

        public Rig(Element root, bool activate = true)
        {
            var bridge = new LinuxAccessibilityBridge(Signals, Session.Window.InstallActionRouter());
            Tree = bridge;
            Session.Window.Window.Title = "Letters";
            if (activate) Session.Window.Activate();
            Session.PumpFrame();   // the window is active before there is a tree
            Session.Window.InstallAccessibilityBridge(bridge);
            Session.Window.SetRoot(root);
            Session.PumpFrames(3);
        }

        public AtSpiAccessible Window => Tree.Find(AtSpiConstants.WindowPath)!;
        public AtSpiAccessible Object(Element element) => Tree.Find(AtSpiAccessible.PathFor(element.Id))!;

        /// <summary>The signals a frame after <paramref name="act"/> sends of <paramref name="element"/>.</summary>
        public List<string> Told(Element element, Action act)
        {
            Signals.Lines.Clear();
            act();
            Session.PumpFrames(2);
            return Signals.Lines.Where(l => l.Contains($" {element.Id.Value}", StringComparison.Ordinal)).ToList();
        }

        public void Dispose() => Session.Dispose();
    }

    private static bool Has(AtSpiAccessible acc, int state) => (AtSpiMarshal.StateBits(acc) >> state & 1) != 0;

    [Fact]
    public void TheApplication_HasTheWindow_AndTheWindowTheControls()
    {
        var button = Button.New("Send");
        using var rig = new Rig(Flex.Column().Children(button, TextB.New("Text")));

        var app = rig.Tree.Root!;
        Assert.Equal((AtSpiConstants.RoleApplication, AtSpiConstants.RootPath), (app.Role, app.Path));
        Assert.Equal([AtSpiConstants.WindowPath], app.ChildPaths);
        Assert.False(Has(app, AtSpiConstants.StateActive));

        var window = rig.Window;
        Assert.Equal((AtSpiConstants.RoleFrame, "Letters", app.Path, 0), (window.Role, window.Name, window.ParentPath, window.IndexInParent));
        Assert.True(Has(window, AtSpiConstants.StateActive));
        Assert.True(Has(window, AtSpiConstants.StateShowing));
        Assert.Equal([AtSpiConstants.AccessibleInterface, AtSpiConstants.ComponentInterface], window.Interfaces);
        Assert.Equal(AtSpiConstants.WindowPath, rig.Object(button).ParentPath);
        Assert.Contains(AtSpiAccessible.PathFor(button.Id), window.ChildPaths);
    }

    [Fact]
    public void AWindowThatWasActiveBeforeItsTree_IsToldAsItIsBuilt()
    {
        using var rig = new Rig(Flex.Column().Children(TextB.New("Text")));
        Assert.Equal(["state-changed:active window 1", "window:Activate window Letters"],
            rig.Signals.Lines.Where(l => l.Contains("ctiv", StringComparison.Ordinal)));
        Assert.Equal("children-changed:add root window", rig.Signals.Lines[0]);
    }

    [Fact]
    public void AWindowTellsItsActivations_AndItsTitle()
    {
        var button = Button.New("Send");
        using var rig = new Rig(Flex.Column().Children(button), activate: false);
        Assert.False(Has(rig.Window, AtSpiConstants.StateActive));
        button.Focus();
        rig.Session.PumpFrames(2);

        rig.Signals.Lines.Clear();
        rig.Session.Window.Activate();
        rig.Session.PumpFrames(2);
        // The focus after the window: Orca moves to the window as it hears of it, and then to the control.
        Assert.Equal(["state-changed:active window 1", "window:Activate window Letters", $"state-changed:focused {button.Id.Value} 1"], rig.Signals.Lines);
        Assert.True(Has(rig.Window, AtSpiConstants.StateActive));

        rig.Signals.Lines.Clear();
        rig.Session.Window.Deactivate();
        rig.Session.PumpFrames(2);
        Assert.Equal(["state-changed:active window 0", "window:Deactivate window Letters"], rig.Signals.Lines);
        Assert.False(Has(rig.Window, AtSpiConstants.StateActive));

        rig.Signals.Lines.Clear();
        rig.Session.Window.Window.Title = "Letters – Draft";
        rig.Session.Window.Window.Title = "Letters – Draft";
        Assert.Equal(["property-change:accessible-name window Letters – Draft"], rig.Signals.Lines);
        Assert.Equal("Letters – Draft", rig.Window.Name);
    }

    [Fact]
    public void AnotherRoot_IsTheSameWindow()
    {
        using var rig = new Rig(Flex.Column().Children(TextB.New("One")));
        var next = Flex.Column().Children(TextB.New("Two"));
        rig.Session.Window.SetRoot(next);
        rig.Session.PumpFrames(2);

        Assert.Equal([AtSpiConstants.WindowPath], rig.Tree.Root!.ChildPaths);
        Assert.Equal((next.Id, "Letters"), (rig.Window.ElementId, rig.Window.Name));
        Assert.True(Has(rig.Window, AtSpiConstants.StateActive));
    }

    [Fact]
    public void ARadioButtonTheUserChose_IsToldChecked()
    {
        var on = RadioButton.New("g", false, "On");
        using var rig = new Rig(Flex.Column().Children(RadioButton.New("g", true, "Off"), on));
        Assert.False(Has(rig.Object(on), AtSpiConstants.StateChecked));
        Assert.Equal([$"state-changed:checked {on.Id.Value} 1"], rig.Told(on, () => on.IsChecked = true));
        Assert.True(Has(rig.Object(on), AtSpiConstants.StateChecked));
    }

    /// <summary>A time field offers no text of its own: Orca said "entry" and not the time, and nothing as
    /// the arrows stepped it.</summary>
    [Fact]
    public void ATimeFieldsTime_IsItsText_AndAStepIsToldWhole()
    {
        var time = TimePicker.New(new TimeOnly(9, 30));
        time.Culture = System.Globalization.CultureInfo.InvariantCulture;
        using var rig = new Rig(Flex.Column().Children(time.AccessibleName("At")));
        Assert.Contains(AtSpiConstants.TextInterface, rig.Object(time).Interfaces);
        Assert.Equal("09:30", rig.Object(time).CurrentText?.Text);

        time.Focus();
        rig.Session.PumpFrame();
        Assert.Equal([$"text-changed:delete {time.Id.Value} 0 09:30", $"text-changed:insert {time.Id.Value} 0 10:30"],
            rig.Told(time, () => rig.Session.Window.PressKey(KeyCode.Up)));
        Assert.Equal("10:30", rig.Object(time).CurrentText?.Text);
    }

    [Fact]
    public void ADropdownsChoice_IsItsValueText()
    {
        var size = Dropdown.New(["Small", "Large"], 0).AccessibleName("Size");
        using var rig = new Rig(Flex.Column().Children(size));
        Assert.Equal("Small", AtSpiAccessible.ValueTextOf(rig.Object(size).Node!));
        Assert.Contains($"attributes-changed:valuetext {size.Id.Value} Large", rig.Told(size, () => size.SelectedIndex = 1));
        Assert.Equal("Large", AtSpiAccessible.ValueTextOf(rig.Object(size).Node!));
        Assert.Equal("Large", rig.Object(size).CurrentText?.Text);
    }
}
