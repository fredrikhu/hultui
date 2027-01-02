using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;

namespace HultUIApp._1;

/// <summary>What the window shows. Build runs again when a [Reactive] property it read changes.</summary>
public partial class MainView : Component
{
    [Reactive] public partial int Clicks { get; set; }

    public override Element Build() =>
        Flex.Column(gap: 16).Padding(24).AlignItems(AlignItems.FlexStart).Children(
            Text.New("HultUIApp.1").FontSize(24f).FontWeight(FontWeight.Bold),
            Text.New(Clicks == 1 ? "Clicked once" : $"Clicked {Clicks} times"),
            Button.New("Click me").OnClick(_ => Clicks++));
}
