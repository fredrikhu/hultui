using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HultUI.Core.Elements;
using HultUI.Core.Platform;
using HultUI.Core.Rendering;
using HultUI.Testing;
using SDL;
using Tmds.DBus.Protocol;
using Xunit;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>
/// The tray on Linux, against a panel of the test's own on a D-Bus daemon of its own: when there is one
/// (<see cref="LinuxTrayPanel"/>), and what SDL's icon tells it (<see cref="SdlTray"/>): the text, the
/// menu and its states, presses, and a panel that comes late or starts again. Linux only.
/// </summary>
[Collection(SdlDummyDriver.Collection)]
public sealed class LinuxTrayTests
{
    // SDL's D-Bus library reads its address from the C environment, once in a process and before any
    // test that starts SDL, so this suite's process has one bus for SDL, and never the person's.
    private static PrivateBus? s_bus;

    [ModuleInitializer]
    internal static void GiveSdlItsOwnBus()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        s_bus = bus;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => bus.Dispose();
        _ = setenv("DBUS_SESSION_BUS_ADDRESS", bus.Address, 1);
    }

    [DllImport("libc")]
    private static extern int setenv(string name, string value, int overwrite);

    // ── Whether there is a panel ──

    [Fact]
    public void WithoutABus_ThereIsNoPanel()
    {
        using var panel = new LinuxTrayPanel(() => { }, "");
        Assert.False(panel.IsThere);
        Assert.False(panel.Update().Changed);
    }

    [Fact]
    public void APanel_IsSeen_AsItComesAndGoes()
    {
        if (s_bus is not { } bus) return;
        using var called = new SemaphoreSlim(0);
        using var panel = new LinuxTrayPanel(() => called.Release(), bus.Address);
        Assert.False(panel.IsThere);   // GNOME: no watcher
        Assert.False(panel.Update().Changed);

        void Changes(bool to)
        {
            Assert.True(called.Wait(TimeSpan.FromSeconds(10)));
            Assert.True(panel.Update().Changed);
            Assert.Equal(to, panel.IsThere);
            Assert.False(panel.Update().Changed);
        }

        // A watcher with no panel yet, as while a session starts; then the panel.
        using (var watcher = new FakeWatcher(bus, host: false))
        {
            Assert.False(called.Wait(TimeSpan.FromMilliseconds(200)));
            watcher.SetHost(true);
            Changes(to: true);
            watcher.SetHost(false);
            Changes(to: false);
            watcher.SetHost(true);
            Changes(to: true);
        }
        Changes(to: false);   // it crashed

        using var another = new FakeWatcher(bus);
        Changes(to: true);
    }

    [Fact]
    public void APanelThatIsThereAlready_IsTheFirstAnswer_NotAChange()
    {
        if (s_bus is not { } bus) return;
        using var watcher = new FakeWatcher(bus);
        using var panel = new LinuxTrayPanel(() => { }, bus.Address, firstAnswer: TimeSpan.FromSeconds(10));
        Assert.True(panel.IsThere);
        Assert.False(panel.Update().Changed);
    }

    // ── The icon ──

    [Fact]
    public void TheIcon_TellsThePanelItsTextAndMenu_AndIsPressed()
    {
        if (s_bus is not { } bus) return;
        using var watcher = new FakeWatcher(bus);
        using var rig = new Rig(bus);
        rig.Source.Items =
        [
            new() { Label = "Open a_b" },
            new() { Label = "Off", IsDisabled = true },
            new() { Label = "Sound", IsChecked = true },
            new() { Label = "Mail", IsChecked = false },
            ContextMenuItem.Separator(),
            new() { Label = "Pause", Children = [new() { Label = "One hour" }, new() { Label = "A day", IsDisabled = true }] },
            new() { Label = "Åbn & luk" },
        ];
        rig.PumpUntil(() => rig.Platform.IsTraySupported);
        using var icon = rig.Create();
        rig.PumpUntilShown(watcher);

        var item = rig.Properties(watcher.Items[0]);
        Assert.Equal("Junction, 3 changes", item["ToolTip"].GetItem(2).GetString());
        Assert.Equal((64, 64), (item["IconPixmap"].GetItem(0).GetItem(0).GetInt32(), item["IconPixmap"].GetItem(0).GetItem(1).GetInt32()));

        // An underscore marks a letter in this protocol, and two are one.
        Assert.Equal("Open a__b | Off (off) | Sound (on) | Mail (not on) | --- | Pause [One hour | A day (off)] | Åbn & luk", rig.Menu(watcher.Items[0]).Text);

        rig.Press(watcher.Items[0], "Open a__b");
        rig.Press(watcher.Items[0], "One hour");
        rig.Press(watcher.Items[0], "Åbn & luk");
        Assert.Equal(["Open a_b", "One hour", "Åbn & luk"], rig.Source.Pressed);

        rig.Call(watcher.Items[0], "/StatusNotifierItem", "org.kde.StatusNotifierItem", "Activate", "ii", (ref w) => { w.WriteInt32(1); w.WriteInt32(1); });
        Assert.Equal(1, rig.Source.Activations);

        rig.Source.Tooltip = "Junction";
        icon.TooltipChanged();
        icon.PictureChanged();
        Assert.Equal("Junction", rig.Properties(watcher.Items[0])["ToolTip"].GetItem(2).GetString());
    }

    [Fact]
    public void TheMenu_IsTheAppsAsItOpens_AndTellsOnlyWhatChanged()
    {
        if (s_bus is not { } bus) return;
        using var watcher = new FakeWatcher(bus);
        using var rig = new Rig(bus);
        rig.Source.Items = [new() { Label = "3 changes", IsDisabled = true }, new() { Label = "Sound", IsChecked = true }, new() { Label = "Quit" }];
        using var icon = rig.Create();
        rig.PumpUntilShown(watcher);
        var name = watcher.Items[0];
        var first = rig.Menu(name);
        Assert.Equal("3 changes (off) | Sound (on) | Quit", first.Text);

        // Nothing new: nothing told, or a panel that asks again at each change would never stop.
        rig.Open(name);
        Assert.Equal(first.Revision, rig.Menu(name).Revision);

        // The same items, saying something else.
        rig.Source.Items = [new() { Label = "Commit" }, new() { Label = "Sound", IsChecked = false }, new() { Label = "Quit", IsDisabled = true }];
        rig.Open(name);
        var second = rig.Menu(name);
        Assert.Equal("Commit | Sound (not on) | Quit (off)", second.Text);
        Assert.Equal(first.Ids.Values, second.Ids.Values);

        // SDL turns a pressed box over by itself; the app has the last word.
        rig.Press(name, "Sound");
        Assert.Equal("Commit | Sound (on) | Quit (off)", rig.Menu(name).Text);
        rig.Open(name);
        Assert.Equal("Commit | Sound (not on) | Quit (off)", rig.Menu(name).Text);

        // Other items, then none, then some again.
        rig.Source.Items = [new() { Label = "More", Children = [new() { Label = "One" }, new() { Label = "Two" }] }, new() { Label = "Quit" }];
        rig.Open(name);
        Assert.Equal("More [One | Two] | Quit", rig.Menu(name).Text);
        rig.Source.Items = [new() { Label = "More", Children = [new() { Label = "Three" }] }, new() { Label = "Quit" }];
        rig.Open(name);
        Assert.Equal("More [Three] | Quit", rig.Menu(name).Text);
        rig.Source.Pressed.Clear();
        rig.Press(name, "Three");
        rig.Press(name, "Quit");
        Assert.Equal(["Three", "Quit"], rig.Source.Pressed);

        rig.Source.Items = [];
        rig.Open(name);
        icon.MenuChanged();
        rig.Source.Items = [new() { Label = "Back" }];
        icon.MenuChanged();
        Assert.Equal("Back", rig.Menu(name).Text);
        rig.Press(name, "Back");
        Assert.Equal("Back", rig.Source.Pressed[^1]);
    }

    [Fact]
    public void ThePanel_GetsTheIcon_WhenItStartsLate_AndWhenItStartsAgain()
    {
        if (s_bus is not { } bus) return;
        using var rig = new Rig(bus);
        rig.Source.Items = [new() { Label = "Quit" }];
        Assert.False(rig.Platform.IsTraySupported);
        var icon = rig.Create();
        rig.Pump(TimeSpan.FromMilliseconds(100));

        using (var late = new FakeWatcher(bus))
        {
            rig.PumpUntilShown(late);
            Assert.True(rig.Platform.IsTraySupported);
            Assert.Equal("Quit", rig.Menu(late.Items[0]).Text);
        }
        rig.PumpUntil(() => !rig.Platform.IsTraySupported);

        using var again = new FakeWatcher(bus);
        rig.PumpUntilShown(again);
        Assert.Equal("Quit", rig.Menu(again.Items[0]).Text);
        rig.Pump(TimeSpan.FromMilliseconds(50));
        Assert.Single(again.Items);   // once: not taken away and made again as the panel came

        icon.Dispose();
        rig.PumpUntil(() => !again.Has(again.Items[0]));
    }

    /// <summary>SDL asks the panel for itself as it makes an icon, and gives up after 300 ms: a desktop that was
    /// starting, or a busy build machine, lost the icon for good.</summary>
    [Fact]
    public void APanelTooBusyToAnswerSdl_GetsTheIconOnceItAnswers()
    {
        if (s_bus is not { } bus) return;
        using var watcher = new FakeWatcher(bus);
        using var rig = new Rig(bus);
        rig.Source.Items = [new() { Label = "Quit" }];
        rig.PumpUntil(() => rig.Platform.IsTraySupported);   // it answered us
        watcher.IsBusy = true;
        using var icon = rig.Create();
        rig.Platform.PumpEvents(null);
        Assert.Empty(watcher.Items);
        watcher.IsBusy = false;

        rig.PumpUntilShown(watcher);
        Assert.Equal("Quit", rig.Menu(watcher.Items[0]).Text);
        rig.Pump(TimeSpan.FromMilliseconds(100));
        Assert.Single(watcher.Items);
    }

    [Fact]
    public void ABusyPanelThatStartsAgain_GetsOneIcon()
    {
        if (s_bus is not { } bus) return;
        using var rig = new Rig(bus);
        ITrayIcon icon;
        using (var busy = new FakeWatcher(bus))
        {
            rig.PumpUntil(() => rig.Platform.IsTraySupported);
            busy.IsBusy = true;
            icon = rig.Create();
            rig.Platform.PumpEvents(null);
            Assert.Empty(busy.Items);
        }
        using var again = new FakeWatcher(bus);
        rig.PumpUntilShown(again);
        rig.Pump(TimeSpan.FromMilliseconds(600));   // the question about the busy one is answered by now
        Assert.Single(again.Items);
        icon.Dispose();
        rig.PumpUntil(() => !again.Has(again.Items[0]));   // and no second is left behind
    }

    [Fact]
    public void AnIconDisposedBeforeTheBusyPanelAnswers_IsNotMade()
    {
        if (s_bus is not { } bus) return;
        using var watcher = new FakeWatcher(bus);
        using var rig = new Rig(bus);
        rig.PumpUntil(() => rig.Platform.IsTraySupported);
        watcher.IsBusy = true;
        var icon = rig.Create();
        rig.Platform.PumpEvents(null);
        icon.Dispose();
        watcher.IsBusy = false;
        rig.Pump(TimeSpan.FromMilliseconds(600));
        Assert.Empty(watcher.Items);
    }

    [Fact]
    public void AnAppWithoutAPicture_HasAPlainOne()
    {
        if (s_bus is not { } bus) return;
        using var watcher = new FakeWatcher(bus);
        using var rig = new Rig(bus);
        rig.Source.HasPicture = false;
        using var icon = rig.Create();
        rig.PumpUntilShown(watcher);
        Assert.Equal(64, rig.Properties(watcher.Items[0])["IconPixmap"].GetItem(0).GetItem(0).GetInt32());
    }

    // ── The app's side ──

    private sealed class Source : ITrayIconSource
    {
        public IReadOnlyList<ContextMenuItem> Items = [];
        public readonly List<string> Pressed = [];
        public int Activations;
        public bool HasPicture = true;
        public string Tooltip { get; set; } = "Junction, 3 changes";
        public TrayPicture? Picture(int size) => HasPicture ? new TrayPicture(size, size, new byte[size * size * 4]) : null;
        public bool HasActivated => true;
        public bool HasMenu => true;
        public IReadOnlyList<ContextMenuItem> OpenMenu() => Items;
        public void Activate() => Activations++;
        public void Press(ContextMenuItem item) => Pressed.Add(item.Label);
    }

    private sealed record Shown(string Text, uint Revision, Dictionary<string, int> Ids);

    /// <summary>The SDL platform with one icon, and the panel's calls to it, answered as the platform pumps.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly DBusConnection _panel;
        public readonly Source Source = new();
        public readonly SdlWindowingPlatform Platform;

        public Rig(PrivateBus bus)
        {
            SDL_SetHint(SDL_HINT_VIDEO_DRIVER, "dummy");
            Platform = new SdlWindowingPlatform(RendererKind.Default) { TrayBus = bus.Address };
            _panel = new DBusConnection(bus.Address);
            Task.Run(async () => await _panel.ConnectAsync()).GetAwaiter().GetResult();
        }

        public ITrayIcon Create() => ((ITrayPlatform)Platform).CreateTrayIcon(Source);

        /// <summary>Until the icon is there, once.</summary>
        public void PumpUntilShown(FakeWatcher watcher) =>
            PumpUntil(() => watcher.Items.Count == 1, () => $"{watcher.Items.Count} icons; SDL's last error: {SDL_GetError()}");

        public void PumpUntil(Func<bool> done, Func<string>? state = null)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(10)) Assert.Fail($"not within 10 s. {state?.Invoke()}");
                Platform.PumpEvents(null);
                Thread.Sleep(1);
            }
        }

        public void Pump(TimeSpan time)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < time) Platform.PumpEvents(null);
        }

        // By reference: the writer is a struct, and a copy's writes are missing from the message's length.
        public delegate void Body(ref MessageWriter writer);

        private T Ask<T>(string name, string path, string @interface, string member, string? signature, Body? body, MessageValueReader<T> read)
        {
            var writer = _panel.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: name, path: path, @interface: @interface, member: member, signature: signature);
            body?.Invoke(ref writer);
            var message = writer.CreateMessage();
            writer.Dispose();
            var answer = Task.Run(() => _panel.CallMethodAsync(message, read));
            PumpUntil(() => answer.IsCompleted);
            return answer.GetAwaiter().GetResult();
        }

        public void Call(string name, string path, string @interface, string member, string signature, Body body) =>
            Ask(name, path, @interface, member, signature, body, static (_, _) => 0);

        public Dictionary<string, VariantValue> Properties(string name) =>
            Ask(name, "/StatusNotifierItem", "org.freedesktop.DBus.Properties", "GetAll", "s", (ref w) => w.WriteString("org.kde.StatusNotifierItem"),
                static (message, _) => message.GetBodyReader().ReadDictionaryOfStringToVariantValue());

        private string MenuPath(string name) => Properties(name)["Menu"].GetObjectPathAsString();

        public void Open(string name) =>
            Call(name, MenuPath(name), "com.canonical.dbusmenu", "AboutToShow", "i", (ref w) => w.WriteInt32(0));

        public void Press(string name, string label)
        {
            int id = Menu(name).Ids[label];
            Call(name, MenuPath(name), "com.canonical.dbusmenu", "Event", "isvu", (ref w) =>
            {
                w.WriteInt32(id);
                w.WriteString("clicked");
                w.WriteVariant("");
                w.WriteUInt32(0);
            });
        }

        public Shown Menu(string name) =>
            Ask(name, MenuPath(name), "com.canonical.dbusmenu", "GetLayout", "iias", (ref w) =>
            {
                w.WriteInt32(0);
                w.WriteInt32(-1);
                w.WriteArray(Array.Empty<string>());
            }, static (message, _) =>
            {
                var reader = message.GetBodyReader();
                uint revision = reader.ReadUInt32();
                reader.AlignStruct();
                reader.ReadInt32();
                reader.ReadDictionaryOfStringToVariantValue();
                var ids = new Dictionary<string, int>();
                return new Shown(string.Join(" | ", reader.ReadArrayOfVariantValue().Select(v => Describe(v, ids))), revision, ids);
            });

        private static string Describe(VariantValue node, Dictionary<string, int> ids)
        {
            var says = node.GetItem(1).GetDictionary<string, VariantValue>();
            if (says["type"].GetString() == "separator") return "---";
            var text = says["label"].GetString();
            ids[text] = node.GetItem(0).GetInt32();
            if (says["toggle-type"].GetString() == "checkmark") text += says["toggle-state"].GetInt32() == 1 ? " (on)" : " (not on)";
            if (!says["enabled"].GetBool()) text += " (off)";
            var children = node.GetItem(2);
            if (says["children-display"].GetString() == "submenu")
                text += $" [{string.Join(" | ", Enumerable.Range(0, children.Count).Select(i => Describe(children.GetItem(i), ids)))}]";
            return text;
        }

        public void Dispose()
        {
            _panel.Dispose();
            Platform.Dispose();
        }
    }

    /// <summary>The desktop's side: the watcher icons register with, and whether a panel shows them.
    /// Disposed, it leaves the bus, as one that crashed.</summary>
    private sealed class FakeWatcher : IPathMethodHandler, IDisposable
    {
        private readonly DBusConnection _connection;
        private readonly List<string> _items = [];
        private volatile bool _host;
        private readonly ManualResetEventSlim _free = new(true);

        /// <summary>It answers nothing until it is no longer busy.</summary>
        public bool IsBusy { set { if (value) _free.Reset(); else _free.Set(); } }

        public FakeWatcher(PrivateBus bus, bool host = true)
        {
            _host = host;
            _connection = new DBusConnection(bus.Address);
            Task.Run(async () =>
            {
                await _connection.ConnectAsync();
                _connection.AddMethodHandler(this);
                await _connection.RequestNameAsync(LinuxTrayPanel.Service);
            }).GetAwaiter().GetResult();
        }

        /// <summary>The bus names of the icons that registered.</summary>
        public IReadOnlyList<string> Items { get { lock (_items) return [.. _items]; } }

        public bool Has(string name) => Task.Run(() => _connection.ListServicesAsync()).GetAwaiter().GetResult().Contains(name);

        public void SetHost(bool host)
        {
            _host = host;
            using var writer = _connection.GetMessageWriter();
            writer.WriteSignalHeader(path: Path, @interface: LinuxTrayPanel.Service,
                member: host ? "StatusNotifierHostRegistered" : "StatusNotifierHostUnregistered");
            Assert.True(_connection.TrySendMessage(writer.CreateMessage()));
        }

        public string Path => LinuxTrayPanel.ObjectPath;
        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            switch (context.Request.MemberAsString)
            {
                case "RegisterStatusNotifierItem":
                    lock (_items) _items.Add(context.Request.GetBodyReader().ReadString());
                    using (var writer = context.CreateReplyWriter(null)) context.Reply(writer.CreateMessage());
                    break;
                case "Get":
                    _free.Wait();
                    using (var writer = context.CreateReplyWriter("v"))
                    {
                        writer.WriteVariant(_host);
                        context.Reply(writer.CreateMessage());
                    }
                    break;
                default:
                    context.ReplyUnknownMethodError();
                    break;
            }
            return default;
        }

        public void Dispose()
        {
            _connection.Dispose();
            _free.Set();
        }
    }
}
