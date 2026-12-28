using HultUI.Core.Elements;

namespace HultUI.Core.Events;

/// <summary>What was running when an exception nobody caught came out of it
/// (<see cref="UnhandledExceptionReport.Source"/>), and with it what is left once it is handled. Inside
/// a <see cref="Components.ErrorBoundary"/>, <see cref="Build"/>, <see cref="Mount"/> and
/// <see cref="Draw"/> leave its fallback instead.</summary>
public enum UnhandledExceptionSource
{
    /// <summary>A handler of an element's event, or of one of the window's or the application's
    /// (<c>Window.Activated</c>, an overlay's <c>onDismissed</c>). What it wrote before it threw
    /// stands; the rest of that event's route is skipped.</summary>
    EventHandler,

    /// <summary>A component's <c>Build</c>, <c>OnBeforeBuild</c> or <c>OnAfterBuild</c>, or a list's
    /// row template. The component keeps the content it had, child components included; one that
    /// had none yet, and the row, is an empty box. The next change builds it again.</summary>
    Build,

    /// <summary>A component's <c>OnMount</c> or <c>OnUnmount</c>. One that could not mount is an
    /// empty box and builds no more, until it is taken out of the tree and put in again; one that
    /// failed to unmount is gone all the same.</summary>
    Mount,

    /// <summary>An <c>Effect</c>, or a <c>Computed</c> it reads. It is still subscribed to what it
    /// read before it threw, and the next change runs it again. A <c>Computed</c> throws to whoever
    /// reads it, so one read by a build or a handler is reported as that.</summary>
    Effect,

    /// <summary>Work posted to the UI thread, the rest of an <c>async void</c> method, or a post-frame
    /// callback. That item is dropped; the ones after it run, in order.</summary>
    PostedWork,

    /// <summary>A step or the completion of an animation. That one ends; the others take their step.</summary>
    Animation,

    /// <summary>An element drawing itself, a canvas's callback for one. The element, with what is in
    /// it, is left out of the picture until it changes.</summary>
    Draw,

    /// <summary>What a screen reader or another assistive program asked for, outside any event
    /// handler: a list's item activated, a value set. The rest of that action is skipped. Never ends
    /// the application.</summary>
    AccessibilityAction,

    /// <summary>A drag from another program over the window, on Windows, outside any event handler.
    /// The drop is refused. Never ends the application.</summary>
    DragAndDrop,

    /// <summary>A frame drawn while the user resizes or moves the window, on Windows, outside the
    /// sources above. The window shows its last frame until the next. Never ends the application.</summary>
    LiveResize,
}

/// <summary>
/// An exception nobody caught, told to <c>Application.UnhandledException</c>. Set
/// <see cref="Handled"/> to go on; left false, it leaves <c>Application.Run()</c>.
/// </summary>
public sealed class UnhandledExceptionReport
{
    internal UnhandledExceptionReport(Exception exception, UnhandledExceptionSource source, Element? element)
    {
        Exception = exception;
        Source = source;
        Element = element;
    }

    /// <summary>The exception, with the stack trace of where it was thrown.</summary>
    public Exception Exception { get; }

    /// <summary>What was running.</summary>
    public UnhandledExceptionSource Source { get; }

    /// <summary>The element it came from, where there is one: the one whose event handler ran, that
    /// was drawn, the list whose row was made, or the component's
    /// <see cref="Components.ComponentHost"/>, whose
    /// <see cref="Components.ComponentHost.Component"/> is the component. The boundary itself, when a
    /// <see cref="Components.ErrorBoundary"/>'s content function threw.</summary>
    public Element? Element { get; }

    /// <summary>
    /// Whether the application goes on. HultUI's own state is then as
    /// <see cref="UnhandledExceptionSource"/> says; the app's own is the app's to judge. A handler
    /// that set <c>saving = true</c> and threw has left it true. True already when a
    /// <see cref="Components.ErrorBoundary"/> took it, and then false changes nothing.
    /// </summary>
    public bool Handled { get; set; }
}
