using System.Runtime.ExceptionServices;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Reactivity;
using HultUI.Core.Threading;

namespace HultUI.Core.Events;

/// <summary>
/// The way from where app code throws to <c>Application.UnhandledException</c>. Each place that runs
/// app code catches like this, so that with nobody listening nothing is caught at all: the exception
/// leaves as if there were no catch, and a debugger or a crash dump shows where it was thrown.
/// <code>
/// catch (Exception e) when (UnhandledExceptions.Catches(e))
/// {
///     if (!UnhandledExceptions.Handle(e, source, element)) throw;
/// }
/// </code>
/// UI thread only, but for <see cref="Catches(Exception)"/> and <see cref="Release"/>, which do nothing on another.
/// </summary>
/// <remarks>
/// <para><b>Held until it is safe to answer.</b> The app answers by changing something: a signal a
/// component reads, a toast. Told while a component builds, a write to what that component has read
/// is ignored, as any write from inside a build is; told while a frame is laid out and drawn, what it
/// marks is wiped with the frame's own marks. So an exception from inside either is taken as handled
/// and told when the outermost build, or the frame, is over (<see cref="MustHold"/>). If the app then
/// does not handle it, it is thrown from there.</para>
///
/// <para>One that the answer itself brings about waits for the answer to end in the same way: a page
/// that shows the error builds its broken part again, which fails again.</para>
///
/// <para><b>An <see cref="ErrorBoundary"/></b> takes what fails to build, mount or draw inside it,
/// with nobody listening too. Its fallback goes in when the exception is told, for the same reasons.</para>
/// </remarks>
internal static class UnhandledExceptions
{
    private readonly record struct Held(Exception Exception, UnhandledExceptionSource Source, Element? Element,
        ErrorBoundary? Boundary, bool Shown);

    /// <summary>Tells the current application's listeners and says whether one handled it; null while
    /// it has none (<c>Application</c> keeps it so).</summary>
    internal static Func<UnhandledExceptionReport, bool>? Listener;

    /// <summary>A frame is between its style pass and the end of its drawing: what is marked now is
    /// cleared when it is drawn.</summary>
    internal static bool InFrame;

    // How many that the answers brought about are told before it counts as a loop. Not how many times
    // over: with two for each answer, a hundred times over never ends.
    private const int MaxBrought = 1000;

    private static bool _telling;
    private static List<Held>? _held;

    // Told, and not handled: on its way out through the catches above the one that told it.
    private static Exception? _leaving;

    /// <summary>For a catch's filter: whether <paramref name="e"/> is to be caught here and told. Not
    /// with nobody listening, nor one that was told and is on its way out.</summary>
    internal static bool Catches(Exception e) => Listener is not null && MayCatch(e);

    /// <summary>The same where a boundary may take it: around <paramref name="element"/>, with nobody
    /// listening too. Not while that boundary is still making the content the element is for; the
    /// exception then goes on up to there.</summary>
    internal static bool Catches(Exception e, Element? element, UnhandledExceptionSource source)
    {
        if (!MayCatch(e)) return false;
        if (element is null || BoundaryOf(element, source) is not { } boundary) return Listener is not null;
        return HasLeft(element, source) || !boundary.IsMaking(e, source, element);
    }

    /// <summary>Whether it may be caught at all: not off the UI thread, nor once it was told and is on
    /// its way out.</summary>
    internal static bool MayCatch(Exception e) => !ReferenceEquals(e, _leaving) && UIThread.IsCurrent;

    private static ErrorBoundary? BoundaryOf(Element element, UnhandledExceptionSource source) =>
        source is UnhandledExceptionSource.Build or UnhandledExceptionSource.Mount or UnhandledExceptionSource.Draw
            ? ErrorBoundary.Of(element, HasLeft(element, source))
            : null;

    // Its OnUnmount threw: there is nothing to put a fallback in the place of.
    private static bool HasLeft(Element element, UnhandledExceptionSource source) =>
        source == UnhandledExceptionSource.Mount && !element.IsMounted;

    /// <summary>Tells the application, now or when it is safe to. True: go on. False: throw it on.</summary>
    internal static bool Handle(Exception e, UnhandledExceptionSource source, Element? element = null)
    {
        Hold(e, source, element);
        if (MustHold) return true;
        var unhandled = Tell();
        // One held before it goes first: this one was told too, and the app is leaving with that.
        if (unhandled is not null && !ReferenceEquals(unhandled, e)) ExceptionDispatchInfo.Throw(unhandled);
        return unhandled is null;
    }

    /// <summary>Takes it as handled, and tells it when the build, the frame or the pass is over: for a
    /// place in the middle of something the application's answer may change. A <paramref name="boundary"/>
    /// is one that shows its fallback for it already.</summary>
    internal static void Hold(Exception e, UnhandledExceptionSource source, Element? element = null,
        ErrorBoundary? boundary = null) =>
        (_held ??= []).Add(new Held(e, source, element,
            boundary ?? (element is null ? null : BoundaryOf(element, source)), Shown: boundary is not null));

