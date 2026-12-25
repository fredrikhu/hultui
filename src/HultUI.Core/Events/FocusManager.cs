using HultUI.Core.Elements;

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

    /// <param name="element">The element to focus; null clears focus.</param>
    /// <param name="reason">Why, carried on the <see cref="FocusEvent"/> the element gets.</param>
    public void SetFocus(Element? element, FocusReason reason = FocusReason.Programmatic)
    {
        if (ReferenceEquals(FocusedElement, element))
        {
            // Tab came round to the only stop there is: at its first link again, or its last.
            if (reason is FocusReason.Next or FocusReason.Previous) LinkNodes.Of(element)?.Arrive(reason);
            return;
        }

        var previous = FocusedElement;
        FocusedElement = element;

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
    /// (<see cref="TextElement.Links"/>), to its next link. Returns false
    /// when focus did not move: there was nothing focusable, or the end was reached and
    /// <paramref name="wrap"/> is false.
    /// </summary>
    /// <param name="wrap">
    /// Whether the end returns to the first element. True for a window, where Tab has
    /// nowhere else to go. False for a tree embedded in a host that has its own tab
    /// order after this one — a false return is the host's cue to move on.
    /// </param>
    public bool MoveFocusNext(Element root, bool wrap = true)
    {
        if (LinkNodes.MoveWithin(root, FocusedElement, forward: true)) return true;
        var next = FocusTraversal.FindNext(root, FocusedElement, wrap);
        if (next is null) return false;
        SetFocus(next, FocusReason.Next);
        return true;
    }

    /// <summary>
    /// Move focus to the previous focusable element in document order (Shift+Tab), or to the link before
    /// in a text with links.
    /// </summary>
    /// <inheritdoc cref="MoveFocusNext"/>
    public bool MoveFocusPrevious(Element root, bool wrap = true)
    {
        if (LinkNodes.MoveWithin(root, FocusedElement, forward: false)) return true;
        var prev = FocusTraversal.FindPrevious(root, FocusedElement, wrap);
        if (prev is null) return false;
        SetFocus(prev, FocusReason.Previous);
        return true;
    }
}
