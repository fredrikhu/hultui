using HultUI.Core.Primitives;
using HultUI.Core.Printing;
using HultUI.Testing;
using Tmds.DBus.Protocol;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Printing on Linux against a desktop portal of the test's own, on a D-Bus daemon of its own: what the dialog is asked,
/// how its answer is read, and that the pages reach it. Linux only (it needs dbus-daemon); the reading of the answer
/// everywhere.
/// </summary>
public sealed class LinuxPrintingTests
{
    private static readonly PageSetup Pages = new() { Margins = new Thickness(96) };

    /// <summary>A job whose pages say what they were made for.</summary>
    private sealed class Asked
    {
        public readonly List<(PageSetup Setup, PagesWanted Wanted)> Made = [];
        public int Count = 3;

        public PrintJob Job(PageSetup? pages = null) => new("Invoices", pages ?? Pages, (setup, wanted) =>
        {
            lock (Made) Made.Add((setup, wanted));
            return Task.FromResult(new PrintedPages("%PDF pages"u8.ToArray(), Count));
        });
    }

    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task TheDialog_IsOverTheWindow_AndThePages_AreForThePaperPicked()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var portal = bus.Serve(LinuxPrinting.Service, new FakePortal
        {
            Settings = { ["n-copies"] = "2", ["print-pages"] = "ranges", ["page-ranges"] = "0-1,4", ["scale"] = "50" },
            Page = { ["Width"] = 210d, ["Height"] = 297d, ["Orientation"] = "landscape", ["MarginTop"] = 50.8, ["MarginLeft"] = 5d },
        });
        var printing = new LinuxPrinting(() => "x11:2a", bus.Address) { FirstAnswer = Long };
        var asked = new Asked();

        Assert.True(printing.IsAvailable);
        Assert.True(await printing.Print(asked.Job(), default).WaitAsync(Long));

        var (setup, wanted) = Assert.Single(asked.Made);
        Assert.Equal(new PaperSize(PaperSize.A4.Height, PaperSize.A4.Width), setup.Paper);
        Assert.False(setup.Landscape);
        // 50.8 mm is two inches; the left one is no less than the app's.
        Assert.Equal(new Thickness(192, 96, 96, 96), setup.Margins);
        Assert.Equal(0.5f, wanted.Scale);
        Assert.Equal([true, true, false, false, true, false], Enumerable.Range(0, 6).Select(wanted.Has));