    /// <summary>What a build or a frame held is told, now that it is over. Throws the first of them
    /// the application did not handle.</summary>
    internal static void Release()
    {
        if (_held is not null) ReleaseHeld(); // the check alone is inlined: every effect ends with it
    }

    private static void ReleaseHeld()
    {
        if (!MustHold && UIThread.IsCurrent && Tell() is { } unhandled) ExceptionDispatchInfo.Throw(unhandled);
    }

    /// <summary>Calls app code that is no element's handler: a window's event, a callback given to an
    /// overlay. What comes after it goes on when the application handled what it threw.</summary>
    internal static void Call(Action? callback, UnhandledExceptionSource source = UnhandledExceptionSource.EventHandler)
    {
        if (callback is null) return;
        try
        {
            callback();
        }
        catch (Exception e) when (Catches(e))
        {
            if (!Handle(e, source)) throw;
        }
    }

    /// <summary>
    /// For a path no exception may leave: assistive technology's action, OLE's drag loop. Told like
    /// any other, but at once, as nothing may be thrown later either; not handled, or with nobody
    /// listening, it is written to stderr.
    /// </summary>
    internal static void ReportOnly(Exception e, UnhandledExceptionSource source, string what)
    {
        if (Catches(e))
        {
            Hold(e, source);
            if (Tell() is null) return;
        }
        _leaving = null;
        Console.Error.WriteLine($"[HultUI] {what} failed: {e}");
    }

    /// <summary>What a pass of the frame loop began inside of (<see cref="PassBegins"/>).</summary>
    internal readonly record struct Outside(bool Telling, bool InFrame, int Running, int Making);

    /// <summary>A pass of the frame loop begins: whatever left the last one has left. It may be inside a
    /// loop of its own that a listener, a frame's callback or a build runs (a message box under a
    /// WinForms host). What goes wrong in it is told in it, not when the box has closed; the answer is for
    /// <see cref="PassEnds"/>.</summary>
    internal static Outside PassBegins()
    {
        var outside = new Outside(_telling, InFrame, Effect.Running, Making.SetAside());
        _leaving = null;
        _telling = InFrame = false;
        Effect.Running = 0;
        return outside;
    }

    /// <summary>The pass is over, however it ended.</summary>
    internal static void PassEnds(Outside outside)
    {
        (_telling, InFrame, Effect.Running) = (outside.Telling, outside.InFrame, outside.Running);
        Making.Restore(outside.Making);
    }

    /// <summary>The application is gone, and what it had yet to be told of with it.</summary>
    internal static void Reset()
    {
        Listener = null;
        _held = null;
        _leaving = null;
    }

    private static bool MustHold => InFrame || _telling || Effect.Running > 0 || Making.Any;

    /// <summary>Tells everything held, in the order it was thrown, and then what the answers brought
    /// about; the first not handled, or null.</summary>
    private static Exception? Tell()
    {
        Exception? unhandled = null;
        int brought = 0;
        for (bool first = true; _held is { } held; first = false)
        {
            _held = null;
            foreach (var one in held)
            {
                // An answer that makes the same thing fail for ever: it leaves, or this never ends. One a
                // boundary took is not told from then on, which ends it as well.
                bool forEver = !first && ++brought > MaxBrought;
                if (one.Boundary is not null) unhandled ??= TellTaken(one, tell: !forEver);
                else if (forEver || !TellOne(new UnhandledExceptionReport(one.Exception, one.Source, one.Element)))
                    unhandled ??= one.Exception;
            }
        }
        if (unhandled is not null) _leaving = unhandled;
        return unhandled;
    }

    /// <summary>One that a boundary took: told as handled, and then the fallback goes in. Told first,
    /// so that a listener still finds the element where it failed. Returns what the fallback threw,
    /// when there is no boundary and nobody listening to take that.</summary>
    private static Exception? TellTaken(in Held one, bool tell)
    {
        var boundary = one.Boundary!.Live;
        var element = (one.Element as ErrorBoundary)?.Live ?? one.Element;
        if (tell && boundary.IsNews(one.Exception))
        {
            if (Listener is null)
                Console.Error.WriteLine($"[HultUI] Taken by an ErrorBoundary: {one.Exception}");
            else
                TellOne(new UnhandledExceptionReport(one.Exception, one.Source, element) { Handled = true });
        }
        // Its fallback is in already, or a retry has helped since.
        if (element is null || one.Shown) return null;
        bool outer = _telling;
        _telling = true;
        try
        {
            boundary.Fail(one.Exception, element);
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
        finally
        {
            _telling = outer;
        }
    }

    private static bool TellOne(UnhandledExceptionReport report)
    {
        if (Listener is not { } listener) return false;
        bool outer = _telling;
        _telling = true;
        try
        {
            return listener(report);
        }
        catch (Exception e)
        {
            // The one it was told of is what the app must see; this one it would otherwise never.
            Console.Error.WriteLine($"[HultUI] A handler of Application.UnhandledException failed: {e}");
            return false;
        }
        finally
        {
            _telling = outer;
        }
    }
}
