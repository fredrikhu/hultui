using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;

namespace HultUI;

// The platform's text input, an input method or a soft keyboard (docs/design/SOFT-KEYBOARD.md): which element
// it is started for, and when it stops. What it is told of the field's text is in Window.TextInputSync.cs.
public sealed partial class Window
{
    /// <summary>True from the first non-empty composition until it is committed or cancelled,
    /// text input is stopped, the keys leave a framework typing element (which ends its own
    /// composition), or the window becomes active again. Each key down says it too
    /// (<see cref="KeyDownEvent.IsComposing"/>).</summary>
    public bool IsComposing => _composing;

    /// <summary>
    /// What a framework typing element asks of the platform's text input for itself, read before
    /// any <see cref="Element.AcceptsTextInput"/>: a text box its kind (a masked one a password),
    /// a text area and the rich text editor several lines, a control that
    /// <see cref="Element.WantsTextInput"/> its <see cref="Element.WantedInputKind"/>. Null for
    /// anything else.
    /// </summary>
    private static (TextInputKind Kind, bool Multiline)? OwnTextInput(Element? element) => element switch
    {
        TextInputElement textInput => (textInput.RequestedInputKind, false),
        TextAreaElement or ITextServicesClient => (TextInputKind.Text, true),
        { WantsTextInput: true } => (element.WantedInputKind, false),
        _ => null,
    };

    /// <summary>
    /// Arms the platform's text input, and so a phone's keyboard, for the element the keys go to
    /// (<see cref="KeyTarget"/>): what a framework typing element asks for itself
    /// (<see cref="OwnTextInput"/>), else its own <see cref="Element.AcceptsTextInput"/>, else
    /// the nearest ancestor's. Run as the focus moves, as a request or a field's kind changes, as
    /// a modal overlay opens or closes and as the root is replaced. A request other than what is
    /// armed starts input at once; no request stops it at the end of the pass
    /// (<see cref="ApplyPendingTextInputStop"/>), so a move away and back within one pass makes
    /// no call.
    /// <para><paramref name="again"/> starts input even when it is what is armed: a field that
    /// already has the focus, pressed or clicked from an assistive tool. Android's Back puts the
    /// keyboard away with the field still focused, and with no focus move nothing asked for it
    /// again (a Galaxy S25: a tap or TalkBack's double tap on the field just left brought no
    /// keyboard; another field and back did).</para>
    /// <para>Once the keyboard went away with input armed, input is stopped before it is started
    /// again. From Android 16 Back goes to the keyboard's own back callback, past the app, so SDL is
    /// never told the keyboard is gone (its onKeyPreIme sees no Back): it keeps input on, and a start
    /// for a field of the same kind showed nothing (Android 17 on the S25; the emulator's 15 tells
    /// SDL).</para>
    /// <para>On a D-pad (<see cref="ArrowKeysMoveFocus"/>) input is armed only for the key target
    /// that a press or OK opened (<see cref="_textInputOpenFor"/>): a field the arrows reach waits
    /// for OK (<see cref="OpensKeyboardOnEnter"/>), as an Android TV's fields do. Asked at once, the
    /// TV's keyboard came up over the page and took the D-pad.</para>
    /// </summary>
    private void ResolveTextInput(bool again = false)
    {
        var target = KeyTarget();
        bool moved = !ReferenceEquals(target, _textInputTarget);
        // Leaving a framework typing element ends its composition. The text boxes and the editor
        // cancel theirs on blur, which may never come back as an event; the terminal and the web
        // view do not cancel, so the window does.
        if (_composing && moved && OwnTextInput(_textInputTarget) is not null)
        {
            if (_textInputTarget is not (TextInputElement or TextAreaElement or ITextServicesClient))
                TextInputHost.ClearComposition();
            _composing = false;
        }
        _textInputTarget = target;
        // A password manager follows the focus through the fields (Window.Autofill.cs).
        if (moved) AutofillFocusMoved(target);

        // A framework typing element's own kind wins: a password field is never armed as text. A
        // read-only text area or editor copies, and takes no typing: no input, so no keyboard (a
        // phone showed its keyboard for the Fluent sample's read-only Markdown box, a Galaxy S25).
        var wanted = OwnTextInput(target);
        bool readOnly = wanted is not null && !target!.TakesTypedText;
        // Nor does a disabled element, while one above it that asks still hears what is typed.
        var from = target?.NearestEnabled;
        if (readOnly || !ReferenceEquals(from, target)) wanted = null;
        Element? owner = null;
        for (var e = from; !readOnly && wanted is null && e is not null; e = e.Parent)
        {
            if (e.AcceptsTextInput is { } asked)
            {
                wanted = (asked, false);
                owner = e;
            }
        }
        if (_arrowKeysMoveFocus && !ReferenceEquals(target, _textInputOpenFor))
        {
            wanted = null;
            owner = null;
        }
        // Null whenever a framework typing element is the target: it places the candidate window
        // at its own caret.
        _textInputOwner = owner;

        if (wanted is not { } request)
        {
            _keyboardPutAway = false;
            if (_armedTextInput is not null) _textInputStopPending = true;
            return;
        }
        _textInputStopPending = false;
        // Only a press or a move of the keys brings a put-away keyboard back: an overlay closing,
        // a new root or a request changed elsewhere does not.
        if (_keyboardPutAway && (again || moved))
        {
            _keyboardPutAway = false;
            _composing = false;
            TextInputHost.StopTextInput();
            again = true;
        }
        bool started = false;
        if (again || _armedTextInput != request)
        {
            // A switch restarts the input method, which drops a composition.
            if (_armedTextInput != request) _composing = false;
            TextInputHost.StartTextInput(request.Kind, request.Multiline);
            _armedTextInput = request;
            started = true;
        }
        // The keyboard's copy of the field (Window.TextInputSync.cs), after the start: a start for another
        // kind of field may make a new input connection, which reads what it was told.
        SyncTextInputOnStart(target, started);
        PushTextInputArea();
    }

