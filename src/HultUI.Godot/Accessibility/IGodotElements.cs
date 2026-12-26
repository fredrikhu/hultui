using HultUI.Core.Primitives;
using G = global::Godot;
using Role = Godot.AccessibilityServer.AccessibilityRole;

namespace HultUI.Godot.Accessibility;

/// <summary>A line of a text, as the reader has it. <paramref name="Breaks"/>: whether a new line follows it in the text; not at
/// the end of the text, nor where it wraps. <paramref name="Box"/>: where it is drawn, in the content of its field.</summary>
internal readonly record struct GodotTextLine(string Text, bool Breaks, Rect Box);

/// <summary>What a reader asked with, besides the action: one of these, or nothing. <paramref name="Selection"/>: the lines it
/// starts and ends in, and the characters there, by Unicode's count.</summary>
internal readonly record struct GodotRequest(string? Text = null, double? Number = null, (G.Rid Line, int At, G.Rid ToLine, int To)? Selection = null);

/// <summary>Godot's accessibility elements for one control: <see cref="GodotElements"/>, and a stand-in in tests.</summary>
/// <remarks>
/// <para>Godot hands them to AccessKit, which ends the game on an update that does not hold together: an element that is
/// told and is nobody's child, a child that was never told, the same child twice, a focus on an element it does not have.
/// The stand-in checks all of it.</para>
/// <para>Godot frees no element while it asks for an update, and takes what an element says only then. One told again is
/// told whole.</para>
/// </remarks>
internal interface IGodotElements
{
    /// <summary>Whether anybody may be reading. Godot asks for no updates otherwise.</summary>
    bool IsListening { get; }

    /// <summary>Whether AccessKit hands the tree on through AT-SPI, for Orca: that has less to say than UI Automation, and
    /// AccessKit fills it in another way (<see cref="GodotNodeMapper"/>).</summary>
    bool ThroughAtSpi { get; }

    /// <summary>Asks for <see cref="GodotAccessibilityBridge.Update"/>. Not during one.</summary>
    void QueueUpdate();

    /// <summary>A reader acts on an element: if that gives it the focus, the control takes Godot's.</summary>
    void FollowFocus();

    G.Rid Create(Role role);

    /// <summary>Not during an update.</summary>
    void Free(G.Rid element);

    // ──── during an update ────

    /// <summary>Puts all there is under the control's own element. <paramref name="scale"/> is how many of the control's units
    /// one of HultUI's is.</summary>
    void TellTop(G.Rid top, float scale, List<G.Rid> children, bool changed);

    /// <summary>What an element says, and its <paramref name="children"/> in order. The lines of its text are none of them.</summary>
    void Tell(G.Rid element, GodotNode node, List<G.Rid> children, Action<GodotActions, GodotRequest> asked);

    /// <summary>A new line in a field, before the one that is number <paramref name="at"/> now.</summary>
    /// <returns>Its element, and how wide Godot takes its text to be: for <see cref="MoveLine"/>.</returns>
    (G.Rid Element, float Width) AddLine(G.Rid field, int at, GodotTextLine line);

    void MoveLine(G.Rid element, float width, GodotTextLine line);

    /// <summary>The selection in a field that is told in this update. The caret is at its end.</summary>
    void Select(G.Rid field, G.Rid line, int at, G.Rid toLine, int to);
}
