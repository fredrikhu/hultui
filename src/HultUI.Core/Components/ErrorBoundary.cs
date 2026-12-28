using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Reactivity;
using HultUI.Core.Threading;

namespace HultUI.Core.Components;

/// <summary>
/// A part of the UI that may fail without taking the rest with it: when something in it fails to
/// build, mount or draw, a fallback takes its place.
/// <code>
/// ErrorBoundary.New(
///     () => new ReportView(id).Mount(),
///     (error, retry) => Flex.Column().Children(
///         Text.New("The report could not be shown."),
///         Button.New("Try again").OnClick(_ => retry())))
/// </code>
/// </summary>
/// <remarks>
/// <para><b>What it takes:</b> an exception from its content function, from a component's build,
/// <c>OnMount</c> or <c>OnUnmount</c>, from a list's row template, a tab's or an expander's content,
/// and from an element drawing itself, at any depth. The innermost boundary takes it. Not from an
/// event handler, an effect, posted work or an animation, which leave the UI as it was: those go to
/// <c>Application.UnhandledException</c>. An overlay (a dialog, a popover) is a tree of its own, with
/// boundaries of its own.</para>
///
/// <para><b>Who hears of it:</b> <c>Application.UnhandledException</c>, with
/// <see cref="UnhandledExceptionReport.Handled"/> set already and whatever a listener makes of it. The
/// application goes on with nobody listening too, and the error is written to stderr. The same error
/// again is not told again until <c>retry</c> is called: a listener that shows it may well build the
/// boundary's parent, and so the content that fails.</para>
///
/// <para><b>When the content is tried again:</b> when <c>retry</c> is called, and whenever the
/// component around the boundary builds. The function is called then as in any build, and what it
/// reads is what that component builds again for.</para>
///
/// <para><b>The fallback</b> replaces the content whole, so what was typed or scrolled in there is
/// gone. If the fallback fails, that goes to the next boundary out, or to the application.</para>
///
/// See docs/ERRORS.md.
/// </remarks>
public sealed class ErrorBoundary : Element
{
    // The errors told of last: more than one, as two parts of one content can take turns failing.
    private const int Remembered = 8;

    private Func<Element> _content;
    private Func<Exception, Action, Element> _fallback;
    private readonly Action _retry;

    private Exception? _error;
    private bool _showsFallback;

    // Set when the boundary itself made what it shows, outside its parent's build: that build then
    // does not follow what the functions read, and this does.
    private Effect? _own;

    private bool _making, _unmounted;
    private (Exception Exception, UnhandledExceptionSource Source, Element Element)? _origin;
    private List<Exception>? _told;

    // The boundary on screen this one, a rebuild's, was patched onto. Its retry is in a button there.
    private ErrorBoundary? _live;

    /// <param name="content">Makes the content, now and at every build of the component around it.</param>
    /// <param name="fallback">Makes what is shown instead, from the exception and an action that tries
    /// the content again.</param>
    public static ErrorBoundary New(Func<Element> content, Func<Exception, Action, Element> fallback) =>
        new(content, fallback);

