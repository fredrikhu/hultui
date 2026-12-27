using HultUI.Core.Accessibility;
using HultUI.Godot.Accessibility;
using G = global::Godot;

namespace HultUI.Godot;

// What a screen reader is told of the tree.
public partial class HultUIControl
{
    private GodotAccessibilityBridge? _readers;

    /// <summary>A screen reader did something in this frame. If that gives an element of HultUI's the focus, Godot's comes
    /// along, from whichever control has it.</summary>
    private bool _readerActed;

    /// <summary>The element a screen reader is on while the control has Godot's focus: the focused one of HultUI's.</summary>
    public override G.Rid _GetFocusedAccessibilityElement() =>
        _readers is { Focus: { IsValid: true } focus } ? focus : GetAccessibilityElement();

    private protected bool IsRead => _readers is { IsActive: true };

    /// <summary>For the factory of HultUI's bridges.</summary>
    internal IAccessibilityBridge ShowToReaders(Window window)
    {
        var router = new AccessibilityActionRouter(window);
        window.SetActionRouter(router);
        // Godot asks a node that enters the scene. This one may have been in it a while, showing another window.
        _events.QueueAccessibilityUpdate();
        return _readers = new GodotAccessibilityBridge(new GodotElements(_events, () => _readerActed = true), router, window.ForgetAccessibilityTree);
    }

    /// <summary>Godot asks what there is to tell. It does while a reader runs, and never otherwise.</summary>
    internal void TellReaders() => _readers?.Update();

    internal void ForgetReaders() => _readers?.Stop();
}
