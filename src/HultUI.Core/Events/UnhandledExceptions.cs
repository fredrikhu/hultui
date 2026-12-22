using System.Runtime.ExceptionServices;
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
/// UI thread only, but for <see cref="Catches"/> and <see cref="Release"/>, which do nothing on another.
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
/// </remarks>
internal static class UnhandledExceptions
{
    private readonly record struct Held(Exception Exception, UnhandledExceptionSource Source, Element? Element);

    /// <summary>Tells the current application's listeners and says whether one handled it; null while
    /// it has none (<c>Application</c> keeps it so).</summary>
    internal static Func<UnhandledExceptionReport, bool>? Listener;

    /// <summary>A frame is between its style pass and the end of its drawing: what is marked now is
    /// cleared when it is drawn.</summary>
    internal static bool InFrame;

    // How many times what one answer brought about is told before it counts as a loop.
    private const int MaxRounds = 100;

    private static bool _telling;
    private static List<Held>? _held;

    // Told, and not handled: on its way out through the catches above the one that told it.
    private static Exception? _leaving;

    /// <summary>For a catch's filter: whether <paramref name="e"/> is to be caught here and told. Not
    /// with nobody listening, nor one that was told and is on its way out.</summary>
    internal static bool Catches(Exception e) =>
        Listener is not null && !ReferenceEquals(e, _leaving) && UIThread.IsCurrent;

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
    /// place in the middle of something the application's answer may change.</summary>
    internal static void Hold(Exception e, UnhandledExceptionSource source, Element? element = null) =>
        (_held ??= []).Add(new Held(e, source, element));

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
    internal readonly record struct Outside(bool Telling, bool InFrame, int Running);

    /// <summary>A pass of the frame loop begins: whatever left the last one has left. It may be inside a
    /// loop of its own that a listener, a frame's callback or a build runs (a message box under a
    /// WinForms host). What goes wrong in it is told in it, not when the box has closed; the answer is for
    /// <see cref="PassEnds"/>.</summary>
    internal static Outside PassBegins()
    {
        var outside = new Outside(_telling, InFrame, Effect.Running);
        _leaving = null;
        _telling = InFrame = false;
        Effect.Running = 0;
        return outside;
    }

    /// <summary>The pass is over, however it ended.</summary>
    internal static void PassEnds(Outside outside) =>
        (_telling, InFrame, Effect.Running) = (outside.Telling, outside.InFrame, outside.Running);

    /// <summary>The application is gone, and what it had yet to be told of with it.</summary>
    internal static void Reset()
    {
        Listener = null;
        _held = null;
        _leaving = null;
    }

    private static bool MustHold => InFrame || _telling || Effect.Running > 0;

    /// <summary>Tells everything held, in the order it was thrown, and then what the answers brought
    /// about; the first not handled, or null.</summary>
    private static Exception? Tell()
    {
        Exception? unhandled = null;
        for (int round = 0; _held is { } held; round++)
        {
            _held = null;
            // An answer that makes the same thing fail for ever: it leaves, or this never ends.
            if (round == MaxRounds)
            {
                unhandled ??= held[0].Exception;
                break;
            }
            foreach (var (exception, source, element) in held)
            {
                if (TellOne(new UnhandledExceptionReport(exception, source, element))) continue;
                unhandled ??= exception;
            }
        }
        if (unhandled is not null) _leaving = unhandled;
        return unhandled;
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
