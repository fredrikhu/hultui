using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Print;
using HultUI.Core.Primitives;
using HultUI.Core.Printing;

namespace HultUI.Platform.Android;

/// <summary>
/// Android's print screen, which has the preview and the printers (docs/PRINTING.md). It covers the app, which makes the
/// pages from the background.
/// </summary>
/// <remarks>Android calls on its main thread, which is not HultUI's UI thread: the window makes the pages meanwhile. Copies,
/// the range of pages, colour and both sides are the print screen's own to do.</remarks>
internal sealed class AndroidPrinting(Activity activity) : IPrinting
{
    private const float MilsPerUnit = 1000f / 96f;

    private readonly Lazy<bool> _available = new(() =>
        activity.PackageManager?.HasSystemFeature(PackageManager.FeaturePrinting) == true);

    public bool IsAvailable => _available.Value;

    public Task<bool> Print(global::HultUI.Core.Printing.PrintJob job, CancellationToken closed)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Android has no way to take the print screen away. It closes with the activity.
        closed.Register(() => done.TrySetCanceled(closed));
        activity.RunOnUiThread(() =>
        {
            try
            {
                var manager = (PrintManager?)activity.GetSystemService(Context.PrintService)
                    ?? throw new NotSupportedException("Android has no print service here.");
                // The queue has to call it something.
                string title = job.Title is { Length: > 0 } given ? given : activity.ApplicationInfo?.LoadLabel(activity.PackageManager!) ?? "HultUI";
                var adapter = new Adapter(job, title);
                var printing = manager.Print(title, adapter, StartWith(job.Pages));
                adapter.Finished += () => _ = Task.Run(() => Finish(printing, adapter, done));
            }
            catch (Exception e)
            {
                done.TrySetException(e);
            }
        });
        return done.Task;
    }

    /// <summary>What became of the job when the print screen closed. Android says it a moment later, and says nothing at all
    /// about some that were cancelled.</summary>
    private static async Task Finish(global::Android.Print.PrintJob? printing, Adapter adapter, TaskCompletionSource<bool> done)
    {
        try
        {
            for (int i = 0; ; i++)
            {
                switch (printing?.Info?.State)
                {
                    case PrintJobState.Queued or PrintJobState.Started or PrintJobState.Blocked or PrintJobState.Completed:
                        done.TrySetResult(true);
                        return;
                    case PrintJobState.Created when i < 10:
                        await Task.Delay(100);
                        continue;
                    case PrintJobState.Failed:
                        done.TrySetException(adapter.Wrong ?? new IOException("Android could not print the pages."));
                        return;
                    default:
                        if (adapter.Wrong is { } wrong) done.TrySetException(wrong);
                        else done.TrySetResult(false);
                        return;
                }
            }
        }
        catch (Exception e)
        {
            done.TrySetException(e);
        }
    }

    private static PrintAttributes StartWith(PageSetup pages)
    {
        var start = new PrintAttributes.Builder();
        var size = pages.Paper is { } paper ? MediaSize(paper) : pages.Landscape ? PrintAttributes.MediaSize.UnknownLandscape : null;
        if (size is not null) start.SetMediaSize(pages.Landscape ? size.AsLandscape() : size.AsPortrait());
        return start.Build()!;
    }

    private static PrintAttributes.MediaSize MediaSize(PaperSize paper)
    {
        int width = (int)MathF.Round(paper.Width * MilsPerUnit), height = (int)MathF.Round(paper.Height * MilsPerUnit);
        var known = paper == PaperSize.A4 ? PrintAttributes.MediaSize.IsoA4 : paper == PaperSize.A3 ? PrintAttributes.MediaSize.IsoA3
            : paper == PaperSize.A5 ? PrintAttributes.MediaSize.IsoA5 : paper == PaperSize.Letter ? PrintAttributes.MediaSize.NaLetter
            : paper == PaperSize.Legal ? PrintAttributes.MediaSize.NaLegal : paper == PaperSize.Tabloid ? PrintAttributes.MediaSize.NaTabloid : null;
        return known ?? new PrintAttributes.MediaSize($"hultui_{width}x{height}", $"{width / 1000f:0.##} × {height / 1000f:0.##} in", width, height);
    }

    /// <summary>What the print screen asks, on the main thread.</summary>
    private sealed class Adapter(global::HultUI.Core.Printing.PrintJob job, string title) : PrintDocumentAdapter
    {
        private PrintedPages _pages;
        private (PaperSize, Thickness)? _pagesFor;

        public event Action? Finished;
        public volatile Exception? Wrong;

        public override void OnLayout(PrintAttributes? oldAttributes, PrintAttributes? newAttributes, CancellationSignal? cancellationSignal,
            LayoutResultCallback? callback, Bundle? extras) => _ = Layout(newAttributes, cancellationSignal, callback);

        private async Task Layout(PrintAttributes? attributes, CancellationSignal? cancelled, LayoutResultCallback? callback)
        {
            try
            {
                var paper = attributes?.GetMediaSize() is { WidthMils: > 0, HeightMils: > 0 } size
                    ? new PaperSize(size.WidthMils / MilsPerUnit, size.HeightMils / MilsPerUnit) : job.Pages.Paper ?? PaperSize.Local;
                var unprintable = attributes?.MinMargins is { } least
                    ? new Thickness(least.TopMils / MilsPerUnit, least.RightMils / MilsPerUnit, least.BottomMils / MilsPerUnit, least.LeftMils / MilsPerUnit)
                    : default;
                bool changed = _pagesFor != (paper, unprintable);
                if (changed)
                {
                    var made = await job.MakePages(paper, unprintable);
                    // The user picked another paper meanwhile, and its pages are on their way.
                    if (cancelled?.IsCanceled == true)
                    {
                        callback?.OnLayoutCancelled();
                        return;
                    }
                    (_pages, _pagesFor) = (made, (paper, unprintable));
                }
                callback?.OnLayoutFinished(new PrintDocumentInfo.Builder(title).SetContentType(PrintContentType.Document)!
                    .SetPageCount(_pages.Count)!.Build()!, changed);
            }
            catch (Exception e)
            {
                Wrong ??= e;
                callback?.OnLayoutFailed(e.Message);
            }
        }

        public override void OnWrite(PageRange[]? pages, ParcelFileDescriptor? destination, CancellationSignal? cancellationSignal,
            WriteResultCallback? callback)
        {
            byte[] pdf = _pages.Pdf;
            _ = Task.Run(() =>
            {
                try
                {
                    using (var output = new ParcelFileDescriptor.AutoCloseOutputStream(destination))
                        output.Write(pdf);
                    // All of them, whichever were asked for: the print screen takes from it what it needs.
                    callback?.OnWriteFinished([PageRange.AllPages!]);
                }
                catch (Exception e)
                {
                    Wrong ??= e;
                    callback?.OnWriteFailed(e.Message);
                }
            });
        }

        public override void OnFinish() => Finished?.Invoke();
    }
}
