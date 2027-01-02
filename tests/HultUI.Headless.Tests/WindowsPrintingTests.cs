using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;
using HultUI.Core.Printing;
using HultUI.WindowsPrintDialog;
using HultUI.WindowsToasts;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// What Windows' print dialog is given (docs/PRINTING.md): a stand-in for the dialog asks for the pages as the print system
/// does, and the pages go to "Microsoft Print to PDF". The dialog itself needs a desktop and a user.
/// </summary>
public sealed class WindowsPrintingTests
{
    private static readonly StrategyBasedComWrappers s_wrappers = new();

    [Fact]
    public void TheDocument_IsEveryObjectThePrintSystemAsksItFor()
    {
#pragma warning disable CA1416 // Made and asked, which COM's part of .NET does everywhere; not called.
        var document = new PrintedDocument(new PrintJob("Order", new PageSetup(), (_, _) => throw new InvalidOperationException()));
        nint unknown = s_wrappers.GetOrCreateComInterfaceForObject(document, CreateComInterfaceFlags.None);
#pragma warning restore CA1416
        try
        {
            foreach (var type in new[]
                     {
                         typeof(IPrintDocumentSource), typeof(IPrintDocumentPageSource), typeof(IPrintPreviewPageCollection),
                         typeof(IInspectable), typeof(IAgileObject), typeof(IMarshal),
                     })
            {
                Assert.True(Marshal.QueryInterface(unknown, type.GUID, out nint found) == 0, type.Name);
                Marshal.Release(found);
            }
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    /// <summary>Windows can keep it after the dialog has closed.</summary>
    [Fact]
    public void AfterTheDialog_TheDocumentKeepsNothingOfTheApp()
    {
#pragma warning disable CA1416 // no calls to Windows
        var (document, content) = Opened();
        document.Dispose();
#pragma warning restore CA1416

        GC.Collect();
        Assert.False(content.IsAlive);
        GC.KeepAlive(document);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (PrintedDocument, WeakReference) Opened()
        {
            var text = Text.New("An order");
#pragma warning disable CA1416
            return (new PrintedDocument(new PrintJob("Order", new PageSetup(), (_, _) => throw new InvalidOperationException(text.Content))), new WeakReference(text));
#pragma warning restore CA1416
        }
    }

    [Fact]
    public void TheSheet_IsThePaperAsItLies_AndWhatThePrinterLeavesEmptyIsItsMargins()
    {
#pragma warning disable CA1416 // arithmetic
        var (paper, unprintable) = PrintedDocument.Paper(new PrintPageDescription
        {
            Width = 1056, Height = 816, PrintableX = 24, PrintableY = 12, PrintableWidth = 1000, PrintableHeight = 790, DpiX = 600, DpiY = 600,
        });
#pragma warning restore CA1416

        Assert.Equal(new PaperSize(1056, 816), paper);
        Assert.Equal((12f, 32f, 14f, 24f), (unprintable.Top, unprintable.Right, unprintable.Bottom, unprintable.Left));
    }

    [Fact]
    public async Task OnWindows_ThePages_AreDrawnForThePreview_AndPrinted()
    {
        if (!OperatingSystem.IsWindows()) return;
        int asked = 0;
        var job = new PrintJob("HultUI test", new PageSetup(), (setup, _) =>
        {
            asked++;
            return Task.FromResult(Pages(setup));
        });
        using var document = new PrintedDocument(job);
        var preview = new Preview();

        // The print system calls from threads of its own.
        string? printed = await Task.Run(() => OperatingSystem.IsWindows() ? Ask(document, preview) : null);

        Assert.Null(document.Wrong);
        Assert.Equal(1, asked);   // the sheet was the same each time
        Assert.Equal(3, preview.Count);
        Assert.Equal([2], preview.Drawn);
        Assert.True(preview.Ink is > 0.001f and < 0.2f, $"A page with a line of text is {preview.Ink:P1} ink.");
        if (printed is not null) Assert.Equal("%PDF", printed);
    }

    /// <summary>The dialog takes any number the user types. The print system says only that the job has no pages.</summary>
    [Fact]
    public async Task OnWindows_APageThatIsNotThere_IsToldAsThat_AndLeavesNoJob()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var document = new PrintedDocument(new PrintJob("HultUI test", new PageSetup(), (setup, _) => Task.FromResult(Pages(setup))));
        var target = new Preview();

        await Task.Run(() =>
        {
            nint options = s_wrappers.GetOrCreateComInterfaceForObject(new Options(9), CreateComInterfaceFlags.None);
            nint package = ComPointer.Of<IPackageTarget>(target);
            Assert.Throws<InvalidOperationException>(() => ((IPrintDocumentPageSource)document).MakeDocument(options, package));
            Marshal.Release(package);
            Marshal.Release(options);
        });

        Assert.IsType<InvalidOperationException>(document.Wrong);
        Assert.Equal(1, target.Cancelled);
    }

    /// <summary>Three pages, a line of text on each.</summary>
    private static PrintedPages Pages(PageSetup setup)
    {
        using var session = HeadlessSession.Create(400, 300);
        session.Window.SetRoot(Flex.Column());
        string file = Path.Combine(Path.GetTempPath(), $"hultui-pages-{Guid.NewGuid():N}.pdf");
        try
        {
            session.PumpUntilCompleted(session.Window.Window.SavePdf(file, Flex.Column().Children([.. Enumerable.Range(1, 3).Select(n =>
                Text.New($"Page number {n}").FontSize(40).StartsPage())]), new PdfOptions { Pages = setup }));
            return new(File.ReadAllBytes(file), 3);
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>What the dialog does: a preview, a page of it, and the printing of pages 1 and 3.</summary>
    /// <returns>The first four characters the printer wrote; null without "Microsoft Print to PDF".</returns>
    [SupportedOSPlatform("windows")]
    private static unsafe string? Ask(PrintedDocument document, Preview preview)
    {
        var source = (IPrintDocumentPageSource)document;
        nint options = s_wrappers.GetOrCreateComInterfaceForObject(new Options(1, 3), CreateComInterfaceFlags.None);
        nint package = ComPointer.Of<IPackageTarget>(preview);
        try
        {
            source.GetPreviewPageCollection(package, out var pages);
            pages.Paginate(uint.MaxValue, options);
            pages.MakePage(2, 400, 566);

            Guid factoryClass = new("348ef17d-6c81-4982-92b4-ee188a43867a"), factoryId = new("d2959bf7-b31b-4a3d-9600-712eb1335ba4");
            WinRt.Check(CoCreateInstance(factoryClass, 0, 1, factoryId, out nint made), "PrintDocumentPackageTargetFactory");
            using var factory = new Com(made);
            string file = Path.Combine(Path.GetTempPath(), $"hultui-print-{Guid.NewGuid():N}.pdf");
            try
            {
                WinRt.Check(SHCreateStreamOnFileEx(file, 0x1001, 0x80, 1, 0, out nint stream), "SHCreateStreamOnFileEx");   // create, write
                using (var output = new Com(stream))
                {
                    fixed (char* printer = "Microsoft Print to PDF", name = "HultUI test")
                        if (((delegate* unmanaged[Stdcall]<nint, char*, char*, nint, nint, nint*, int>)factory[3])(factory, printer, name, output, 0, &made) < 0)
                            return null;
                    using var toPrinter = new Com(made);
                    source.MakeDocument(options, toPrinter);
                }
                // The spooler writes it after this.
                for (int i = 0; i < 300; i++)
                {
                    try
                    {
                        byte[] written = File.ReadAllBytes(file);
                        if (written.Length > 1000) return System.Text.Encoding.ASCII.GetString(written, 0, 4);
                    }
                    catch (IOException)
                    {
                    }
                    Thread.Sleep(100);
                }
                return "Nothing was written.";
            }
            finally
            {
                try { File.Delete(file); } catch (IOException) { }
            }
        }
        finally
        {
            Marshal.Release(options);
            Marshal.Release(package);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint made);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateStreamOnFileEx(string file, uint mode, uint attributes, int create, nint template, out nint stream);
}

/// <summary>An object as COM passes one.</summary>
internal static class ComPointer
{
    private static readonly StrategyBasedComWrappers s_wrappers = new();

    /// <summary>A reference to one of its interfaces, which the caller releases.</summary>
    public static nint Of<T>(object it)
    {
        nint unknown = s_wrappers.GetOrCreateComInterfaceForObject(it, CreateComInterfaceFlags.None);
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, typeof(T).GUID, out nint found));
        Marshal.Release(unknown);
        return found;
    }
}

/// <summary>The options of the dialog: A4, and the pages picked.</summary>
[GeneratedComClass]
internal sealed partial class Options(params int[] picked) : IPrintTaskOptionsCore, IPrintTaskOptions2, IPrintPageRangeVector
{
    public void GetPageDescription(uint page, out PrintPageDescription description) => description = new()
    {
        Width = PaperSize.A4.Width, Height = PaperSize.A4.Height,
        PrintableWidth = PaperSize.A4.Width, PrintableHeight = PaperSize.A4.Height, DpiX = 600, DpiY = 600,
    };

    public void get_PageRangeOptions(out nint options) => throw new NotImplementedException();
    public void get_CustomPageRanges(out nint ranges) => ranges = ComPointer.Of<IPrintPageRangeVector>(this);
    public void get_Size(out uint size) => size = (uint)picked.Length;
    public void GetAt(uint index, out nint range) => range = ComPointer.Of<IPrintPageRange>(new PageRange(picked[index]));

    public void GetIids(out uint count, out nint iids) => (count, iids) = (0, 0);
    public void GetRuntimeClassName(out nint name) => name = 0;
    public void GetTrustLevel(out int level) => level = 0;
}

[GeneratedComClass]
internal sealed partial class PageRange(int page) : IPrintPageRange
{
    public void get_FirstPageNumber(out int value) => value = page;
    public void get_LastPageNumber(out int value) => value = page;
    public void GetIids(out uint count, out nint iids) => (count, iids) = (0, 0);
    public void GetRuntimeClassName(out nint name) => name = 0;
    public void GetTrustLevel(out int level) => level = 0;
}

/// <summary>IPrintDocumentPackageTarget (DocumentTarget.h).</summary>
[GeneratedComInterface, Guid("1b8efec4-3019-4c27-964e-367202156906")]
internal partial interface IPackageTarget
{
    void GetPackageTargetTypes(out uint count, out nint types);
    void GetPackageTarget(in Guid type, in Guid iid, out nint target);
    void Cancel();
}

/// <summary>IPrintPreviewDxgiPackageTarget (PrintPreview.h).</summary>
[GeneratedComInterface, Guid("1a6dd0ad-1e2a-4e99-a5ba-91f17818290e")]
internal partial interface IPreviewTarget
{
    void SetJobPageCount(int type, uint count);
    void DrawPage(uint page, nint surface, float dpiX, float dpiY);
    void InvalidatePreview();
}

/// <summary>The dialog's preview: how many pages it heard of, which it was given, and how much is drawn on the last.</summary>
[GeneratedComClass]
internal sealed unsafe partial class Preview : IPackageTarget, IPreviewTarget
{
    public int Count { get; private set; }
    public List<uint> Drawn { get; } = [];
    public float Ink { get; private set; }
    public int Cancelled { get; private set; }

    public void GetPackageTargetTypes(out uint count, out nint types) => throw new NotImplementedException();
    public void Cancel() => Cancelled++;
    public void InvalidatePreview() { }
    public void SetJobPageCount(int type, uint count) => Count = (int)count;

    public void GetPackageTarget(in Guid type, in Guid iid, out nint target) => target = ComPointer.Of<IPreviewTarget>(this);

    public void DrawPage(uint page, nint surface, float dpiX, float dpiY)
    {
        Drawn.Add(page);
        if (OperatingSystem.IsWindows()) Ink = InkOn(surface);
    }

    /// <summary>The share of a picture that is not near white, read back from Direct3D.</summary>
    [SupportedOSPlatform("windows")]
    private static float InkOn(nint surface)
    {
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(surface, new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), out nint made));
        using var texture = new Com(made);
        ((delegate* unmanaged[Stdcall]<nint, nint*, void>)texture[3])(texture, &made);
        using var device = new Com(made);
        ((delegate* unmanaged[Stdcall]<nint, nint*, void>)device[40])(device, &made);
        using var context = new Com(made);

        uint* about = stackalloc uint[11];   // D3D11_TEXTURE2D_DESC
        ((delegate* unmanaged[Stdcall]<nint, uint*, void>)texture[10])(texture, about);
        (uint width, uint height) = (about[0], about[1]);
        (about[7], about[8], about[9], about[10]) = (3, 0, 0x20000, 0);   // staging, to be read
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, uint*, nint, nint*, int>)device[5])(device, about, 0, &made));
        using var copy = new Com(made);
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)context[47])(context, copy, texture);
        (nint Data, uint RowPitch, uint DepthPitch) mapped;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, uint, int, uint, void*, int>)context[14])(context, copy, 0, 1, 0, &mapped));
        long ink = 0;
        for (uint y = 0; y < height; y++)
        {
            byte* row = (byte*)mapped.Data + y * mapped.RowPitch;
            for (uint x = 0; x < width; x++)
                if (row[x * 4 + 1] < 200) ink++;
        }
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)context[15])(context, copy, 0);
        return (float)ink / (width * height);
    }
}
