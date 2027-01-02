using System.Diagnostics;
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Log = Android.Util.Log;
// Android's implicit usings bring Android.App and Android.Widget, which clash with these.
using Application = HultUI.Application;
using ScrollView = HultUI.Core.Builders.ScrollView;

namespace AndroidHello;

/// <summary>
/// The spike's app: a counter button, a text field, a paragraph that has to wrap (ICU's line
/// breaker), and a long scroll view. Everything it learns goes to logcat under the tag
/// <see cref="Tag"/>, and HultUI's start-up trace goes to files/startup.txt in the app's folder.
/// </summary>
internal static class HelloApp
{
    public const string Tag = "HultUISpike";

    /// <summary>HULTUI_RENDERER for this run (an intent extra), or null for the default.</summary>
    public static string? Renderer;

    /// <summary>Whether to rebind the GL context on returning to the foreground.</summary>
    public static bool Rebind = true;

    /// <summary>Milliseconds after returning to the foreground to draw again; 0 for never.</summary>
    public static int RedrawAfterMs;

    /// <summary>SDL_HINT_ANDROID_BLOCK_ON_PAUSE; false keeps the UI thread running in the background.</summary>
    public static bool BlockOnPause = true;

    /// <summary>The 1 s ticker. Off for the redraw checks: its frame each second would hide a lost one.</summary>
    public static bool Ticker = true;

    /// <summary>Which app to run: null for this one, "fluent" for the Fluent sample's UI.</summary>
    public static string? Sample;

    /// <summary>The video sample's file (<c>-e file</c>).</summary>
    public static string? VideoFile;

    /// <summary>The notifications sample's calls to make before it shows (NotificationsDemo.Run's words,
    /// "schedule later 60 show now"): <c>-e sample notifications -e run "..."</c>.</summary>
    public static string? RunWords;

    /// <summary>The notifications sample asks for the permission once its window is up
    /// (<c>-e ask 1</c>), and logs the answer as "notifications: asked, …".</summary>
    public static bool AskOnStart;

    /// <summary>
    /// The Keystore store behind CredentialStore.Default, on the device: a round trip, a delete,
    /// and an entry kept across launches (written on the first run, read back on the next). Each
    /// result goes to logcat as "credentials: …"; the app then ends.
    /// </summary>
    private static void TestCredentials()
    {
        var store = HultUI.CredentialStore.Default;
        Info($"credentials: store {store.GetType().Name}");
        bool wrote = store.Write("spike|server", "token", "s3cret-ÅÄÖ-✓");
        string? read = store.Read("spike|server", "token");
        Info($"credentials: write {wrote}, read back {(read == "s3cret-ÅÄÖ-✓" ? "same" : $"DIFFERENT ({read})")}");
        bool deleted = store.Delete("spike|server", "token");
        Info($"credentials: delete {deleted}, read after delete {(store.Read("spike|server", "token") is null ? "null" : "STILL THERE")}");
        string? kept = store.Read("spike|kept", "token");
        Info($"credentials: kept from an earlier launch: {kept ?? "(none yet)"}");
        store.Write("spike|kept", "token", "kept since " + DateTime.UtcNow.ToString("O"));
        string files = Android.App.Application.Context.FilesDir!.AbsolutePath;
        string stored = File.Exists(Path.Combine(files, "hultui-credentials"))
            ? File.ReadAllText(Path.Combine(files, "hultui-credentials")) : "";
        Info($"credentials: the file holds the secret in the clear: {stored.Contains("kept since")}");
    }

