using HultUI.Core.Builders;
using HultUI.Core.Elements;

namespace HultUI.Godot.EngineTests;

/// <summary>On a MeshInstance3D in DoorPanel.tscn, as a game has its panels.</summary>
public partial class DoorPanel : HultUIPanel3D
{
    public int Clicks { get; private set; }
    public ButtonElement Open { get; private set; } = null!;

    public DoorPanel()
    {
        LayoutSize = new global::Godot.Vector2(400, 300);
        RootFactory = () => Flex.Column().Padding(100).AlignItems(Core.Layout.AlignItems.FlexStart)
            .Children(Open = Button.New("Open").Width(200).Height(100).OnClick(_ => Clicks++));
    }

    // Neither calls the base's: nothing of the panel hangs on them.
    public override void _Ready() { }
    public override void _Process(double delta) { }
}