    private ErrorBoundary(Func<Element> content, Func<Exception, Action, Element> fallback)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fallback);
        _content = content;
        _fallback = fallback;
        _retry = Retry;
        Fill();
        UnhandledExceptions.Release();
    }

    /// <summary>Why the fallback is showing, or null while the content is. After <c>retry</c>, whether it
    /// helped.</summary>
    public Exception? Error => Live._error;

    // ──── Whose error it is ────

    /// <summary>
    /// The innermost boundary around <paramref name="element"/> that shows its content. One that
    /// shows its fallback has nothing more to put in its place, so what fails in there is the next
    /// one's. Only asked once something has thrown. With <paramref name="leaving"/> the element has
    /// been taken out of the tree: any boundary around it will do, as nothing is to be replaced.
    /// </summary>
    internal static ErrorBoundary? Of(Element element, bool leaving = false)
    {
        if (Above(element, leaving, out var top) is { } around) return around;
        var makers = Making.Now;
        // In no window: it is going where whatever is making it puts it.
        for (int i = makers.Count - 1; i >= makers.First && top.OverlayHost is null; i--)
        {
            if (makers[i] is ErrorBoundary maker && maker.Takes(leaving)) return maker;
            if (Above(makers[i], leaving, out top) is { } outer) return outer;
        }
        return null;
    }

    private static ErrorBoundary? Above(Element element, bool leaving, out Element top)
    {
        top = element;
        while (top.Parent is { } parent)
        {
            top = parent;
            if (parent is ErrorBoundary boundary && boundary.Takes(leaving)) return boundary;
        }
        return null;
    }

    private bool Takes(bool leaving) => leaving || _error is null;

    /// <summary>Whether the content is being made further up the stack. The exception then goes on up
    /// to there, through the builds it breaks off; the first to say so is where it came from.</summary>
    internal bool IsMaking(Exception e, UnhandledExceptionSource source, Element element)
    {
        if (!_making) return false;
        if (!ReferenceEquals(_origin?.Exception, e)) _origin = (e, source, element);
        return true;
    }

    /// <summary>The boundary on screen that this one stands for.</summary>
    internal ErrorBoundary Live
    {
        get
        {
            var live = this;
            while (live._live is { } next) live = next;
            return live;
        }
    }

    /// <summary>Whether <paramref name="e"/> has yet to be told, and notes that it is.</summary>
    internal bool IsNews(Exception e)
    {
        var told = _told ??= [];
        foreach (var earlier in told)
            if (IsSame(earlier, e)) return false;
        if (told.Count == Remembered) told.RemoveAt(0);
        told.Add(e);
        return true;
    }

    // The same error thrown in the same place. One trace may be the longer: it ends where the
    // exception was caught, further out for one that broke off a first build.
    private static bool IsSame(Exception a, Exception b) =>
        a.GetType() == b.GetType() && a.Message == b.Message
        && a.StackTrace is { } x && b.StackTrace is { } y
        && (x.StartsWith(y, StringComparison.Ordinal) || y.StartsWith(x, StringComparison.Ordinal));

    // ──── What it shows ────

    /// <summary>Something in the content failed after it was made. Not when it has left since: the app
    /// was told first, and may have put something else here.</summary>
    internal void Fail(Exception e, Element element)
    {
        if (_error is not null || _unmounted || !element.IsMounted) return;
        for (Element? up = element; !ReferenceEquals(up, this); up = up.Parent)
            if (up is null) return;
        _error = e;
        Refill();
    }

    /// <summary>The fallback's retry, for <c>Application.RebuildAll</c>.</summary>
    internal void TryAgain() => Retry();

    private void Retry()
    {
        UIThread.VerifyAccess("ErrorBoundary's retry");
        var live = Live;
        // Called by the fallback function itself, it would never end.
        if (live._error is null || live._unmounted || Making.Now.Has(live)) return;
        live._error = null;
        live._told = null;
        live.Refill();
        TreeDiffer.DrainDeferred();
    }

    private void Refill()
    {
        // From a handler that a reconcile set off (a blur, as what had the focus is removed).
        if (TreeDiffer.IsReconciling)
        {
            TreeDiffer.DeferRebuild(this);
            return;
        }
        _own?.Dispose();
        _own = new Effect(Fill);
    }

    internal override void RunDeferredRebuild()
    {
        if (!_unmounted) Refill();
    }

    private void Fill()
    {
        var making = Making.Now;
        making.Push(this);
        try
        {
            if (_error is null && TryContent(making)) return;
            var error = _error!;
            Put(Make(() => _fallback(error, _retry)), fallback: true);
        }
        finally
        {
            making.Pop();
        }
    }

    private bool TryContent(Making making)
    {
        int mark = making.Mark, before = Children.Count;
        _making = true;
        try
        {
            Put(Make(_content), fallback: false);
            return true;
        }
        catch (Exception e) when (UnhandledExceptions.MayCatch(e))
        {
            _making = false;
            _error = e;
            // What failed to mount was in already.
            while (Children.Count > before) RemoveChild(Children[^1]);
            making.Lose(mark);
            var (_, source, element) = _origin is { } origin && ReferenceEquals(origin.Exception, e)
                ? origin : (e, UnhandledExceptionSource.Build, this);
            UnhandledExceptions.Hold(e, source, element, this);
            return false;
        }
        finally
        {
            _making = false;
            _origin = null;
        }
    }

    // As a component's build is run: when it throws, the child components it had moved into the tree
    // that is lost go back where they were.
    private static Element Make(Func<Element> function)
    {
        bool built = false;
        long build = BeginBuild();
        try
        {
            var made = function();
            built = true;
            return made;
        }
        finally
        {
            EndBuild(build, built);
        }
    }

    private void Put(Element next, bool fallback)
    {
        if (Children.Count > 0 && _showsFallback == fallback)
        {
            // A fallback stays the same elements when a retry fails again: "Try again" keeps the focus.
            TreeDiffer.Reconcile(this, Children[0], next);
            return;
        }
        // The one is never patched into the other, which would keep an element that failed to draw.
        // The old one leaves when the new one is in, as content may yet fail to mount (TryContent).
        int before = Children.Count;
        AddChild(next);
        _showsFallback = fallback;
        for (; before > 0; before--) RemoveChild(Children[0]);
        if (!TreeDiffer.IsReconciling && Building == 0) FlushPendingMoves();
    }

    /// <summary>It draws nothing: what it holds does.</summary>
    internal override bool FillsBox => false;

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (ReferenceEquals(source, this)) return;
        var s = (ErrorBoundary)source;
        s._live = this;
        _content = s._content;
        _fallback = s._fallback;
        _error = s._error;
        if (_showsFallback != s._showsFallback)
            while (Children.Count > 0) RemoveChild(Children[^1]);
        _showsFallback = s._showsFallback;
        // The parent's build called the functions, and follows what they read.
        _own?.Dispose();
        _own = null;
    }

    protected override void OnMounted()
    {
        base.OnMounted();
        if (!_unmounted) return;
        _unmounted = false;
        // Put back: what failed is tried again, as a component that could not mount is.
        if (_error is null && _own is null) return;
        _error = null;
        Refill();
    }

    protected override void OnUnmounted()
    {
        base.OnUnmounted();
        _unmounted = true;
        _own?.Dispose();
    }
}
