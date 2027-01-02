using System.Globalization;
using HultUI.Core.Primitives;
using HultUI.Core.Printing;
using Microsoft.Win32.SafeHandles;
using Tmds.DBus.Protocol;

namespace HultUI;

/// <summary>
/// The desktop's print dialog (<c>org.freedesktop.portal.Print</c>) on the session bus: GNOME's, Plasma's, or GTK's for
/// the others. The desktop has the printers, so HultUI needs no CUPS and no GTK, and it works in a Flatpak.
/// </summary>
/// <remarks>
/// <para><b>Two calls.</b> <c>PreparePrint</c> shows the dialog, and answers with what the user picked and a token.
/// <c>Print</c> then takes the pages, made for the paper picked, and the token in place of a second dialog. The
/// portal ends both when the caller leaves the bus, so the connection is kept in between.</para>
/// <para><b>What is left to the app.</b> Copies, both sides, the order and odd or even pages are for the desktop and
/// CUPS. A range of pages and the scale are not: GTK's and Plasma's portals hand the file to CUPS without them (read in
/// xdg-desktop-portal-gtk 1.15.1 and xdg-desktop-portal-kde 5.27.11), so the pages are made so.</para>
/// </remarks>
/// <param name="parent">The window, as the portal names one: <c>x11:</c> or <c>wayland:</c> and a handle, or empty.</param>
/// <param name="busAddress">The bus to use: null for the session bus, empty for none.</param>
internal sealed class LinuxPrinting(Func<string> parent, string? busAddress = null) : IPrinting
{
    internal const string Service = "org.freedesktop.portal.Desktop";
    internal const string ObjectPath = "/org/freedesktop/portal/desktop";
    internal const string Interface = "org.freedesktop.portal.Print";
    internal const string RequestInterface = "org.freedesktop.portal.Request";

    /// <summary>The most the first <see cref="IsAvailable"/> waits for the portal.</summary>
    internal TimeSpan FirstAnswer = TimeSpan.FromMilliseconds(250);

    private readonly string? _address = (busAddress ?? DBusAddress.Session) is { Length: > 0 } address ? address : null;
    private Task<bool>? _there;

    public bool IsAvailable
    {
        get
        {
            if (_address is null) return false;
            if (_there is null)
            {
                _there = Task.Run(AskAsync);
                _there.Wait(FirstAnswer);
            }
            // Still starting: most likely there is one, and Print says so if not.
            return !_there.IsCompleted || _there.Result;
        }
    }

    private async Task<bool> AskAsync()
    {
        try
        {
            using var connection = new DBusConnection(_address!);
            await connection.ConnectAsync();
            await Version(connection);
            return true;
        }
        catch (Exception)
        {
            return false;   // no bus, no portal, or none of its dialogs is for printing
        }
    }

