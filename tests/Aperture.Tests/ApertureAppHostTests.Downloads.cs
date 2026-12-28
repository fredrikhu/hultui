using System.Diagnostics;
using System.Reflection;
using Aperture;
using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Core.Testing;
using HultUI.Core.Platform;
using HultUI.Headless;
using HultUI.Media;
using HultUI.Media.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// Downloads in the whole app (docs/design/OFFLINE-DOWNLOADS.md): the Download button on an item's
/// page and what it turns into, the Downloads page, the offline start on a server that cannot be
/// reached, and the question before quitting with a download running.
/// </summary>
public partial class ApertureAppHostTests
{
    /// <summary>The app with a download platform over a temporary folder, and the fake file server
    /// answering the queue. <paramref name="library"/> null starts signed out, from the account
    /// <paramref name="prepare"/> remembers, through <paramref name="connect"/>.</summary>
    private static void HostDownloads(FakeMediaLibrary? library, HttpMessageHandler files,
        Action<HeadlessSession, ApertureApp, string> body, Func<IMediaBackend>? backends = null,
        Action<ApertureSettings, string>? prepare = null,
        Func<ServerInfo, string, DeviceIdentity, Task<ApertureResult<IMediaLibrary>>>? connect = null,
        Func<string, DownloadQueueTests.FakePlatform>? platform = null)
    {
        using var session = HeadlessSession.Create(1440, 900);
        var folder = Path.Combine(Path.GetTempPath(), "aperture-tests", Guid.NewGuid().ToString("N"));
        var root = Path.Combine(folder, "Downloads");
        var settingsPath = Path.Combine(folder, "settings.json");
        ApertureApp? app = null;
        try
        {
            var settings = new ApertureSettings(new InMemoryCredentialStore(), settingsPath);
            prepare?.Invoke(settings, root);
            var downloads = platform?.Invoke(root) ?? new DownloadQueueTests.FakePlatform(root);
            app = new ApertureApp(session.Application, session.Window.Window, settings, library,
                backends, posterHttp: new HttpClient(new NoArtworkHandler()), downloads: downloads, downloadHttp: files);
            if (connect is not null) app.ConnectSession = connect;
            session.Application.SetRoot(app.Mount());
            session.PumpFrame();
            body(session, app, root);
        }
        finally
        {
            app?.Dispose();
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Pumps frames until <paramref name="condition"/> holds: the queue works on its own thread
    /// and its news lands on the UI thread with a frame.</summary>
    private static void PumpUntil(HeadlessSession session, Func<bool> condition, string what, int seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) Assert.Fail($"Timed out waiting for {what}.\n{session.Window.DumpAccessibilityTree()}");
            session.PumpFrame();
            Thread.Sleep(5);
        }
        session.PumpFrame();
    }

    /// <summary>Clicks a control after scrolling its page to it: Settings is taller than the window,
    /// and a click lands where the control is on screen.</summary>
    private static void ClickInView(HeadlessSession session, string automationId)
    {
        var element = session.Window.FindByAutomationId(automationId)!.Element;
        for (var up = element.Parent; up is not null; up = up.Parent)
            if (up is HultUI.Core.Elements.ScrollViewElement scroll)
            {
                scroll.ScrollIntoView(element);
                break;
            }
        session.PumpFrame();
        session.Window.FindByAutomationId(automationId)!.Click();
    }

    /// <summary>The page's Download, then the sheet's (ApertureApp.DownloadSheet.cs), on what it opens on.</summary>
    private static void DownloadFromPage(HeadlessSession session)
    {
        session.Window.FindByAutomationId("detail-download")!.Click();
        PumpUntil(session, () => session.Window.FindByAutomationId("download-sheet-confirm") is not null, "the download sheet");
        session.Window.FindByAutomationId("download-sheet-confirm")!.Click();
        session.PumpFrame();
    }

    private static byte[] FileBytes(int length)
    {
        var bytes = new byte[length];
        new Random(3).NextBytes(bytes);
        return bytes;
    }

