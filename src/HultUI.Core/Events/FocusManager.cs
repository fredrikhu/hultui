using HultUI.Core.Elements;
using HultUI.Core.Primitives;

namespace HultUI.Core.Events;

public sealed class FocusManager
{
    public Element? FocusedElement { get; private set; }

    /// <summary>Whether keyboard cues show: true while Alt is held. Labels that use mnemonics
    /// underline theirs then. UI thread; the window sets it.</summary>
    internal bool MnemonicCues { get; set; }

    /// <summary>The window's <c>ArrowKeysMoveFocus</c>, for the controls that leave the arrows they
    /// would not use on a D-pad (a slider's Up and Down, a closed dropdown's Down) to the focus.
    /// docs/design/DPAD-FOCUS.md §4. UI thread; the window sets it.</summary>
    internal bool ArrowKeysMoveFocus { get; set; }

    /// <summary>Whether the last frame drew a label that marks a mnemonic, underlined or not:
    /// only then does a change of <see cref="MnemonicCues"/> need a frame. The window clears it as
    /// each frame starts, and such a label sets it as it draws (<see cref="Mnemonics.ShowsCue"/>).
    /// UI thread.</summary>
    internal bool MnemonicsDrawn { get; set; }

    /// <summary>
    /// Called after focus changes. The Window subscribes to provide
    /// platform services (e.g. clipboard) to the newly focused element.
    /// </summary>
    public Action<Element?>? FocusChanged { get; set; }

    /// <summary>Raised after <see cref="FocusChanged"/>, for what lies over the window's content and has to
    /// leave the focus in sight (a toast). UI thread; whoever listens stops as it is unmounted.</summary>
    internal event Action? FocusMoved;

    /// <summary>The focus is being cleared as its element leaves the tree, and not moved by the user or the
    /// app: for a listener of <see cref="FocusMoved"/>.</summary>
    internal bool IsLosingElement { get; private set; }

    /// <summary>The element with the focus leaves the tree.</summary>
    internal void LoseElement()
    {
        IsLosingElement = true;
        try { ClearFocus(); }
        finally { IsLosingElement = false; }
    }

    /// <summary>Called when what the element with the keys asks of the platform's text input may
    /// have changed without a focus move (<see cref="Element.AcceptsTextInput"/>, a field's kind).
    /// The Window subscribes and arms or disarms text input.</summary>
    internal Action? TextInputChanged { get; set; }

    internal void NotifyTextInputChanged() => TextInputChanged?.Invoke();

    /// <summary>Called when an element was enabled or disabled (<see cref="Element.IsEffectivelyEnabled"/>).
    /// The Window subscribes and, before its next input or frame, ends what was going on in one that
    /// no longer takes input.</summary>
    internal Action? EnabledChanged { get; set; }

    internal void NotifyEnabledChanged() => EnabledChanged?.Invoke();

    /// <summary>
    /// Where Tab goes on from while nothing has the focus, or inside what has it: the last press
    /// (<see cref="Pressed"/>), or the place of a focused element that left the tree
    /// (<see cref="Element.RemoveChild"/>). Null once Tab has moved the focus: it goes on from there. A focus
    /// that code moves leaves it, so a menu bar or a dialog that had the focus for a while and gives back
    /// none leaves Tab where the user pressed. In a tree the window shows: an element that leaves takes the
    /// place to where it was. docs/FOCUS.md, "Where Tab goes on from". UI thread.
    /// </summary>
    internal TabPlace? TabFrom { get; set; }

    /// <summary>A press at <paramref name="at"/> hit <paramref name="element"/>, and has moved the focus if it
    /// moves it: Tab goes on from there when nothing took the focus, or something round the element did.</summary>
    internal void Pressed(Element element, Point at) =>
        TabFrom = FocusedElement is not { } focused || FocusTraversal.Encloses(focused, element)
            ? FocusTraversal.PlaceOf(element, at) : null;

