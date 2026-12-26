using Godot;
using HultUI.Core.Localization;
using HultUI.Godot;

/// <summary>The page of ../Walk in a Godot game, for the reader VM and Orca (docs/plans/24-reader-vm.md). With <c>-- native</c> it
/// shows a few controls of Godot's own instead, to tell what a reader makes of Godot from what it makes of HultUI.</summary>
public partial class Main : Node
{
    public override void _Ready()
    {
        if (OS.GetCmdlineUserArgs().Contains("native"))
        {
            AddChild(Native());
            return;
        }
        Strings.Language = "en";
        var ui = new HultUIControl { Name = "Ui", RootFactory = () => new Walk().Mount() };
        ui.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(ui);
        ui.GrabFocus(); // Godot does nothing with Tab before a control has the focus
    }

    private static VBoxContainer Native()
    {
        var column = new VBoxContainer { Position = new Vector2(16, 16), CustomMinimumSize = new Vector2(400, 0) };
        var size = new OptionButton { AccessibilityName = "Size" };
        foreach (string name in (string[])["Small", "Medium", "Large"]) size.AddItem(name);
        size.Select(1);
        var copy = new Button { Text = "Copy" };
        Control[] controls =
        [
            copy, new CheckBox { Text = "Remember me" }, new LineEdit { Text = "12", AccessibilityName = "Quantity" }, size,
            new HSlider { Value = 30, AccessibilityName = "Volume" },
        ];
        foreach (var control in controls) column.AddChild(control);
        copy.Ready += copy.GrabFocus;
        return column;
    }
}
