using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.WindowsToasts;

namespace HultUI.WindowsPrintDialog;

/// <summary>A PDF in Windows' own reader (Windows.Data.Pdf).</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class PdfPages : IDisposable
{
    private readonly Com _document;
    public int Count { get; }

    public PdfPages(byte[] pdf)
    {
        using var memory = new Com(SHCreateMemStream(pdf, (uint)pdf.Length));
        WinRt.Check(CreateRandomAccessStreamOverStream(memory, 0, new("905a0fe1-bc53-11df-8c49-001e4fc686da"), out nint made),
            "CreateRandomAccessStreamOverStream");
        using var stream = new Com(made);

        WinRt.Factory<IPdfDocumentStatics>("Windows.Data.Pdf.PdfDocument", typeof(IPdfDocumentStatics).GUID).LoadFromStreamAsync(stream, out nint load);
        using var loading = new Com(load);
        WindowsApi.Completed(loading, typeof(IPdfDocumentCompletedHandler).GUID).GetAwaiter().GetResult();
        _document = WindowsApi.Result(loading);

        uint count;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)_document[7])(_document, &count), "IPdfDocument.PageCount");
        Count = (int)count;
    }

    /// <summary>A page, from 0, ready to be drawn.</summary>
    public Com Page(int index)
    {
        nint made;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)_document[6])(_document, (uint)index, &made), "IPdfDocument.GetPage");
        var page = new Com(made);
        nint action;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)page[8])(page, &action), "IPdfPage.PreparePageAsync");
        using var preparing = new Com(action);
        WindowsApi.Completed(preparing, typeof(IAsyncActionCompletedHandler).GUID).GetAwaiter().GetResult();
        return page;
    }

    public void Dispose() => _document.Dispose();

    [LibraryImport("shlwapi.dll")]
    private static partial nint SHCreateMemStream(ReadOnlySpan<byte> data, uint length);

    [LibraryImport("shcore.dll")]
    private static partial int CreateRandomAccessStreamOverStream(nint stream, int options, in Guid iid, out nint made);
}