    /// <param name="element">The element to focus; null clears focus.</param>
    /// <param name="reason">Why, carried on the <see cref="FocusEvent"/> the element gets.</param>
    public void SetFocus(Element? element, FocusReason reason = FocusReason.Programmatic)
    {
        if (ReferenceEquals(FocusedElement, element))
        {
            // Tab came round to the only stop there is: at its first link again, or its last.
            if (reason is FocusReason.Next or FocusReason.Previous)
            {
                TabFrom = null;
                LinkNodes.Of(element)?.Arrive(reason);
            }
            return;
        }

        var previous = FocusedElement;
        FocusedElement = element;
        if (reason is FocusReason.Next or FocusReason.Previous) TabFrom = null;

        if (previous is not null)
        {
            previous.SetInteractionFocused(false);
            EventDispatcher.DispatchDirect(new BlurEvent(), previous);
        }

        if (element is not null)
        {
            element.SetInteractionFocused(true);
            LinkNodes.Of(element)?.Arrive(reason);   // before anyone hears of it: they see the link it is on
            EventDispatcher.DispatchDirect(new FocusEvent { Reason = reason, Previous = previous }, element);
        }

        FocusChanged?.Invoke(element);
        FocusMoved?.Invoke();
    }

    public void ClearFocus() => SetFocus(null);

    /// <summary>
    /// Move focus to the next focusable element in document order (Tab), or, in a text with links
    /// (<see cref="TextElement.Links"/>), to its next link. With nothing focused it goes on from the last
    /// press, as a browser does. Returns false
    /// when focus did not move: there was nothing focusable, or the end was reached and
    /// <paramref name="wrap"/> is false.
    /// </summary>
    /// <param name="wrap">
    /// Whether the end returns to the first element. True for a window, where Tab has
    /// nowhere else to go. False for a tree embedded in a host that has its own tab
    /// order after this one — a false return is the host's cue to move on.
    /// </param>
    public bool MoveFocusNext(Element root, bool wrap = true) => MoveFocus(root, forward: true, wrap);

    /// <summary>
    /// Move focus to the previous focusable element in document order (Shift+Tab), or to the link before
    /// in a text with links.
    /// </summary>
    /// <inheritdoc cref="MoveFocusNext"/>
    public bool MoveFocusPrevious(Element root, bool wrap = true) => MoveFocus(root, forward: false, wrap);

    private bool MoveFocus(Element root, bool forward, bool wrap)
    {
        var current = FocusedElement;
        Element? next = null;
        if (TabFrom is { } from && (ReferenceEquals(root, from.At) || FocusTraversal.Encloses(root, from.At))
            && (current is null || GoesOnInside(current, from.At)))
        {
            if (from.Link >= 0 && from.At.IsFocusable && LinkNodes.Of(from.At) is { } links)
            {
                if (links.GoFrom(from.Link, forward))
                {
                    // Not as Tab arrives, at the first link or the last.
                    SetFocus(from.At);
                    TabFrom = null;
                    return true;
                }
                next = forward ? FocusTraversal.FindNext(root, from.At, wrap) : FocusTraversal.FindPrevious(root, from.At, wrap);
            }
            else next = FocusTraversal.FindFrom(root, from, forward, wrap);
            if (next is null) return false;
            // Back from the first control of a pane to the pane, which has the focus: on from it.
            if (ReferenceEquals(next, current)) next = null;
        }
        if (next is null)
        {
            if (LinkNodes.MoveWithin(root, current, forward)) return true;
            next = forward ? FocusTraversal.FindNext(root, current, wrap) : FocusTraversal.FindPrevious(root, current, wrap);
            if (next is null) return false;
        }
        SetFocus(next, forward ? FocusReason.Next : FocusReason.Previous);
        return true;

        // A press inside what has the focus decides among the stops in it, a pane's or a dialog's. A button
        // has none: Tab goes on from the button, by its TabIndex, and not from its label.
        static bool GoesOnInside(Element focused, Element at) =>
            FocusTraversal.Encloses(focused, at) && (focused.TabIndex < 0 || FocusTraversal.HoldsStop(focused));
    }
}