    /// <summary>The interface's version: an error where there is none. It starts the portal.</summary>
    private static Task<uint> Version(DBusConnection connection)
    {
        return connection.CallMethodAsync(Message(), static (Message message, object? _) => message.GetBodyReader().ReadVariantValue().GetUInt32(), null);

        MessageBuffer Message()
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: "org.freedesktop.DBus.Properties",
                member: "Get", signature: "ss", flags: MessageFlags.None);
            writer.WriteString(Interface);
            writer.WriteString("version");
            return writer.CreateMessage();
        }
    }

    public Task<bool> Print(PrintJob job, CancellationToken closed)
    {
        string window = parent();
        return Task.Run(() => PrintAsync(job, window, closed));
    }

    private async Task<bool> PrintAsync(PrintJob job, string window, CancellationToken closed)
    {
        using var connection = new DBusConnection(_address!);
        await connection.ConnectAsync();
        try
        {
            await Version(connection);
        }
        catch (DBusErrorReplyException e)
        {
            throw new NotSupportedException("The desktop portal has no print dialog (Window.CanPrint).", e);
        }

        // 1 is cancelled, and 2 is any other way the dialog ended: GTK's answers that for its close button.
        var (answer, results) = await Request(connection, closed, token => PrepareMessage(connection, job, window, token));
        if (answer != 0) return false;

        var (paper, unprintable, wanted) = Picked(job.Pages,
            Dictionary(results, "settings"), Dictionary(results, "page-setup"));
        var pages = await job.MakePages(paper, unprintable, wanted);
        if (pages.Count == 0) return false;   // a range of pages that are not there

        uint picked = results.TryGetValue("token", out var value) ? value.GetUInt32() : 0;
        using var file = Spool(pages.Pdf);
        (answer, _) = await Request(connection, closed, token => PrintMessage(connection, job, window, file, picked, token));
        // Plasma 5's portal answers 1 for a job that lpr took.
        if (answer > 1) throw new IOException("The desktop could not print the pages.");
        return true;
    }

    private static Dictionary<string, VariantValue> Dictionary(Dictionary<string, VariantValue> results, string key) =>
        results.TryGetValue(key, out var value) ? value.GetDictionary<string, VariantValue>() : [];

    /// <summary>
    /// Makes a call the portal answers later: with a signal from an object of its own, which the caller names by a token so as
    /// to listen before it calls.
    /// </summary>
    private static async Task<(uint Answer, Dictionary<string, VariantValue> Results)> Request(DBusConnection connection,
        CancellationToken closed, Func<string, MessageBuffer> call)
    {
        string token = "hultui" + Guid.NewGuid().ToString("N");
        string path = $"{ObjectPath}/request/{connection.UniqueName![1..].Replace('.', '_')}/{token}";
        var answered = new TaskCompletionSource<(uint, Dictionary<string, VariantValue>)>(TaskCreationOptions.RunContinuationsAsynchronously);
        // The portal going, or the bus, is an answer too: there is no other.
        using var watch = await connection.WatchSignalAsync(Service, path, RequestInterface, "Response",
            static (Message message, object? _) =>
            {
                var reader = message.GetBodyReader();
                return (reader.ReadUInt32(), reader.ReadDictionaryOfStringToVariantValue());
            },
            notification =>
            {
                if (notification.HasValue) answered.TrySetResult(notification.Value);
                else if (notification.Exception is { } e) answered.TrySetException(e);
            }, ObserverFlags.EmitOnConnectionClosed | ObserverFlags.EmitOnOwnerChanged);

        await connection.CallMethodAsync(call(token));
        using (closed.Register(() =>
               {
                   connection.TrySendMessage(CloseMessage(connection, path));
                   answered.TrySetCanceled(closed);
               }))
            return await answered.Task;
    }

    private static MessageBuffer CloseMessage(DBusConnection connection, string path)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Service, path: path, @interface: RequestInterface, member: "Close",
            flags: MessageFlags.NoReplyExpected);
        return writer.CreateMessage();
    }

    private static MessageBuffer PrepareMessage(DBusConnection connection, PrintJob job, string window, string token)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: Interface,
            member: "PreparePrint", signature: "ssa{sv}a{sv}a{sv}", flags: MessageFlags.None);
        writer.WriteString(window);
        writer.WriteString(job.Title);
        string orientation = job.Pages.Landscape ? "landscape" : "portrait";
        writer.WriteDictionary(new Dictionary<string, VariantValue> { ["orientation"] = orientation });
        writer.WriteDictionary(PageSetupOf(job.Pages, orientation));
        writer.WriteDictionary(new Dictionary<string, VariantValue> { ["handle_token"] = token, ["modal"] = true });
        return writer.CreateMessage();
    }

    /// <summary>What the dialog starts with. Without a paper it is the desktop's, with these margins.</summary>
    private static Dictionary<string, VariantValue> PageSetupOf(PageSetup pages, string orientation)
    {
        static double Mm(float units) => Math.Round(units / PaperSize.UnitsPerMillimeter, 2);
        var setup = new Dictionary<string, VariantValue>
        {
            ["MarginTop"] = Mm(pages.Margins.Top), ["MarginBottom"] = Mm(pages.Margins.Bottom),
            ["MarginLeft"] = Mm(pages.Margins.Left), ["MarginRight"] = Mm(pages.Margins.Right),
            ["Orientation"] = orientation,
        };
        if (pages.Paper is { } paper)
        {
            (setup["Width"], setup["Height"]) = (Mm(paper.Width), Mm(paper.Height));
            // The names printers' own descriptions have for them, by which the dialog finds it in its list.
            string? known = paper == PaperSize.A4 ? "A4" : paper == PaperSize.Letter ? "Letter" : paper == PaperSize.A3 ? "A3"
                : paper == PaperSize.A5 ? "A5" : paper == PaperSize.Legal ? "Legal" : paper == PaperSize.Tabloid ? "Tabloid" : null;
            if (known is not null) setup["PPDName"] = known;
            string name = known ?? string.Create(CultureInfo.InvariantCulture, $"{Mm(paper.Width)} × {Mm(paper.Height)} mm");
            setup["Name"] = name;
            setup["DisplayName"] = name;
        }
        return setup;
    }

    private static MessageBuffer PrintMessage(DBusConnection connection, PrintJob job, string window, SafeFileHandle file, uint picked, string token)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: Interface,
            member: "Print", signature: "ssha{sv}", flags: MessageFlags.None);
        writer.WriteString(window);
        writer.WriteString(job.Title);
        writer.WriteHandle(file);
        writer.WriteDictionary(new Dictionary<string, VariantValue> { ["handle_token"] = token, ["token"] = picked });
        return writer.CreateMessage();
    }

    /// <summary>What the user picked, from the portal's words for it: millimetres, the paper upright.</summary>
    internal static (PaperSize Paper, Thickness Unprintable, PagesWanted Wanted) Picked(PageSetup asked,
        Dictionary<string, VariantValue> settings, Dictionary<string, VariantValue> page)
    {
        float Units(string key) => page.TryGetValue(key, out var v) && v.Type == VariantValueType.Double
            ? (float)v.GetDouble() * PaperSize.UnitsPerMillimeter : 0f;
        string? Text(Dictionary<string, VariantValue> from, string key) =>
            from.TryGetValue(key, out var v) && v.Type == VariantValueType.String ? v.GetString() : null;

        var paper = Units("Width") is > 0f and var width && Units("Height") is > 0f and var height
            ? new PaperSize(width, height) : asked.Paper ?? PaperSize.Local;
        // "landscape" and "reverse-landscape"; the same pages, fed the other way round.
        bool landscape = (Text(page, "Orientation") ?? Text(settings, "orientation"))?.Contains("landscape", StringComparison.Ordinal) ?? asked.Landscape;
        if (landscape) paper = new(paper.Height, paper.Width);

        float scale = float.TryParse(Text(settings, "scale"), NumberStyles.Float, CultureInfo.InvariantCulture, out float percent) && percent > 0f
            ? percent / 100f : 1f;
        var ranges = Text(settings, "print-pages") == "ranges" ? Ranges(Text(settings, "page-ranges")) : null;
        return (paper, new(Units("MarginTop"), Units("MarginRight"), Units("MarginBottom"), Units("MarginLeft")), new(scale, ranges));
    }

    /// <summary>"0-2,4,9-11": pages from 0.</summary>
    private static List<(int, int)>? Ranges(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var ranges = new List<(int, int)>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = part.IndexOf('-');
            if (!int.TryParse(dash < 0 ? part : part[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out int first)) continue;
            int last = dash < 0 ? first : int.TryParse(part[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int to) ? to : int.MaxValue;
            ranges.Add((first, last));
        }
        return ranges;
    }

    /// <summary>The pages as an open file, which has no name by the time this answers, that only the user could read.</summary>
    private static SafeFileHandle Spool(byte[] pdf)
    {
        string path = Path.Combine(Path.GetTempPath(), $"hultui-print-{Guid.NewGuid():N}.pdf");
        try
        {
            using (var file = new FileStream(path, new FileStreamOptions
                   {
                       Mode = FileMode.CreateNew, Access = FileAccess.Write,
                       UnixCreateMode = OperatingSystem.IsWindows() ? null : UnixFileMode.UserRead | UnixFileMode.UserWrite,
                   }))
                file.Write(pdf);
            // Opened anew: the portal reads from where the file stands.
            return File.OpenHandle(path);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
