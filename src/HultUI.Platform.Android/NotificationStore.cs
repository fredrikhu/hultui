using System.Text.Json;
using Android.Content;
using HultUI.Core.Localization;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;

namespace HultUI.Platform.Android;

/// <summary>
/// The scheduled notifications, on disk: <c>FilesDir/hultui/notifications.json</c>
/// (docs/design/NOTIFICATIONS.md §5.2), with their buttons (docs/design/NOTIFICATION-BUTTONS.md §5.4). Alarms vanish on reboot and force-stop; this list is what sets
/// them again, and what an alarm reads to post. Each entry carries the setup it was scheduled under, so
/// a receiver in a process the app never configured posts it as the app would.
/// </summary>
/// <remarks>Written whole, through a temporary file, on each change: a list of reminders is small.
/// Read with <see cref="Utf8JsonReader"/>'s document and written with <see cref="Utf8JsonWriter"/>, so
/// trimming keeps nothing it would need reflection for.</remarks>
internal static class NotificationStore
{
    private static readonly Lock s_gate = new();

    internal sealed record Entry(SystemNotification Notification, DateTimeOffset At, NotificationSetup Setup);

    public static void Put(Context context, Entry entry)
    {
        lock (s_gate)
        {
            var all = Read(context);
            all.RemoveAll(e => e.Notification.Tag == entry.Notification.Tag);
            all.Add(entry);
            Write(context, all);
        }
    }

    public static void Remove(Context context, string tag)
    {
        lock (s_gate)
        {
            var all = Read(context);
            if (all.RemoveAll(e => e.Notification.Tag == tag) > 0) Write(context, all);
        }
    }

    /// <summary>Removes the tag's entry and returns it: null if it was cancelled (or already shown).</summary>
    public static Entry? Take(Context context, string tag)
    {
        lock (s_gate)
        {
            var all = Read(context);
            var entry = all.Find(e => e.Notification.Tag == tag);
            if (entry is null) return null;
            all.Remove(entry);
            Write(context, all);
            return entry;
        }
    }

    public static IReadOnlyList<Entry> All(Context context)
    {
        lock (s_gate) return Read(context);
    }

    public static void Clear(Context context)
    {
        lock (s_gate) Write(context, []);
    }

    private static string PathOf(Context context) =>
        Path.Combine(context.FilesDir!.AbsolutePath, "hultui", "notifications.json");

    private static List<Entry> Read(Context context)
    {
        var path = PathOf(context);
        if (!File.Exists(path)) return [];
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var list = new List<Entry>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                string? Text(string name) => item.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                var setup = new NotificationSetup
                {
                    AppId = Text("appId") ?? context.PackageName!,
                    DisplayName = Text("displayName") ?? context.PackageName!,
                    ChannelName = Text("channel") ?? HultUIStrings.Current.NotificationChannel,
                    AndroidSmallIcon = Text("smallIcon"),
                    AccentColor = item.TryGetProperty("accent", out var a) && a.TryGetUInt32(out uint argb)
                        ? new Color((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24))
                        : null,
                };
                // An entry written before buttons existed has none.
                var buttons = new List<NotificationButton>();
                if (item.TryGetProperty("buttons", out var array) && array.ValueKind == JsonValueKind.Array)
                    foreach (var b in array.EnumerateArray())
                        buttons.Add(new(b.GetProperty("id").GetString()!, b.GetProperty("label").GetString()!)
                        {
                            OpensApp = b.TryGetProperty("opensApp", out var o) && o.ValueKind == JsonValueKind.True,
                            NeedsUnlock = b.TryGetProperty("needsUnlock", out var u) && u.ValueKind == JsonValueKind.True,
                        });
                list.Add(new(new(Text("tag")!, Text("title") ?? "", Text("body") ?? "") { Buttons = buttons },
                    DateTimeOffset.FromUnixTimeMilliseconds(item.GetProperty("at").GetInt64()), setup));
            }
            return list;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            // A damaged list loses the schedule, not the app.
            global::Android.Util.Log.Error("HultUI", "Notifications: the scheduled list could not be read: " + e.Message);
            return [];
        }
    }

    private static void Write(Context context, List<Entry> entries)
    {
        var path = PathOf(context);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartArray();
            foreach (var (notification, at, setup) in entries)
            {
                json.WriteStartObject();
                json.WriteString("tag", notification.Tag);
                json.WriteString("title", notification.Title);
                json.WriteString("body", notification.Body);
                json.WriteNumber("at", at.ToUnixTimeMilliseconds());
                json.WriteString("appId", setup.AppId);
                json.WriteString("displayName", setup.DisplayName);
                json.WriteString("channel", setup.ChannelName);
                if (setup.AndroidSmallIcon is { } icon) json.WriteString("smallIcon", icon);
                if (setup.AccentColor is { } c) json.WriteNumber("accent", (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B));
                if (notification.Buttons.Count > 0)
                {
                    json.WriteStartArray("buttons");
                    foreach (var button in notification.Buttons)
                    {
                        json.WriteStartObject();
                        json.WriteString("id", button.Id);
                        json.WriteString("label", button.Label);
                        json.WriteBoolean("opensApp", button.OpensApp);
                        json.WriteBoolean("needsUnlock", button.NeedsUnlock);
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                }
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, buffer.ToArray());
        File.Move(temporary, path, overwrite: true);
    }
}