/// <summary>
/// Draws the pages of a PDF: a picture of one for the dialog, and Direct2D's drawing commands for the printer, so that text
/// and lines stay text and lines. On the processor (WARP), which every Windows has, draws the same everywhere and is never
/// taken away by a new graphics driver.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class PageDrawing : IDisposable
{
    /// <summary>The preview is drawn this much finer than the dialog's units, for a screen at any scale.</summary>
    private const float PreviewScale = 2f;
    private const float LargestPreview = 4096f;

    private readonly Com _direct3D, _dxgi, _pdf;
    private Com? _direct2D, _context;

    public PageDrawing()
    {
        const int warp = 5, sdk = 7;
        const uint bgra = 0x20;
        WinRt.Check(D3D11CreateDevice(0, warp, 0, bgra, 0, 0, sdk, out nint device, 0, 0), "D3D11CreateDevice");
        _direct3D = new(device);
        _dxgi = _direct3D.As(new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"));
        WinRt.Check(PdfCreateRenderer(_dxgi, out nint renderer), "PdfCreateRenderer");
        _pdf = new(renderer);
    }

    public void Dispose()
    {
        _context?.Dispose();
        _direct2D?.Dispose();
        _pdf.Dispose();
        _dxgi.Dispose();
        _direct3D.Dispose();
    }

    /// <summary>A page's picture, given to the dialog.</summary>
    /// <param name="preview">Its IPrintPreviewDxgiPackageTarget.</param>
    public void Preview(Com page, Com preview, uint number, float width, float height)
    {
        float scale = Math.Min(PreviewScale, LargestPreview / Math.Max(width, height));
        uint across = (uint)Math.Max(1f, MathF.Round(width * scale)), down = (uint)Math.Max(1f, MathF.Round(height * scale));
        using var surface = Surface(across, down);
        // The fourth is where on the surface, a POINT: its corner.
        var look = new PdfRenderParams { Width = across, Height = down, Red = 1f, Green = 1f, Blue = 1f, Alpha = 1f, IgnoreHighContrast = 1 };
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, long, PdfRenderParams*, int>)_pdf[3])(_pdf, page, surface, 0, &look),
            "IPdfRendererNative.RenderPageToSurface");
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, uint, nint, float, float, int>)preview[4])(preview, number, surface,
            96f * across / width, 96f * down / height), "IPrintPreviewDxgiPackageTarget.DrawPage");
    }

    private Com Surface(uint width, uint height)
    {
        var about = new Texture2DDescription
        {
            Width = width, Height = height, MipLevels = 1, ArraySize = 1, SampleCount = 1,
            Format = 87,            // DXGI_FORMAT_B8G8R8A8_UNORM
            BindFlags = 0x20 | 0x8, // D3D11_BIND_RENDER_TARGET, D3D11_BIND_SHADER_RESOURCE
        };
        nint texture;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, Texture2DDescription*, nint, nint*, int>)_direct3D[5])(_direct3D, &about, 0, &texture),
            "ID3D11Device.CreateTexture2D");
        using var made = new Com(texture);
        return made.As(new("cafcb56c-6ac3-4889-bf47-9e23bbd260ec"));
    }

    /// <summary>Sends pages to the printer.</summary>
    /// <param name="target">The print system's IPrintDocumentPackageTarget.</param>
    public void Print(PdfPages pages, IEnumerable<int> wanted, nint target, in PrintPageDescription sheet)
    {
        if (_context is null)
        {
            WinRt.Check(D2D1CreateFactory(1, new("bb12d362-daee-4b9a-aa1d-14ba401cfa1f"), 0, out nint made), "D2D1CreateFactory");
            using var factory = new Com(made);
            WinRt.Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)factory[17])(factory, _dxgi, &made), "ID2D1Factory1.CreateDevice");
            _direct2D = new(made);
            WinRt.Check(((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)_direct2D[4])(_direct2D, 0, &made), "ID2D1Device.CreateDeviceContext");
            _context = new(made);
        }

        const uint inProcess = 1;
        WinRt.Check(CoCreateInstance(new("cacaf262-9370-4615-a13b-9f5539da4c0a"), 0, inProcess, new("ec5ec8a9-c395-4314-9c77-54d7a935ff70"), out nint wic),
            "CoCreateInstance WICImagingFactory");
        using var images = new Com(wic);
        // What the printer's language has no words for is drawn as pixels: at the printer's own fineness, up to what an eye sees.
        var how = new PrintControlProperties { RasterDpi = Math.Clamp(Math.Min(sheet.DpiX, sheet.DpiY), 150, 300), ColorSpace = 1 };
        nint control;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, PrintControlProperties*, nint*, int>)_direct2D![5])(_direct2D, images, target, &how, &control),
            "ID2D1Device.CreatePrintControl");
        using var printer = new Com(control);
        foreach (int index in wanted)
        {
            using var page = pages.Page(index);
            using var commands = Commands(page);
            WinRt.Check(((delegate* unmanaged[Stdcall]<nint, nint, Size, nint, nint, nint, int>)printer[3])(printer, commands,
                new() { Width = sheet.Width, Height = sheet.Height }, 0, 0, 0), "ID2D1PrintControl.AddPage");
        }
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, int>)printer[4])(printer), "ID2D1PrintControl.Close");
    }

    private Com Commands(Com page)
    {
        var context = _context!;
        nint made;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)context[67])(context, &made), "ID2D1DeviceContext.CreateCommandList");
        var commands = new Com(made);
        ((delegate* unmanaged[Stdcall]<nint, nint, void>)context[74])(context, commands);   // SetTarget
        ((delegate* unmanaged[Stdcall]<nint, void>)context[48])(context);   // BeginDraw
        // At its own size, on white, which takes no ink. Nothing behind it would be a sheet of black at opacity 0 in the
        // print job, and a printer's driver can turn a page with anything see-through on it into pixels.
        var look = new PdfRenderParams { Red = 1f, Green = 1f, Blue = 1f, Alpha = 1f, IgnoreHighContrast = 1 };
        int drawn = ((delegate* unmanaged[Stdcall]<nint, nint, nint, PdfRenderParams*, int>)_pdf[4])(_pdf, page, context, &look);
        int ended = ((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)context[49])(context, 0, 0);   // EndDraw
        ((delegate* unmanaged[Stdcall]<nint, nint, void>)context[74])(context, 0);
        WinRt.Check(drawn, "IPdfRendererNative.RenderPageToDeviceContext");
        WinRt.Check(ended, "ID2D1DeviceContext.EndDraw");
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, int>)commands[5])(commands), "ID2D1CommandList.Close");
        return commands;
    }

    private struct Size { public float Width, Height; }

    /// <summary>PDF_RENDER_PARAMS: the part of the page, none for all of it; the size, none for the page's own; what is behind it.</summary>
    private struct PdfRenderParams
    {
        public float Left, Top, Right, Bottom;
        public uint Width, Height;
        public float Red, Green, Blue, Alpha;
        public byte IgnoreHighContrast;
    }

    /// <summary>D3D11_TEXTURE2D_DESC.</summary>
    private struct Texture2DDescription
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, Misc;
    }

    /// <summary>D2D1_PRINT_CONTROL_PROPERTIES.</summary>
    private struct PrintControlProperties
    {
        public int FontSubset;
        public float RasterDpi;
        public int ColorSpace;
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels, uint levelCount, uint sdk,
        out nint device, nint level, nint context);

    [LibraryImport("d2d1.dll")]
    private static partial int D2D1CreateFactory(int threading, in Guid iid, nint options, out nint factory);

    [LibraryImport("Windows.Data.Pdf.dll")]
    private static partial int PdfCreateRenderer(nint dxgiDevice, out nint renderer);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint made);
}