    /// <summary>A finished download on disk, as the queue leaves one.</summary>
    private static void PutDownload(string root, FakeMediaLibrary library, string itemId)
    {
        var catalog = new DownloadCatalog(root, library.Server.Id, library.User.Id.ToString("N"));
        Directory.CreateDirectory(catalog.ItemFolder(itemId));
        File.WriteAllBytes(catalog.PathOf(itemId, "video.mkv"), FileBytes(4096));
        catalog.Add(new DownloadRecord
        {
            Item = DownloadedItem.From(library.Item(itemId)!),
            Detailed = true,
            State = DownloadState.Done,
            FileName = "video.mkv",
            Bytes = 4096,
            TotalBytes = 4096,
        });
    }

    [Fact]
    public void WithNoDownloadPlatform_NoDownloadControlIsBuilt()
    {
        // A TV: the app is given no platform (docs/design/OFFLINE-DOWNLOADS.md §1).
        Host(Library(), (session, app) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            PumpUntilShown(session, "Stonereach is a fixture.");
            Assert.Null(session.Window.FindByAutomationId("detail-download"));
            Assert.Null(session.Window.FindByAutomationId("rail-downloads"));
            Assert.DoesNotContain(app.CardMenu(app.Library!.GetItemAsync("m1").Result.Value), i => i.Label?.StartsWith("Download") == true);
        });
    }

    [Fact]
    public void AUserTheServerDoesNotLetDownload_IsOfferedNoDownload()
    {
        // Neither the original ("Allow media downloading") nor a smaller copy (transcoding).
        var library = Library();
        library.AllowDownloads = false;
        library.AllowSmallerCopies = false;
        HostDownloads(library, new DownloadQueueTests.FakeFileServer(FileBytes(1000)), (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            PumpUntilShown(session, "Stonereach is a fixture.");
            for (int i = 0; i < 10; i++) { session.PumpFrame(); Thread.Sleep(2); }
            Assert.Null(session.Window.FindByAutomationId("detail-download"));
        });
    }

    [Fact]
    public void TheDownloadButton_DownloadsTheFilm_AndTheDownloadsPageListsIt()
    {
        var library = Library();
        library.DownloadSizes["m1"] = 64_000;
        var files = new DownloadQueueTests.FakeFileServer(FileBytes(64_000));
        HostDownloads(library, files, (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            PumpUntilShown(session, "Stonereach is a fixture.");
            PumpUntil(session, () => session.Window.FindByAutomationId("detail-download") is not null, "the Download button");
            Assert.Null(session.Window.FindByAutomationId("rail-downloads"));

            DownloadFromPage(session);
            PumpUntil(session, () => app.Downloads!.Catalog.Find("m1")?.State == DownloadState.Done, "the download");
            PumpUntil(session, () => Shows(session, "Downloaded · 62 KB"), "the button saying so");
            Assert.Equal(files.Content, File.ReadAllBytes(app.Downloads!.Catalog.VideoPath("m1")!));

            // The rail has the Downloads door once anything is downloaded, and the page lists it.
            var door = session.Window.FindByAutomationId("rail-downloads");
            Assert.NotNull(door);
            door!.Click();
            PumpUntil(session, () => session.Window.FindByAutomationId("resume-m1") is not null, "the downloaded card");
            Assert.Equal(ApertureView.Downloads, app.Current.View);
            Assert.NotNull(session.Window.FindByAutomationId("downloads-storage"));

            // The card's menu deletes it.
            var menu = app.CardMenu(app.Library!.GetItemAsync("m1").Result.Value);
            menu.Single(i => i.Label == "Delete download").Action!();
            PumpUntil(session, () => app.Downloads!.Catalog.Find("m1") is null, "the deletion");
            Assert.False(File.Exists(Path.Combine(app.Downloads!.Catalog.ItemFolder("m1"), "video.mkv")));
        });
    }

    [Fact]
    public void OnMobileData_ADownloadWaitsForWiFi_UntilTheSettingLetsItGo()
    {
        var library = Library();
        library.DownloadSizes["m1"] = 64_000;
        var files = new DownloadQueueTests.FakeFileServer(FileBytes(64_000));
        ApertureSettings? kept = null;
        HostDownloads(library, files, (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            PumpUntil(session, () => session.Window.FindByAutomationId("detail-download") is not null, "the Download button");
            DownloadFromPage(session);
            PumpUntil(session, () => Shows(session, "Waiting for Wi-Fi"), "the wait for Wi-Fi");
            Assert.Empty(files.Requests);

            app.Navigate(new Route(ApertureView.Settings));
            PumpUntil(session, () => session.Window.FindByAutomationId("settings-mobile-data") is not null, "the setting");
            Assert.True(Shows(session, "On mobile data or a phone's hotspot, downloads wait for Wi-Fi."));
            ClickInView(session, "settings-mobile-data");
            PumpUntil(session, () => app.Downloads!.Catalog.Find("m1")?.State == DownloadState.Done, "the download on mobile data");
            Assert.True(app.Downloads!.AllowMetered);
            Assert.True(Shows(session, "Downloads use mobile data and a phone's hotspot as they would Wi-Fi."));
        }, prepare: (settings, _) => kept = settings,
        platform: root => new DownloadQueueTests.FakePlatform(root) { IsMetered = true });
        Assert.True(kept!.Data.DownloadOnMobileData);
    }

    [Fact]
    public void AppEndingWithADownloadRunning_HandsTheQueueOn_AndTheDownloadFinishes()
    {
        // Android: the activity is swiped away, the download service keeps the process, and the
        // queue goes on with the session it downloads with (docs/design/OFFLINE-DOWNLOADS.md §4).
        var library = Library();
        library.DownloadSizes["m1"] = 400_000;
        var files = new DownloadQueueTests.FakeFileServer(FileBytes(400_000)) { HoldAfter = 100_000 };
        HostDownloads(library, files, (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            PumpUntil(session, () => session.Window.FindByAutomationId("detail-download") is not null, "the Download button");
            DownloadFromPage(session);
            PumpUntil(session, () => app.Downloads!.Catalog.Find("m1")?.Bytes >= 100_000, "the first bytes");

            using var kept = app.DisposeKeepingDownloads();
            Assert.NotNull(kept);
            Assert.Null(app.Downloads);
            Assert.Same(library, kept!.Library);
            Assert.False(library.Disposed);
            Assert.Equal("m1", kept.Queue.RunningId);

            files.HoldAfter = null;
            files.Release();
            var end = DateTime.UtcNow.AddSeconds(15);
            while (kept.Queue.Catalog.Find("m1")?.State != DownloadState.Done)
            {
                Assert.True(DateTime.UtcNow < end, "the handed-on download did not finish");
                Thread.Sleep(10);
            }
            Assert.False(kept.Queue.HasWork);
            Assert.Equal(files.Content, File.ReadAllBytes(kept.Queue.Catalog.VideoPath("m1")!));
            kept.Dispose();
            Assert.True(library.Disposed);
        });
    }

    [Fact]
    public void AppEndingWithNothingToDownload_HandsNothingOn()
    {
        var library = Library();
        HostDownloads(library, new DownloadQueueTests.FakeFileServer([]), (session, app, root) =>
        {
            PumpUntil(session, () => app.Downloads is not null, "the account's downloads");
            Assert.Null(app.DisposeKeepingDownloads());
            Assert.True(library.Disposed);
        }, prepare: (_, root) => PutDownload(root, library, "m1"));
    }

    [Fact]
    public void TheDownloadNotification_OpensTheDownloadsPage()
    {
        var library = Library();
        HostDownloads(library, new DownloadQueueTests.FakeFileServer([]), (session, app, _) =>
        {
            PumpUntil(session, () => app.Downloads is not null, "the account's downloads");
            app.ShowDownloads();
            PumpUntil(session, () => session.Window.FindByAutomationId("resume-m1") is not null, "the downloaded card");
            Assert.Equal(ApertureView.Downloads, app.Current.View);
        }, prepare: (_, root) => PutDownload(root, library, "m1"));
    }

    [Fact]
    public void ARunningDownload_ShowsOnThePage_AndCanBePaused()
    {
        var library = Library();
        library.DownloadSizes["m1"] = 400_000;
        var files = new DownloadQueueTests.FakeFileServer(FileBytes(400_000)) { HoldAfter = 100_000 };
        HostDownloads(library, files, (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            PumpUntil(session, () => session.Window.FindByAutomationId("detail-download") is not null, "the Download button");
            DownloadFromPage(session);
            PumpUntil(session, () => app.Downloads!.Catalog.Find("m1")?.Bytes >= 100_000, "the first bytes");
            PumpUntil(session, () => Shows(session, "Downloading · 25 %"), "the button's percentage");

            app.Navigate(new Route(ApertureView.Downloads));
            PumpUntil(session, () => session.Window.FindByAutomationId("download-pause-m1") is not null, "the row's Pause");
            session.Window.FindByAutomationId("download-pause-m1")!.Click();
            PumpUntil(session, () => app.Downloads!.Catalog.Find("m1")?.State == DownloadState.Paused
                                     && app.Downloads.RunningId is null, "the pause");
            PumpUntil(session, () => session.Window.FindByAutomationId("download-resume-m1") is not null, "the row's Resume");
            files.HoldAfter = null;
            files.Release();
        });
    }

    [Fact]
    public void WithTheServerOutOfReach_TheAppOpensOnTheDownloads_AndPlaysTheFile()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        HostDownloads(library: null, new DownloadQueueTests.FakeFileServer([]), (session, app, root) =>
        {
            PumpUntil(session, () => app.IsOffline, "the offline start");
            Assert.Equal(ApertureView.Downloads, app.Current.View);
            Assert.NotNull(session.Window.FindByAutomationId("offline-strip"));
            // No Home, no Search: there is no server to ask.
            Assert.Null(session.Window.FindByAutomationId("rail-home"));
            Assert.Null(session.Window.FindByAutomationId("rail-search"));
            Assert.NotNull(session.Window.FindByAutomationId("rail-downloads"));

            PumpUntil(session, () => session.Window.FindByAutomationId("resume-m1") is not null, "the downloaded card");
            // Nor a way to its metadata, which the server keeps (ApertureApp.Metadata.cs).
            Assert.DoesNotContain(app.CardMenu(app.Library!.GetItemAsync("m1").Result.Value), i => i.Label.Contains("metadata", StringComparison.Ordinal));
            session.Window.FindByAutomationId("resume-m1")!.Click();
            PumpUntil(session, () => backend.Source is not null, "the player");
            Assert.True(backend.Source!.Uri!.IsFile);
            PlayQuietly(session, backend, 3);
            session.PumpFrame();   // the backend's last queued frame, before the film stops
            app.StopPlayback(report: true);
            session.PumpFrame();

            // Where the viewer stopped is kept on the device, for the server later (§6).
            var progress = new ProgressStore(new DownloadCatalog(root, library.Server.Id, library.User.Id.ToString("N")).Folder);
            Assert.True(progress.Get("m1")?.PositionTicks > 0);
            // The library was never asked to play: there is no server.
            Assert.DoesNotContain(library.Calls, c => c.StartsWith("StartPlayback", StringComparison.Ordinal));
        }, () => backend,
        prepare: (settings, root) =>
        {
            settings.Remember(library.Server, library.User);
            PutDownload(root, library, "m1");
        },
        connect: (_, _, _) => Task.FromResult(ApertureResult<IMediaLibrary>.Fail(ApertureFailureKind.Network, "unreachable")));
    }

    [Fact]
    public void Offline_RetryFindsTheServer_AndTheWholeAppComesBack()
    {
        var library = Library();
        bool reachable = false;
        HostDownloads(library: null, new DownloadQueueTests.FakeFileServer([]), (session, app, _) =>
        {
            PumpUntil(session, () => app.IsOffline, "the offline start");
            reachable = true;
            session.Window.FindByAutomationId("offline-retry")!.Click();
            PumpUntil(session, () => !app.IsOffline && app.Stage == ApertureStage.Browsing, "the server");
            Assert.Equal(ApertureView.Home, app.Current.View);
            PumpUntil(session, () => session.Window.FindByAutomationId("rail-home") is not null, "Home on the rail");
        },
        prepare: (settings, root) =>
        {
            settings.Remember(library.Server, library.User);
            PutDownload(root, library, "m1");
        },
        connect: (_, _, _) => Task.FromResult(reachable
            ? ApertureResult<IMediaLibrary>.Success(library)
            : ApertureResult<IMediaLibrary>.Fail(ApertureFailureKind.Timeout, "no answer")));
    }

    [Fact]
    public void Offline_AWatchMadeThere_IsSentWhenTheServerComesBack()
    {
        var library = Library();
        bool reachable = false;
        HostDownloads(library: null, new DownloadQueueTests.FakeFileServer([]), (session, app, _) =>
        {
            PumpUntil(session, () => app.IsOffline, "the offline start");
            Assert.Empty(library.UserDataWrites);
            reachable = true;
            session.Window.FindByAutomationId("offline-retry")!.Click();
            PumpUntil(session, () => !library.UserDataWrites.IsEmpty, "the offline watch to reach the server");
            Assert.Equal(TimeSpan.FromMinutes(40), library.UserDataWrites.Single().Position);
            Assert.Equal(TimeSpan.FromMinutes(40), library.Item("m1")!.ResumePosition);
        },
        prepare: (settings, root) =>
        {
            settings.Remember(library.Server, library.User);
            PutDownload(root, library, "m1");
            var catalog = new DownloadCatalog(root, library.Server.Id, library.User.Id.ToString("N"));
            new ProgressStore(catalog.Folder).Record("m1", TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(162));
        },
        connect: (_, _, _) => Task.FromResult(reachable
            ? ApertureResult<IMediaLibrary>.Success(library)
            : ApertureResult<IMediaLibrary>.Fail(ApertureFailureKind.Network, "unreachable")));
    }

    [Fact]
    public void ADownloadedFilm_PlaysFromTheFile_EvenOnline_WithItsSubtitles()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        HostDownloads(library, new DownloadQueueTests.FakeFileServer([]), (session, app, root) =>
        {
            app.Play(library.Item("m1")!, TimeSpan.Zero);
            PumpUntil(session, () => backend.Source is not null, "the player");
            // The file, not the server's stream: the server was not asked for one.
            Assert.True(backend.Source!.Uri!.IsFile);
            Assert.DoesNotContain(library.Calls, c => c.StartsWith("StartPlayback", StringComparison.Ordinal));
            Assert.Equal(["External"], backend.Source.Subtitles.Select(s => s.Title));
            // Named for the film, not the "video.mkv" its path ends in: the picture's accessible name.
            Assert.Equal("Stonereach", backend.Source.DisplayName);
            Assert.Equal("I Went to Market, Brackwell", ApertureApp.PlayingName(library.Item("e1")!));
            PumpUntil(session, () => app.Player?.SubtitleTracks.Count == 1, "the subtitle file as a track");

            PlayQuietly(session, backend, 3);
            session.PumpFrame();
            // Online, the server hears of it as of any playback.
            Assert.Contains(library.Calls, c => c.StartsWith("ReportStarted(m1", StringComparison.Ordinal));
            app.StopPlayback(report: true);
            PumpUntil(session, () => library.Calls.Any(c => c.StartsWith("ReportStopped(m1", StringComparison.Ordinal)), "the stop report");
            // It heard, so nothing is kept for a sync.
            var catalog = new DownloadCatalog(root, library.Server.Id, library.User.Id.ToString("N"));
            Assert.Null(new ProgressStore(catalog.Folder).Get("m1"));
        }, () => backend,
        prepare: (_, root) =>
        {
            PutDownload(root, library, "m1");
            var catalog = new DownloadCatalog(root, library.Server.Id, library.User.Id.ToString("N"));
            Directory.CreateDirectory(Path.Combine(catalog.ItemFolder("m1"), "subs"));
            File.WriteAllText(catalog.PathOf("m1", "subs/3.eng.srt"), "1\n00:00:01,000 --> 00:00:02,000\nSigns\n");
            catalog.Update("m1", r => r.Subtitles = [new SavedSubtitle { Index = 3, File = "subs/3.eng.srt", Title = "External", Language = "eng" }]);
        });
    }

    [Fact]
    public void ADownloadedFileThatWillNotOpen_IsStreamedInstead()
    {
        var library = Library();
        var backends = new List<FakeMediaBackend>();
        HostDownloads(library, new DownloadQueueTests.FakeFileServer([]), (session, app, _) =>
        {
            app.Play(library.Item("m1")!, TimeSpan.Zero);
            PumpUntil(session, () => backends.Count == 2 && backends[1].Source is not null, "the stream instead");
            Assert.True(backends[0].Source!.Uri!.IsFile);
            Assert.False(backends[1].Source!.Uri!.IsFile);
            Assert.Contains(library.Calls, c => c.StartsWith("StartPlayback(m1", StringComparison.Ordinal));
        }, () =>
        {
            // The first is the file's, which will not open.
            var backend = new FakeMediaBackend
            {
                Duration = TimeSpan.FromMinutes(162), FailNextOpenWith = backends.Count == 0 ? "Unsupported codec" : null,
            };
            backends.Add(backend);
            return backend;
        },
        prepare: (_, root) => PutDownload(root, library, "m1"));
    }

    [Fact]
    public void WithNothingDownloaded_AnUnreachableServerStillLandsOnTheForm()
    {
        var library = Library();
        HostDownloads(library: null, new DownloadQueueTests.FakeFileServer([]), (session, app, _) =>
        {
            for (int i = 0; i < 30 && app.Stage == ApertureStage.Connect; i++) { session.PumpFrame(); Thread.Sleep(5); }
            PumpUntilShown(session, "Can't reach", maxFrames: 60);
            Assert.False(app.IsOffline);
            Assert.Equal(ApertureStage.Connect, app.Stage);
        },
        prepare: (settings, _) => settings.Remember(library.Server, library.User),
        connect: (_, _, _) => Task.FromResult(ApertureResult<IMediaLibrary>.Fail(ApertureFailureKind.Network, "unreachable")));
    }

    [Fact]
    public void ClosingWithADownloadRunning_AsksFirst()
    {
        var library = Library();
        library.DownloadSizes["m1"] = 400_000;
        var files = new DownloadQueueTests.FakeFileServer(FileBytes(400_000)) { HoldAfter = 50_000 };
        HostDownloads(library, files, (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            PumpUntil(session, () => session.Window.FindByAutomationId("detail-download") is not null, "the Download button");
            DownloadFromPage(session);
            PumpUntil(session, () => app.Downloads!.IsDownloading, "the download to start");

            session.Window.Window.RequestClose();
            PumpUntilShown(session, "Quit Aperture?");
            Assert.True(session.Window.Window.IsOpen);
            files.Release();
        });
    }

    /// <summary>
    /// A downloads build put off for a second (progress that came too soon after the last) is the
    /// app's own work: an app disposed meanwhile runs it nowhere. Posted with the static
    /// <c>Application.InvokeOnMainThread</c>, it ran in whichever session was current when it
    /// landed, the next test's, as Vesper's connecting nudge did (PR #42). A measure of
    /// Aperture.Tests saw it land in a later test once a run.
    /// </summary>
    [Fact]
    public void ADownloadsBuildPutOff_WhenTheAppEnds_RunsNowhere()
    {
        ApertureApp? gone = null;
        long builtAt = 0;
        HostDownloads(Library(), new DownloadQueueTests.FakeFileServer(FileBytes(1000)), (_, app, _) =>
        {
            gone = app;
            builtAt = BuiltAt(app);
            typeof(ApertureApp).GetMethod("ScheduleDownloadsBuild", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(app, null);
        });

        using var next = HeadlessSession.Create(320, 200);
        next.PumpFrame();
        var clock = Stopwatch.StartNew();
        next.PumpUntil(() => clock.ElapsedMilliseconds >= 1300);   // the build is due 1 s on
        Assert.Equal(builtAt, BuiltAt(gone!));
    }

    private static long BuiltAt(ApertureApp app) =>
        (long)typeof(ApertureApp).GetField("_downloadsBuiltAt", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;

    // ── The sheet (slice 4) ──────────────────────────────────────────────

    private static void OpenSheet(HeadlessSession session)
    {
        PumpUntil(session, () => session.Window.FindByAutomationId("detail-download") is not null, "the Download button");
        session.Window.FindByAutomationId("detail-download")!.Click();
        PumpUntil(session, () => session.Window.FindByAutomationId("download-sheet-confirm") is not null, "the download sheet");
    }

    private static bool ConfirmEnabled(HeadlessSession session) =>
        ((HultUI.Core.Elements.ButtonElement)session.Window.FindByAutomationId("download-sheet-confirm")!.Element).IsEnabled;

    [Fact]
    public void TheSheet_OffersEachKindWithItsSize_AndDownloadsTheChosenCopy_WithTheChosenSound()
    {
        var library = Library();
        library.DownloadChoices["m1"] = new DownloadChoices(9_000_000_000, TimeSpan.FromHours(2), 1080,
        [
            new DownloadTrack(1, "English - DTS - 5.1 - Default", "eng", true),
            new DownloadTrack(2, "Japanese - AAC - Stereo", "jpn", false),
        ],
        [new DownloadTrack(5, "English - PGSSUB", "eng", false)]);
        var server = new SmallerCopyTests.FakeHlsServer(segments: 4);
        ApertureSettings? kept = null;
        HostDownloads(library, server, (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            OpenSheet(session);

            // Escape is Cancel: nothing queued.
            Press(session, HultUI.Core.Events.KeyCode.Escape);
            PumpUntil(session, () => session.Window.FindByAutomationId("download-sheet") is null, "the sheet to close");
            Assert.Empty(app.Downloads!.Catalog.Snapshot());

            OpenSheet(session);
            PumpUntil(session, () => Shows(session, ApertureApp.Size(9_000_000_000)), "the original's size");
            Assert.NotNull(session.Window.FindByAutomationId("download-quality-original"));
            // Two hours of 720p: 4 Mbps of picture and 192 kbps of sound.
            Assert.True(Shows(session, "720p, A smaller copy, about " + ApertureApp.Size(3_772_800_000)));
            Assert.NotNull(session.Window.FindByAutomationId("download-quality-copy1080"));
            Assert.NotNull(session.Window.FindByAutomationId("download-quality-copy480"));
            // The original has every track: nothing to choose.
            Assert.Null(session.Window.FindByAutomationId("download-sheet-audio"));

            session.Window.FindByAutomationId("download-quality-copy720")!.Click();
            PumpUntil(session, () => session.Window.FindByAutomationId("download-sheet-audio") is not null, "the copy's choices");
            // The preferred audio language from Settings, not the file's default.
            Assert.True(Shows(session, "Audio: Japanese - AAC - Stereo"));
            Assert.True(Shows(session, "Subtitles in the picture: None"));
            session.Window.FindByAutomationId("download-sheet-burn")!.Element
                .ContextMenuItems!().Single(i => i.Label == "English - PGSSUB").Action!();
            PumpUntil(session, () => Shows(session, "Subtitles in the picture: English - PGSSUB"), "the burn-in choice");

            session.Window.FindByAutomationId("download-sheet-confirm")!.Click();
            PumpUntil(session, () => app.Downloads!.Catalog.Find("m1")?.State == DownloadState.Done, "the copy");
            var record = app.Downloads!.Catalog.Find("m1")!;
            Assert.Equal(DownloadQuality.Copy720, record.Quality);
            Assert.Equal(new DownloadRequest(DownloadQuality.Copy720, 2, 5), Assert.Single(library.CopyRequests).Request);
            PumpUntil(session, () => Shows(session, "Downloaded · 720p"), "the button naming the copy");
            Assert.Equal(server.Joined, File.ReadAllBytes(app.Downloads!.Catalog.VideoPath("m1")!));
        }, prepare: (settings, _) =>
        {
            settings.Data.PreferredAudioLanguage = "jpn";
            kept = settings;
        });
        // The choice is remembered for the next sheet.
        Assert.Equal(DownloadQuality.Copy720, kept!.Data.DownloadQuality);
    }

    [Fact]
    public void AUserWhoMayOnlyHaveCopies_IsNotOfferedTheOriginal_AndTooLittleRoomHoldsTheDownload()
    {
        var library = Library();
        library.AllowDownloads = false;
        library.DownloadChoices["m1"] = new DownloadChoices(9_000_000_000, TimeSpan.FromHours(2), 1080,
            [new DownloadTrack(1, "English - AAC - Stereo - Default", "eng", true)], []);
        HostDownloads(library, new SmallerCopyTests.FakeHlsServer(segments: 2), (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            OpenSheet(session);
            PumpUntil(session, () => Shows(session, "about " + ApertureApp.Size(7_372_800_000)), "the copies' sizes");
            Assert.Null(session.Window.FindByAutomationId("download-quality-original"));
            // Remembered: the original, which this user may not have; the largest copy instead.
            Assert.Equal(DownloadQuality.Copy1080, app.OpenSheet!.Quality);
            // One audio track: nothing to choose.
            Assert.Null(session.Window.FindByAutomationId("download-sheet-audio"));

            // 1080p for two hours does not fit in 4 GB: Download is off, and the sheet says why.
            Assert.True(Shows(session, "Not enough space"));
            Assert.False(ConfirmEnabled(session));
            session.Window.FindByAutomationId("download-quality-copy480")!.Click();
            PumpUntil(session, () => ConfirmEnabled(session), "Download to come on");
            Assert.True(Shows(session, "free on this device"));
            session.Window.FindByAutomationId("download-sheet-confirm")!.Click();
            PumpUntil(session, () => app.Downloads!.Catalog.Find("m1")?.State == DownloadState.Done, "the copy");
            Assert.Equal(DownloadQuality.Copy480, app.Downloads!.Catalog.Find("m1")!.Quality);
        }, platform: root => new DownloadQueueTests.FakePlatform(root) { Free = 4_000_000_000 });
    }

    [Fact]
    public void TheSheet_SaysTheRoomIsOnTheMemoryCard_WhenNewDownloadsGoThere()
    {
        var library = Library();
        library.DownloadSizes["m1"] = 64_000;
        string? card = null;
        DownloadQueueTests.FakePlatform? platform = null;
        HostDownloads(library, new DownloadQueueTests.FakeFileServer(FileBytes(64_000)), (session, app, root) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            OpenSheet(session);
            PumpUntil(session, () => Shows(session, "free on this device"), "the device's room");
            session.Window.FindByAutomationId("download-sheet-cancel")!.Click();
            PumpUntil(session, () => session.Window.FindByAutomationId("download-sheet-confirm") is null, "the sheet to close");

            // The number was the card's all along (FreeForNew asks where new downloads go); the
            // words said "this device" (an Android emulator with an SD card).
            app.SetDownloadFolder(card);
            Assert.Equal(card, app.Downloads!.NewRoot);
            OpenSheet(session);
            PumpUntil(session, () => Shows(session, "free on the SD card"), "the card's room");
            Assert.False(Shows(session, "free on this device"));

            // A volume Android does not call removable reads lower-case mid-sentence.
            platform!.Storages = [new DownloadStorage(root, "This device"), new DownloadStorage(card!, "Other storage")];
            Assert.Equal("the other storage", app.NewDownloadsPlace());
        }, platform: root =>
        {
            card = Path.Combine(Path.GetDirectoryName(root)!, "Card");
            return platform = new DownloadQueueTests.FakePlatform(root)
            {
                Free = 4_000_000_000,
                Storages = [new DownloadStorage(root, "This device"), new DownloadStorage(card, "SD card", Removable: true)],
            };
        });
    }

    [Fact]
    public void SettingsDownloads_SetsWhatTheSheetOpensOn()
    {
        var library = Library();
        HostDownloads(library, new SmallerCopyTests.FakeHlsServer(segments: 2), (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Settings));
            PumpUntil(session, () => session.Window.FindByAutomationId("settings-download-quality") is not null, "the setting");
            Assert.True(Shows(session, "Download quality: Original"));
            session.Window.FindByAutomationId("settings-download-quality")!.Element
                .ContextMenuItems!().Single(i => i.Label == "480p").Action!();
            PumpUntil(session, () => Shows(session, "Download quality: 480p"), "the setting's new value");

            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            OpenSheet(session);
            Assert.Equal(DownloadQuality.Copy480, app.OpenSheet!.Quality);
        });
    }
}
