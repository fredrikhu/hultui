using HultUI.Core.Primitives;
using G = global::Godot;
using Role = Godot.AccessibilityServer.AccessibilityRole;

namespace HultUI.Godot.Accessibility;

/// <summary>What a reader may ask of an element.</summary>
[Flags]
internal enum GodotActions
{
    None = 0,
    Click = 1 << 0,
    Focus = 1 << 1,
    Expand = 1 << 2,
    Collapse = 1 << 3,
    Increment = 1 << 4,
    Decrement = 1 << 5,
    /// <summary>A number, or a field's whole text.</summary>
    SetValue = 1 << 6,
    SelectText = 1 << 7,
    ScrollIntoView = 1 << 8,
}

[Flags]
internal enum GodotStates
{
    None = 0,
    Disabled = 1 << 0,
    ReadOnly = 1 << 1,
    Required = 1 << 2,
    Modal = 1 << 3,
    Multiselectable = 1 << 4,
    /// <summary>A reader is not told of what is scrolled out of it, but for the next one each way.</summary>
    ClipsChildren = 1 << 5,
    /// <summary>It opens a list.</summary>
    OpensList = 1 << 6,
    OpensMenu = 1 << 7,
}

internal readonly record struct GodotRange(double Value, double Minimum, double Maximum, double Step, double Jump);

/// <summary>All that one of Godot's accessibility elements says of itself, but its children and its text: what
/// <see cref="GodotNodeMapper"/> makes of a node of HultUI's. Two that are equal are told once.</summary>
internal sealed record GodotNode
{
    public required Role Role { get; init; }
    public string Name { get; init; } = "";
    public string Value { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>What it is, in words, where Godot has no role for it.</summary>
    public string RoleWords { get; init; } = "";
    public string Language { get; init; } = "";
    public string Shortcut { get; init; } = "";
    public GodotStates States { get; init; }
    public bool? Checked { get; init; }
    public bool? Selected { get; init; }
    public bool? Expanded { get; init; }
    public GodotRange? Range { get; init; }
    /// <summary>How many there are in the set it holds; -1 for none.</summary>
    public int SetSize { get; init; } = -1;
    /// <summary>Its place in its set, from 0; -1 for none.</summary>
    public int SetIndex { get; init; } = -1;
    /// <summary>In the content of the scroll view it is in, and of its own if it is one.</summary>
    public Rect Bounds { get; init; }
    /// <summary>How far its content is scrolled. It moves its own box too, which <see cref="Bounds"/> makes up for.</summary>
    public Point Scroll { get; init; }
    public GodotActions Actions { get; init; }
    /// <summary>Whether it is read as it appears.</summary>
    public G.AccessibilityServer.AccessibilityLiveMode Live { get; init; }
}