    /// <summary>A stop <see cref="ResolveTextInput"/> left for the end of the pass, made now:
    /// <see cref="Application"/> calls it once per pass, after rendering.</summary>
    internal void ApplyPendingTextInputStop()
    {
        if (!_textInputStopPending) return;
        _textInputStopPending = false;
        if (_composing)
        {
            TextInputHost.ClearComposition();
            _composing = false;
        }
        TextInputHost.StopTextInput();
        _armedTextInput = null;
        _textInputOwner = null;
        ForgetTextInputSync();
    }

    /// <summary>Places the input method's candidate window at the <see cref="Element.TextInputArea"/>
    /// of the element whose request armed text input, or its content box: as it arms, and after
    /// each layout, so it follows scrolling and an overlay's place.</summary>
    private void PushTextInputArea()
    {
        if (_textInputOwner is not { IsDetached: false } owner || _textInputStopPending) return;
        var box = owner.WindowContentBox;
        var area = owner.TextInputArea is { } inBox
            ? new Rect(box.X + inBox.X, box.Y + inBox.Y, inBox.Width, inBox.Height)
            : box;
        TextInputHost.SetInputArea(area, 0);
    }

    // What the window armed (ResolveTextInput): the kind and lines of the last start; null while stopped.
    private (TextInputKind Kind, bool Multiline)? _armedTextInput;
    // No request: input stops at the end of the pass (ApplyPendingTextInputStop), unless one comes back.
    private bool _textInputStopPending;
    // The element whose AcceptsTextInput armed input; its TextInputArea places the candidate window.
    private Element? _textInputOwner;
    // The key target of the last resolution, to tell when the keys leave a framework typing element.
    private Element? _textInputTarget;
    // True while the input method shows a composition (a non-empty TextEditingInput).
    private bool _composing;

    // The keyboard went away while a field had the focus (OnPlatformSafeAreaChanged): the next start
    // stops input first.
    private bool _keyboardPutAway;

    // What a press, OK or a focus move other than a D-pad's opened text input for, until the focus moves
    // on or its keyboard is put away: on a D-pad input is armed only for this (ResolveTextInput), and
    // OK on a focused field opens its keyboard while this is not that field, and is the field's own
    // Enter (a submit) while it is.
    private Element? _textInputOpenFor;

    /// <summary>OK (Enter) on a D-pad, on a focused field whose keyboard is not open: it opens the
    /// keyboard, and the field does not take it as its own Enter. docs/design/DPAD-FOCUS.md §3.</summary>
    private bool OpensKeyboardOnEnter(InputEvent.KeyInput key)
    {
        if (!_arrowKeysMoveFocus || key.KeyCode is not (KeyCode.Enter or KeyCode.NumpadEnter)
            || (key.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0)
            return false;
        if (_focusManager.FocusedElement is not { TakesTypedText: true, IsEffectivelyEnabled: true } field
            || ReferenceEquals(field, _textInputOpenFor) || !ReferenceEquals(KeyTarget(), field))
            return false;
        _textInputOpenFor = field;
        ResolveTextInput(again: true);
        return true;
    }

    /// <summary>A field that already has the focus, pressed or clicked from an assistive tool: its
    /// keyboard is asked for again (<see cref="ResolveTextInput"/>).</summary>
    internal void TextInputAgain(Element element)
    {
        if (!ReferenceEquals(_focusManager.FocusedElement, element)) return;
        _textInputOpenFor = element;
        ResolveTextInput(again: true);
    }
}