    /// <summary>The Fluent sample, unchanged, as samples/HultUI.Samples.Fluent/Program.cs runs it.</summary>
    /// <summary>
    /// Plan 20 phase 6's second check (scripts/talkback-check.ps1 -Sample a11y): a text area to read by
    /// character, word and line; a button whose long press opens a context menu and a dialog to dismiss;
    /// and a list of 3,000 items, which the tree serves on demand.
    /// </summary>
    private static void RunA11y(Stopwatch clock)
    {
        using var app = new Application("HultUI a11y", 400, 800);
        var window = app.PrimaryWindow;
        var area = TextArea.New("alpha bravo charlie\nsecond line here").Height(96f).FlexShrink(0);
        area.AccessibleName = "Notes";
        area.Select(0, 0);
        // A one-line field, which offers its text to a reader too (TALKBACK.md §10).
        var field = TextInput.New("delta echo").FlexShrink(0);
        field.AccessibleName = "Title";
        var menuButton = Box.New().Padding(new Thickness(12, 20, 12, 20)).Background(Color.FromHex("#4F46E5"))
            .CornerRadius(10f).TextColor(Color.White).FlexShrink(0).Children(Text.New("Options").FontSize(18f));
        menuButton.Role = HultUI.Core.Accessibility.AccessibilityRole.Button;
        HultUI.Core.Elements.ContextMenuItem[] menu =
        [
            new() { Label = "Rename", Action = () => Info("menu: rename") },
            new() { Label = "Delete", Action = () => Info("menu: delete") },
        ];
        menuButton.ContextMenu(() =>
        {
            Info("menu: opening");
            return menu;
        });
        menuButton.OnClick(e =>
        {
            Info("dialog: open");
            _ = HultUI.Core.Dialogs.Dialog.Confirm(window, "Delete the file?", "It cannot be undone.")
                .ContinueWith(t => Info($"dialog: closed {t.Result}"), TaskScheduler.FromCurrentSynchronizationContext());
        });
        var items = Enumerable.Range(0, 3000).Select(i => $"Item {i}").ToList();
        var list = HultUI.Core.Elements.VirtualListElement<string>.New().ItemHeight(48f).FlexGrow(1)
            // The theme's text colour: white was invisible on the light page (a Galaxy S25).
            .RenderWith(t => Flex.Row().Padding(new Thickness(12, 16, 12, 16)).Children(Text.New(t).FontSize(16f)))
            .Items(items);
        list.OnItemActivate = item => Info($"activated {item}");
        var root = Flex.Column(gap: 12).Padding(16).Children(
            Text.New("Accessibility check").FontSize(24f).FontWeight(FontWeight.Bold).FlexShrink(0),
            area, field, menuButton, list);
        // Where touches land: TalkBack passes a double tap held through as a press at its focus.
        root.OnPointerDown(e => Info($"press {e.PointerType} at {e.Position.X:0},{e.Position.Y:0}"));
        menuButton.OnPointerDown(_ => Info("press on Options"));
        app.SetRoot(root);
        using var report = new Timer(_ => Application.InvokeOnMainThread(() =>
            Info($"geometry area {Dims(area.WindowBorderBox)} button {Dims(menuButton.WindowBorderBox)} list {Dims(list.WindowBorderBox)}")),
            null, 2000, Timeout.Infinite);
        using var caret = new Timer(_ => Application.InvokeOnMainThread(() =>
            Info($"caret {area.CursorPosition} selection {area.SelectionStart}..{area.SelectionEnd} field caret {field.CursorPosition}")), null, 3000, 1000);
        Info($"a11y sample made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    /// <summary>
    /// Plan 25 step 1.5b (scripts/talkback-fields-check.ps1): a form's fields. One with a label, required, that
    /// turns wrong when a letter is typed in it; and a required check box that is wrong until it is checked.
    /// </summary>
    private static void RunFields(Stopwatch clock)
    {
        using var app = new Application("HultUI fields", 400, 800);
        var age = new HultUI.Core.Reactivity.Ref<HultUI.Core.Elements.TextInputElement>();
        var field = TextInput.New("").FlexShrink(0).AccessibleRequired();
        field.AccessibleDescription = "In years.";
        field.OnTextChanged(v =>
        {
            field.AccessibleError = v.All(char.IsAsciiDigit) ? null : "Enter only digits.";
            Info($"field: {v}, error {field.AccessibleError ?? "none"}");
        });
        field.WithRef(age);
        var terms = Checkbox.New(false, "Terms").AccessibleRequired().AccessibleError("Accept the terms.");
        terms.OnCheckedChanged(on => terms.AccessibleError = on ? null : "Accept the terms.");
        app.SetRoot(Flex.Column(gap: 12).Padding(16).Children(
            Text.New("A form").FontSize(24f).FontWeight(FontWeight.Bold).FlexShrink(0),
            Text.New("Age").LabelFor(age), field, terms));
        Info($"fields sample made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    /// <summary>
    /// Plan 25 step 2.3 (scripts/talkback-links-check.ps1): a label with two links, the second of which wraps.
    /// </summary>
    private static void RunLinks(Stopwatch clock)
    {
        using var app = new Application("HultUI links", 400, 800);
        const string text = "You accept the terms of use, and what we wrote in the privacy policy, by signing up.";
        HultUI.Core.Elements.TextLink To(string words) => new(text.IndexOf(words, StringComparison.Ordinal), words.Length, words);
        var label = Text.New(text).FontSize(22f).Links([To("terms of use"), To("what we wrote in the privacy policy")],
            words => Info($"opened {words}"));
        app.SetRoot(Flex.Column(gap: 24).Padding(16).Children(
            Text.New("Links").FontSize(24f).FontWeight(FontWeight.Bold).FlexShrink(0), label, HultUI.Core.Builders.Button.New("Next")));
        Info($"links sample made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    /// <summary>
    /// Plan 25 step 3.4 (scripts/talkback-language-check.ps1): an app in English with a text and a field in
    /// French, and a field that says nothing of what is in it.
    /// </summary>
    private static void RunLanguage(Stopwatch clock)
    {
        using var app = new Application("HultUI language", 400, 800);
        HultUI.Core.Localization.Strings.Language = "en";
        app.SetRoot(Flex.Column(gap: 24).Padding(16).Children(
            Text.New("Reports").FontSize(24f).FlexShrink(0),
            Text.New("Tout est bien").FontSize(24f).FlexShrink(0).Language("fr"),
            TextInput.New("Bonne nuit").FlexShrink(0).Language("fr"),
            TextInput.New("God natt").FlexShrink(0)));
        Info($"language sample made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    /// <summary>
    /// Plan 25 step 3.2 (scripts/talkback-table-check.ps1): a table of 40 rows, or of 3,000 (`table-long`), whose
    /// rows the bridge serves on demand. A press on a row chooses it, and so do the arrow keys, Home and End; a
    /// press on a header sorts.
    /// </summary>
    private static void RunTable(Stopwatch clock, int count)
    {
        using var app = new Application("HultUI table", 400, 800);
        app.SetRoot(new TablePage(count).Mount());
        Info($"table sample of {count} rows made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    private sealed class TablePage : HultUI.Core.Components.Component
    {
        private sealed record Row(string Name, int Kilobytes, string Kind);
        private readonly Row[] _rows;
        private readonly TableView<Row> _table;
        private readonly HultUI.Core.Reactivity.Ref<HultUI.Core.Elements.VirtualListElement<Row>> _list = new();
        private Row? _chosen;

        public TablePage(int count)
        {
            _rows = [.. Enumerable.Range(1, count).Select(i => new Row($"File {i}", i * 7 % 100 + 1, i % 3 == 0 ? "Picture" : "Text"))];
            _table = new(
            [
                new TableColumn<Row> { Id = "name", Header = "Name", Fill = 1, Text = r => r.Name, Compare = (a, b) => string.CompareOrdinal(a.Name, b.Name) },
                new TableColumn<Row> { Id = "size", Header = "Size", Width = 90, Text = r => $"{r.Kilobytes} KB", Compare = (a, b) => a.Kilobytes.CompareTo(b.Kilobytes) },
                new TableColumn<Row> { Id = "kind", Header = "Kind", Width = 90, Text = r => r.Kind },
            ], MarkDirty) { RowHeight = 48f };
        }

        public override HultUI.Core.Elements.Element Build()
        {
            var rows = _table.Sort(_rows);
            int chosen = -1;
            for (int i = 0; i < rows.Count && chosen < 0; i++)
                if (rows[i] == _chosen) chosen = i;
            var list = _table.Body(_rows).SelectedIndex(chosen).AccessibleName("Files").FlexGrow(1)
                .OnActivateItem(Choose)
                .OnKeyDown(e =>
                {
                    int next = e.Key switch
                    {
                        HultUI.Core.Events.KeyCode.Up => Math.Max(0, chosen - 1),
                        HultUI.Core.Events.KeyCode.Down => Math.Min(rows.Count - 1, chosen + 1),
                        HultUI.Core.Events.KeyCode.Home => 0,
                        HultUI.Core.Events.KeyCode.End => rows.Count - 1,
                        _ => -1,
                    };
                    if (next < 0) return;
                    e.Handled = true;
                    Choose(rows[next]);
                    _list.Current?.ScrollIndexIntoView(next);
                });
            list.IsFocusable = true;
            list.WithRef(_list);
            return Flex.Column(gap: 12).Padding(16).FlexGrow(1).Children(
                Text.New("A table").FontSize(24f).FontWeight(FontWeight.Bold).FlexShrink(0),
                _table.Header(),
                list,
                HultUI.Core.Builders.Button.New("Next").FlexShrink(0));

            void Choose(Row row)
            {
                _chosen = row;
                Info($"chose {row.Name}");
                MarkDirty();
            }
        }
    }

    /// <summary>
    /// What TalkBack says as something else than a table's row is chosen (scripts/talkback-selected-check.ps1):
    /// tabs, two swatches, a button that chooses another swatch than the one TalkBack is on, and a search field
    /// that keeps the keyboard while its arrow keys choose in the list below it.
    /// </summary>
    private static void RunSelected(Stopwatch clock)
    {
        using var app = new Application("HultUI selected", 400, 800);
        app.SetRoot(new SelectedPage().Mount());
        Info($"selected sample made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    private sealed class SelectedPage : HultUI.Core.Components.Component
    {
        private static readonly string[] Colours = ["Blue", "Green"], Towns = ["Oslo", "Paris", "Quito", "Rome", "Sofia"];
        private int _colour = -1, _town;

        public override HultUI.Core.Elements.Element Build() => Flex.Column(gap: 16).Padding(16).FlexGrow(1).Children(
            HultUI.Core.Elements.Tabs.New().Height(100).FlexGrow(0).FlexShrink(0)
                .Tab(new HultUI.Core.Elements.TabItem { Label = "First", Content = () => Text.New("The first page") })
                .Tab(new HultUI.Core.Elements.TabItem { Label = "Second", Content = () => Text.New("The second page") }),
            Flex.Row(gap: 16).FlexShrink(0).Children([.. Colours.Select((name, i) => (HultUI.Core.Elements.Element)
                HultUI.Core.Builders.Button.New(name).AccessibleSelected(_colour == i).OnClick(_ => Colour(i)))]),
            HultUI.Core.Builders.Button.New("Choose Green").FlexShrink(0).OnClick(_ => Colour(1)),
            TextInput.New("").AccessibleName("Find a town").FlexShrink(0).OnKeyDown(e =>
            {
                int next = e.Key switch
                {
                    HultUI.Core.Events.KeyCode.Up => Math.Max(0, _town - 1),
                    HultUI.Core.Events.KeyCode.Down => Math.Min(Towns.Length - 1, _town + 1),
                    _ => -1,
                };
                if (next < 0) return;
                e.Handled = true;
                _town = next;
                MarkDirty();
            }),
            HultUI.Core.Elements.VirtualListElement<string>.New().ItemHeight(48).Height(260).FlexShrink(0)
                .RenderWith(t => Text.New(t)).Items(Towns).SelectedIndex(_town).AccessibleName("Towns"));

        private void Colour(int i)
        {
            _colour = i;
            Info($"colour {Colours[i]}");
            MarkDirty();
        }
    }

    /// <summary>
    /// Plan 20 phase 5: video through libmpv on GL ES (native/mpv/build-libmpv-android.sh),
    /// scripts/video-check.ps1. Plays <see cref="VideoFile"/> in HultUI's player and logs the first
    /// frame and the frames drawn. With no file it asks for mpv's lavfi test pattern, which the
    /// trimmed build lacks (no libavdevice), so nothing opens.
    /// </summary>
    private static void RunVideo(Stopwatch clock)
    {
        using var app = new Application("HultUI video", 400, 800);
        var status = Text.New("").FontSize(14f).FlexShrink(0);
        if (!HultUI.Media.Mpv.MpvBackend.IsAvailable)
        {
            string why;
            try { System.Runtime.InteropServices.NativeLibrary.Load("libmpv.so"); why = "loads by name"; }
            catch (Exception e) { why = e.Message; }
            Info($"video: libmpv not available ({why})");
            app.SetRoot(Flex.Column().Padding(16).Children(Text.New("libmpv not found").FontSize(20f)));
            app.Run();
            return;
        }
        var player = new HultUI.Media.MediaPlayer(new HultUI.Media.Mpv.MpvBackend());
        var video = new HultUI.Media.VideoPlayer(player);
        int frames = 0;
        bool subtitlesOn = false;
        player.FrameArrived += () =>
        {
            if (frames++ == 0) Info($"video: first frame at {clock.ElapsedMilliseconds} ms");
            // A file with subtitles shows its first track (the ASS check): the player starts with none.
            if (!subtitlesOn && player.SubtitleTracks.Count > 0)
            {
                subtitlesOn = true;
                player.SelectSubtitleTrack(player.SubtitleTracks[0].Id);
                Info($"video: subtitles on, track {player.SubtitleTracks[0].Id}");
            }
        };
        app.SetRoot(Flex.Column(gap: 8).Padding(8).Children(status, video.Mount().FlexGrow(1)));
        string source = VideoFile ?? "av://lavfi:testsrc2=size=1280x720:rate=30";
        Info($"video: opening {source}");
        player.Open(VideoFile is not null ? HultUI.Media.MediaSource.FromFile(VideoFile) : HultUI.Media.MediaSource.FromUri(source), autoPlay: true);
        int last = 0;
        using var report = new Timer(_ => Application.InvokeOnMainThread(() =>
        {
            Info($"video: {player.State} at {player.Position.TotalSeconds:0.0} s of {player.Duration?.TotalSeconds ?? 0:0.0}, " +
                 $"{frames - last} frames in 2 s");
            status.Content = $"{player.State} {player.Position.TotalSeconds:0.0} s";
            last = frames;
        }), null, 2000, 2000);
        Info($"video sample made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    /// <summary>
    /// samples/HultUI.Samples.Notifications (docs/design/NOTIFICATIONS.md §7): its page, and its calls
    /// as words for scripted checks. Each call, click and press goes to logcat as "notifications: …";
    /// a press with the app closed goes through <see cref="HelloApplication"/>'s hook.
    /// </summary>
    private static void RunNotifications(Stopwatch clock)
    {
        Notifications.Configure(HultUI.Samples.Notifications.NotificationsDemo.Setup);
        var notifier = Notifications.Default;
        if (RunWords is { } words)
            HultUI.Samples.Notifications.NotificationsDemo.Run(words.Split(' ', StringSplitOptions.RemoveEmptyEntries),
                notifier, line => Info("notifications: " + line));
        Info($"notifications: supported={notifier.IsSupported} scheduling={notifier.Scheduling} permission={notifier.Permission}");
        using var app = new Application("Notifications");
        app.SetRoot(HultUI.Samples.Notifications.NotificationsDemo.Mount(notifier, tag => Info($"notifications: activated {tag}"),
            press => Info($"notifications: button {press.Tag} {press.ButtonId}, app running")));
        if (AskOnStart)
            app.Post(async () => Info($"notifications: asked, {await notifier.RequestPermissionAsync()}"));
        Info($"notifications sample made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    /// <summary>
    /// Printing (docs/PRINTING.md): opens Android's print screen at once, with a list of three pages. What the app hears goes
    /// to logcat as "printing: …".
    /// </summary>
    private static void RunPrinting(Stopwatch clock)
    {
        using var app = new Application("Printing", 400, 800);
        app.SetRoot(Flex.Column().Padding(24).Children(Text.New("Printing").FontSize(24f)));
        var window = app.PrimaryWindow;
        app.Post(async () =>
        {
            Info($"printing: a print screen: {window.CanPrint}");
            var list = Flex.Column().Children([.. Enumerable.Range(1, 120).Select(n => Flex.Column().Height(20).Children(Text.New($"Line {n}")))]);
            try
            {
                bool printed = await window.Print(list, new PrintOptions
                {
                    Title = "HultUI smoke test",
                    Pages = new HultUI.Core.Printing.PageSetup
                    {
                        Paper = HultUI.Core.Printing.PaperSize.A4,
                        Footer = page =>
                        {
                            Info($"printing: page {page.Number} of {page.Count}");
                            return Text.New($"{page.Number} / {page.Count}");
                        },
                    },
                });
                Info("printing: " + (printed ? "printed" : "cancelled"));
            }
            catch (Exception e)
            {
                Info("printing: failed, " + e);
            }
        });
        Info($"printing sample made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    /// <summary>
    /// The password-burst check (scripts/password-burst-check.ps1): a sign-in form's two fields, an
    /// address of kind Url and a masked token. Each field's value goes to logcat as it changes (test
    /// strings only), and so does every key and text event SDL queues (<see cref="SdlProbe.LogKeys"/>).
    /// </summary>
    private static void RunPassword(Stopwatch clock)
    {
        using var app = new Application("HultUI password", 400, 800);
        var address = TextInput.New().Kind(HultUI.Core.Platform.TextInputKind.Url);
        address.Placeholder = "Server address";
        address.TextChanged = text => Info($"address {text.Length} \"{text}\"");
        var token = TextInput.New().Password();
        token.Placeholder = "Token";
        token.TextChanged = text => Info($"token {text.Length} \"{text}\"");
        app.SetRoot(Flex.Column(gap: 12).Padding(16).Children(
            Text.New("Sign in").FontSize(24f).FontWeight(FontWeight.Bold).FlexShrink(0),
            address.FlexShrink(0), token.FlexShrink(0)));
        var window = app.PrimaryWindow;
        using var report = new Timer(_ => Application.InvokeOnMainThread(() =>
        {
            Info($"after 2 s: layout {window.LayoutWidth}x{window.LayoutHeight} DIP, display scale {window.DisplayScale}");
            Info($"fields address {Dims(address.WindowBorderBox)} token {Dims(token.WindowBorderBox)}");
        }), null, 2000, Timeout.Infinite);
        SdlProbe.LogKeys = true;
        SdlProbe.Install();
        Info($"password sample made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    private static void RunFluent(Stopwatch clock)
    {
        using var app = new Application("Fluent Sample", 1280, 860, HultUI.Core.Styling.WindowStyle.Borderless);
        var ui = new HultUI.Samples.Fluent.FluentApp(app, app.PrimaryWindow);
        app.SetRoot(ui.Mount());
        Info($"Fluent made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    public static void Run()
    {
        var clock = Stopwatch.StartNew();
        string files = Android.App.Application.Context.FilesDir!.AbsolutePath;
        Environment.SetEnvironmentVariable("HULTUI_STARTUP", Path.Combine(files, "startup.txt"));
        Environment.SetEnvironmentVariable("HULTUI_FRAMELOG", "1");
        Environment.SetEnvironmentVariable("HULTUI_FRAMELOG_SECS", "2");
        if (Renderer is not null) Environment.SetEnvironmentVariable("HULTUI_RENDERER", Renderer);
        Info($"renderer={Renderer ?? "(default)"} rebind={Rebind} redraw={RedrawAfterMs} block={BlockOnPause}");
        // Read by SDL each time it pumps events while paused; set before SDL_Init to be safe.
        if (!BlockOnPause) SDL.SDL3.SDL_SetHint(SDL.SDL3.SDL_HINT_ANDROID_BLOCK_ON_PAUSE, "0");
        ProbeIcu();
        Info($"Main on thread {Environment.CurrentManagedThreadId}, runtime {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");

        try
        {
            // SDL_SetMainReady is HultUIActivity's now, before RunApp.
            if (Sample == "fluent") RunFluent(clock);
            else if (Sample == "a11y") RunA11y(clock);
            else if (Sample == "fields") RunFields(clock);
            else if (Sample == "links") RunLinks(clock);
            else if (Sample == "language") RunLanguage(clock);
            else if (Sample == "table") RunTable(clock, 40);
            else if (Sample == "table-long") RunTable(clock, 3_000);
            else if (Sample == "selected") RunSelected(clock);
            else if (Sample == "targets") TargetsPage.Run(clock);
            else if (Sample == "video") RunVideo(clock);
            else if (Sample == "password") RunPassword(clock);
            else if (Sample == "credentials") TestCredentials();
            else if (Sample == "notifications") RunNotifications(clock);
            else if (Sample == "widgets") ChecklistState.RunApp();
            else if (Sample == "printing") RunPrinting(clock);
            else
            {
                // A tap on the checklist widget that started the app (ChecklistWidget).
                Widgets.Opened += press => Info($"checklist: Opened {press.Widget.Name} {press.Name} {press.Argument}");
                RunApp(clock);
            }
        }
        catch (Exception e)
        {
            Log.Error(Tag, "HultUI failed: " + e);
            throw;
        }
        Info("Run returned");
    }

    private static void RunApp(Stopwatch clock)
    {
        int count = 0;
        var label = Text.New("Tapped 0 times").FontSize(18f);

        var button = Box.New().Padding(new Thickness(14, 24, 14, 24)).Background(Color.FromHex("#4F46E5"))
            .CornerRadius(10f).TextColor(Color.White).FontWeight(FontWeight.Bold)
            .Children(Text.New("Tap me").FontSize(18f));
        button.OnClick(_ =>
        {
            count++;
            label.Content = $"Tapped {count} time{(count == 1 ? "" : "s")}";
            Info($"click {count}");
            // Plan 20 phase 6: an announcement, which TalkBack speaks from a live region.
            button.Announce($"Counted {count}");
        });
        // Phase 3's check (scripts/touch-check.ps1): a long press, and where a press lands.
        button.OnLongPress(e => Info($"long press ({e.PointerType})"));
        button.OnPointerDown(e => Info($"press {e.PointerType} id {e.PointerId} primary {e.IsPrimary}"));
        button.OnPointerCancel(_ => Info("press cancelled"));

        // Phase 4's check (scripts/keyboard-check.ps1): words to select by touch, and a number field.
        var input = TextInput.New("alpha bravo charlie");
        input.Placeholder = "Type here";
        input.TextChanged = text => Info($"text: \"{text}\"");
        var number = TextInput.New().Kind(HultUI.Core.Platform.TextInputKind.Number);
        number.Placeholder = "A number";
        // Like Organizer's command bar (SOFT-KEYBOARD.md §11): Example sets a value the keyboard did not
        // type, Enter "runs" it and empties the field. No MinWidth(0): a long value must not push the
        // button off the row (LAYOUT.md).
        var command = TextInput.New();
        command.Placeholder = "Command";
        command.TextChanged = text => Info($"command: \"{text}\"");
        command.OnKeyDown(e =>
        {
            if (e.Key is not (HultUI.Core.Events.KeyCode.Enter or HultUI.Core.Events.KeyCode.NumpadEnter)) return;
            Info($"ran: \"{command.Text}\"");
            command.Text = "";
            e.StopPropagation = true;
        });
        var example = Box.New().Padding(new Thickness(8, 14, 8, 14)).Background(Color.FromHex("#4F46E5"))
            .CornerRadius(8f).TextColor(Color.White).FlexShrink(0)
            .Children(Text.New("Example").FontSize(15f));
        example.OnClick(_ =>
        {
            command.Text = "Buy milk and bread at the corner shop on the way home tomorrow";
            command.Focus();
            Info("example set");
        });
        // Time fields (SOFT-KEYBOARD.md §12): digits from the keyboard, and AM/PM by a tap.
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var time = HultUI.Core.Builders.TimePicker.New(new TimeOnly(9, 0));
        time.Changed(t => Info($"time: {t?.ToString("HH:mm", invariant) ?? "none"}"));
        var time12 = HultUI.Core.Builders.TimePicker.New(new TimeOnly(9, 0));
        time12.Use12Hour = true;
        time12.Culture = invariant;
        time12.Changed(t => Info($"time12: {t?.ToString("HH:mm", invariant) ?? "none"}"));

        var rows = Enumerable.Range(1, 40).Select(i =>
            Box.New().Padding(new Thickness(12, 16, 12, 16))
                .Background(i % 2 == 0 ? Color.FromHex("#1F2937") : Color.FromHex("#111827"))
                .Children(Text.New($"Row {i}").FontSize(16f).TextColor(Color.White))).ToArray();

        var list = ScrollView.New().FlexGrow(1).Children(Flex.Column().FlexShrink(0).Children(rows));
        // A finger's scroll and fling, as the offset it reaches, once a frame at most.
        float loggedAt = -1;
        list.UserScrolled = () =>
        {
            float at = MathF.Round(list.ScrollOffsetY);
            if (at == loggedAt) return;
            loggedAt = at;
            Info($"scrolled {at:0}");
        };
        rows[0].OnClick(_ => Info("row 1 clicked"));

        var tickLabel = Text.New("tick 0").FontSize(13f).FlexShrink(0);
        var root = Flex.Column(gap: 12).Padding(16).Children(
            Text.New("HultUI on Android").FontSize(26f).FontWeight(FontWeight.Bold).FlexShrink(0),
            tickLabel,
            Text.New("This paragraph is long on purpose. If ICU's line breaker loaded, it wraps at "
                     + "word boundaries across several lines; if not, it runs off the right edge.")
                .FontSize(15f).FlexShrink(0),
            Flex.Row(gap: 16).AlignItems(AlignItems.Center).FlexShrink(0).Children(button, label),
            input.FlexShrink(0),
            number.FlexShrink(0),
            Flex.Row(gap: 8).AlignItems(AlignItems.Center).FlexShrink(0).Children(command.FlexGrow(1), example),
            // An overlay for Back to close: tapped open, its list is an overlay of the window.
            Dropdown.New(["First choice", "Second choice", "Third choice"], 0).FlexShrink(0),
            Flex.Row(gap: 16).FlexShrink(0).Children(time, time12),
            list);

        // Logs Back without taking it, so it goes on to Escape's work and then the system's back.
        root.OnKeyDown(e =>
        {
            if (e.Key == HultUI.Core.Events.KeyCode.Back) Info("back reached the app's handler");
        });

        using var app = new Application("HultUI spike", 400, 800);
        app.SetRoot(root);
        var safeWindow = app.PrimaryWindow;
        Info($"safe area at start: {safeWindow.SafeArea}");
        safeWindow.SafeAreaChanged += () => Info($"safe area changed: {safeWindow.SafeArea}");
        safeWindow.KeyboardInsetChanged += () => Info($"keyboard inset {safeWindow.KeyboardInset:0}");
        Info($"Application made at {clock.ElapsedMilliseconds} ms");

        // The first presented frame's time is in files/startup.txt (HULTUI_STARTUP); this
        // reports what the window settled on a second in.
        var window = app.PrimaryWindow;
        using var report = new Timer(_ => Application.InvokeOnMainThread(() =>
        {
            Info($"after 2 s: layout {window.LayoutWidth}x{window.LayoutHeight} DIP, display scale {window.DisplayScale}");
            // Where the touch check aims, in layout units: the button and the list.
            Info($"geometry button {Dims(button.WindowBorderBox)} list {Dims(list.WindowBorderBox)}");
            Info($"time fields at {Dims(time.WindowBorderBox)} time12 {Dims(time12.WindowBorderBox)}");
            Info($"fields text {Dims(input.WindowContentBox)} number {Dims(number.WindowContentBox)}");
            // The start-up trace, into logcat too: run-as cannot read it from a release build.
            string trace = Environment.GetEnvironmentVariable("HULTUI_STARTUP")!;
            if (File.Exists(trace))
                foreach (string line in File.ReadAllLines(trace)) Info(line);
        }), null, 2000, Timeout.Infinite);
        window.Resized += () => Info($"resized: {window.LayoutWidth}x{window.LayoutHeight} DIP, scale {window.DisplayScale}");
        SdlProbe.Install();
        // The background check: work posted to the UI thread every second, which also changes
        // the tree. With SDL's block on, the ticks stop in the background; with it off they
        // must go on, and the frame log must show no frames drawn there.
        // The field's selection, as it changes: what a long press and a handle chose.
        string selected = "", focusSeen = "other";
        using var selection = new Timer(_ => Application.InvokeOnMainThread(() =>
        {
            string focusNow = ReferenceEquals(window.FocusedElement, input) ? "text" : ReferenceEquals(window.FocusedElement, number) ? "number" : "other";
            if (focusNow != focusSeen) Info($"focus {focusSeen = focusNow}");
            if (input.SelectedText == selected) return;
            selected = input.SelectedText;
            Info($"selected \"{selected}\"");
        }), null, 250, 250);
        int ticks = 0;
        using var ticker = new Timer(_ => Application.InvokeOnMainThread(() =>
        {
            ticks++;
            tickLabel.Content = $"tick {ticks}";
            Info($"tick {ticks}");
        }), null, Ticker ? 1000 : Timeout.Infinite, Ticker ? 1000 : Timeout.Infinite);
        int resumes = 0;
        SdlProbe.OnForeground = () =>
        {
            if (Rebind) SdlProbe.RebindGL();
            if (RedrawAfterMs == 0 && !Ticker) return;   // the clean check: the app changes nothing on return
            label.Content = $"Resumed {++resumes}x, tapped {count}";
            // The experiment: the frame drawn right after DID_ENTER_FOREGROUND never shows
            // (the new surface is not ready for it); one drawn a little later does.
            if (RedrawAfterMs > 0)
                _ = Task.Delay(RedrawAfterMs).ContinueWith(_ => Application.InvokeOnMainThread(() =>
                    label.Content = $"Resumed {resumes}x (redrawn), tapped {count}"));
        };
        app.Run();
    }

    /// <summary>
    /// HultUI.Text's IcuLibrary tries "icu", then "libicuuc.so", then Linux folders. This repeats
    /// the first two (and the NDK's public "libicu.so") and reports which load and how the
    /// symbols are named, since the paragraph's wrapping alone does not say which one won.
    /// </summary>
    private static void ProbeIcu()
    {
        foreach (string name in new[] { "icu", "libicuuc.so", "libicu.so" })
        {
            if (!System.Runtime.InteropServices.NativeLibrary.TryLoad(name, out var handle))
            {
                Info($"icu probe: {name} does not load");
                continue;
            }
            string suffix = "(none found)";
            for (int v = 50; v < 100; v++)
                if (System.Runtime.InteropServices.NativeLibrary.TryGetExport(handle, $"u_errorName_{v}", out _)) { suffix = $"_{v}"; break; }
            bool plain = System.Runtime.InteropServices.NativeLibrary.TryGetExport(handle, "ubrk_open", out _);
            Info($"icu probe: {name} loads; versioned suffix {suffix}; unversioned ubrk_open {(plain ? "exported" : "absent")}");
        }
    }

    private static void Info(string message) => Log.Info(Tag, message);

    private static string Dims(Rect r) => FormattableString.Invariant($"{r.X:0.#},{r.Y:0.#},{r.Width:0.#},{r.Height:0.#}");
}