        Assert.Equal(["PreparePrint x11:2a Invoices", "Print x11:2a Invoices"], portal.Calls);
        Assert.Equal(25.4, portal.AskedPage["MarginBottom"].GetDouble(), 3);
        Assert.Equal("portrait", portal.AskedPage["Orientation"].GetString());
        Assert.False(portal.AskedPage.ContainsKey("Width"));   // the desktop's own
        Assert.Equal("%PDF pages", portal.Printed);
        Assert.Equal(77u, portal.PrintedWith);
    }

    [Fact]
    public async Task ThePaperAskedFor_IsNamedAsPrintersNameIt()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var portal = bus.Serve(LinuxPrinting.Service, new FakePortal());
        var printing = new LinuxPrinting(() => "", bus.Address);
        var asked = new Asked();

        Assert.True(await printing.Print(asked.Job(Pages with { Paper = PaperSize.Letter, Landscape = true }), default).WaitAsync(Long));
        Assert.Equal("Letter", portal.AskedPage["PPDName"].GetString());
        Assert.Equal(215.9, portal.AskedPage["Width"].GetDouble(), 3);
        Assert.Equal("landscape", portal.AskedPage["Orientation"].GetString());
        // It answered with nothing: what was asked for it is.
        Assert.Equal(new PaperSize(1056, 816), asked.Made.Single().Setup.Paper);

        await printing.Print(asked.Job(Pages with { Paper = PaperSize.FromMillimeters(100, 150) }), default).WaitAsync(Long);
        Assert.False(portal.AskedPage.ContainsKey("PPDName"));
        Assert.Equal("100 × 150 mm", portal.AskedPage["Name"].GetString());
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(2u)]
    public async Task ADialogThatIsClosed_PrintsNothing(uint answer)
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var portal = bus.Serve(LinuxPrinting.Service, new FakePortal { DialogAnswer = answer });
        var asked = new Asked();
        Assert.False(await new LinuxPrinting(() => "", bus.Address).Print(asked.Job(), default).WaitAsync(Long));
        Assert.Empty(asked.Made);
        Assert.Single(portal.Calls);
    }

    [Fact]
    public async Task PagesThatAreNotThere_AreNotPrinted_AndAPrinterThatFails_IsAnError()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var portal = bus.Serve(LinuxPrinting.Service, new FakePortal { PrintAnswer = 2 });
        var printing = new LinuxPrinting(() => "", bus.Address);
        await Assert.ThrowsAsync<InvalidOperationException>(() => printing.Print(new Asked { Count = 0 }.Job(), default).WaitAsync(Long));
        Assert.Single(portal.Calls);
        await Assert.ThrowsAsync<IOException>(() => printing.Print(new Asked().Job(), default).WaitAsync(Long));
    }

    [Fact]
    public async Task AWindowThatCloses_ClosesTheDialog()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var portal = bus.Serve(LinuxPrinting.Service, new FakePortal { DialogAnswer = null });
        using var closed = new CancellationTokenSource();
        var print = new LinuxPrinting(() => "", bus.Address).Print(new Asked().Job(), closed.Token);
        await portal.DialogOpen.WaitAsync(Long);
        closed.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => print.WaitAsync(Long));
        await portal.DialogClosed.WaitAsync(Long);
    }

    [Fact]
    public async Task WithoutAPortal_ThereIsNoPrinting()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        Assert.False(new LinuxPrinting(() => "", "").IsAvailable);
        var printing = new LinuxPrinting(() => "", bus.Address) { FirstAnswer = Long };
        Assert.False(printing.IsAvailable);
        await Assert.ThrowsAsync<NotSupportedException>(() => printing.Print(new Asked().Job(), default).WaitAsync(Long));

        // A portal none of whose dialogs is for printing.
        bus.Serve(LinuxPrinting.Service, new FakePortal { HasPrint = false });
        printing = new LinuxPrinting(() => "", bus.Address) { FirstAnswer = Long };
        Assert.False(printing.IsAvailable);
    }

    private sealed class FakePortal : IPathMethodHandler
    {
        private readonly TaskCompletionSource _open = new(), _closed = new();

        public bool HasPrint { get; init; } = true;
        /// <summary>Null leaves the dialog open.</summary>
        public uint? DialogAnswer { get; init; } = 0;
        public uint PrintAnswer { get; init; }
        public Dictionary<string, VariantValue> Settings { get; } = [];
        public Dictionary<string, VariantValue> Page { get; } = [];

        // Read by the test after the answer that follows them.
        public readonly List<string> Calls = [];
        public Dictionary<string, VariantValue> AskedPage = [];
        public string? Printed;
        public uint PrintedWith;
        public Task DialogOpen => _open.Task;
        public Task DialogClosed => _closed.Task;

        public string Path => LinuxPrinting.ObjectPath;
        public bool HandlesChildPaths => true;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            var request = context.Request;
            var reader = request.GetBodyReader();
            switch (request.MemberAsString)
            {
                case "Get" when HasPrint:
                {
                    using var writer = context.CreateReplyWriter("v");
                    writer.WriteVariant(2u);
                    context.Reply(writer.CreateMessage());
                    break;
                }
                case "PreparePrint":
                {
                    Calls.Add($"PreparePrint {reader.ReadString()} {reader.ReadString()}");
                    reader.ReadDictionaryOfStringToVariantValue();
                    AskedPage = reader.ReadDictionaryOfStringToVariantValue();
                    Answer(context, reader.ReadDictionaryOfStringToVariantValue(), DialogAnswer, new()
                    {
                        ["settings"] = Variant(Settings), ["page-setup"] = Variant(Page), ["token"] = 77u,
                    });
                    _open.TrySetResult();
                    break;
                }
                case "Print":
                {
                    Calls.Add($"Print {reader.ReadString()} {reader.ReadString()}");
                    using (var file = new FileStream(reader.ReadHandle<Microsoft.Win32.SafeHandles.SafeFileHandle>()!, FileAccess.Read))
                        Printed = new StreamReader(file).ReadToEnd();
                    var options = reader.ReadDictionaryOfStringToVariantValue();
                    PrintedWith = options["token"].GetUInt32();
                    Answer(context, options, PrintAnswer, []);
                    break;
                }
                case "Close" when request.InterfaceAsString == LinuxPrinting.RequestInterface:
                    _closed.TrySetResult();
                    break;
                default:
                    context.ReplyUnknownMethodError();
                    break;
            }
            return default;
        }

        private static VariantValue Variant(Dictionary<string, VariantValue> values)
        {
            var dict = new Dict<string, VariantValue>();
            foreach (var (key, value) in values) dict.Add(key, value);
            return dict.AsVariantValue();
        }

        /// <summary>The signal first, as a portal that is quick can: the caller listens before it calls.</summary>
        private static void Answer(MethodContext context, Dictionary<string, VariantValue> options, uint? answer,
            Dictionary<string, VariantValue> results)
        {
            string caller = context.Request.SenderAsString!;
            string path = $"{LinuxPrinting.ObjectPath}/request/{caller[1..].Replace('.', '_')}/{options["handle_token"].GetString()}";
            if (answer is { } code)
            {
                using var signal = context.Connection.GetMessageWriter();
                signal.WriteSignalHeader(caller, path, LinuxPrinting.RequestInterface, "Response", "ua{sv}");
                signal.WriteUInt32(code);
                signal.WriteDictionary(results);
                context.Connection.TrySendMessage(signal.CreateMessage());
            }
            using var writer = context.CreateReplyWriter("o");
            writer.WriteObjectPath(path);
            context.Reply(writer.CreateMessage());
        }
    }
}
