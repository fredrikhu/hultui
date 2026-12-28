using Aperture.Core;
using Aperture.Theme;
using HultUI;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using HultUI.Media;

namespace Aperture;

/// <summary>Where the window is: signing in, or browsing a signed-in server.</summary>
public enum ApertureStage { Connect, Browsing }

/// <summary>A place in the app. The history of these is Back and Forward.</summary>
/// <param name="Id">The library or item the view is about; null for Home and Search. For a
/// discovery title it is the title's key, <c>movie:603</c> or <c>tv:1399</c>.</param>
public sealed record Route(ApertureView View, string? Id = null, string? Title = null);

public enum ApertureView
{
    Home, Library, Detail, Person, Favourites, Search, Settings,
    /// <summary>The request server's shelves: what is trending, popular and coming.</summary>
    Discover,
    /// <summary>One title the request server knows, whether or not the library has it.</summary>
    DiscoverTitle,
    /// <summary>Requests made, and — for someone who may — the ones waiting for approval.</summary>
    Requests,
    /// <summary>One genre's titles on the request server; the Id is <c>movie:28</c>.</summary>
    DiscoverGenre,
    /// <summary>One person's films and series on the request server; the Id is their TMDB id.</summary>
    DiscoverPerson,
    /// <summary>A studio's films or a network's series; the Id is <c>movie:2</c> or <c>tv:213</c>.</summary>
    DiscoverCompany,
    /// <summary>A Discover row in full — "See all"; the Id is the row's id in the layout.</summary>
    DiscoverAll,
    /// <summary>Every genre to browse by, at once; the Id is <c>movie</c> or <c>tv</c>.</summary>
    DiscoverGenres,
    /// <summary>Every studio (<c>movie</c>) or network (<c>tv</c>), at once.</summary>
    DiscoverCompanies,
    /// <summary>Everything part-watched — Home's Continue watching row in full.</summary>
    ContinueWatching,
    /// <summary>Every series' next episode — Home's Next up row in full.</summary>
    NextUp,
    /// <summary>Problem reports, for someone who may read everyone's.</summary>
    Issues,
    /// <summary>What is downloaded to this device and what is on its way (ApertureApp.Downloads.cs).</summary>
    Downloads,
    /// <summary>One report and its conversation; the Id is the server's issue id.</summary>
    Issue,
    /// <summary>Everything the server knows about an item (ApertureApp.Metadata.cs).</summary>
    Metadata,
}

/// <summary>
/// Root of Aperture, the Jellyfin client: a Halide-themed shell — title bar, 64dip rail,
/// a navigation stack of views — over one signed-in server, with the framework's video
/// player for the thing it is all for.
///
/// <para>The app owns three things the views borrow: the <see cref="IMediaLibrary"/> (one
/// per signed-in server, replaced on sign-in and disposed on sign-out), the
/// <see cref="PosterCache"/> (artwork, shared so a poster fetched for the home row is
/// already there when the grid opens), and the player — which is deliberately <i>not</i>
/// a view. Playback is a sheet over whatever you were looking at, so stopping a film puts
/// you back where you started it with the stack intact.</para>
/// </summary>
public sealed partial class ApertureApp : Component, IDisposable
{
    // Work this app hands back to the UI thread (a worker landing, a timer, a watcher) goes to
    // _app.Post: it runs in this app's frames or nowhere. The static Application.InvokeOnMainThread
    // gives a disposed application's work to whichever is current: in a test run, to the next
    // test's session (Vesper's connecting nudge built disposed apps there, PR #42).
    private readonly Application _app;
    private readonly Window _window;
    private readonly ApertureSettings _settings;
    private readonly Func<IMediaBackend>? _backends;

    /// <summary>The signed-in server, or null while the connect screen is up.</summary>
    private IMediaLibrary? _library;

    private readonly PosterCache _posters;
    private readonly ToastHost _toasts;

    /// <summary>Bumped to force a reactive rebuild rather than the untracked MarkDirty
    /// path — every async load lands through here. Same arrangement as the other apps.</summary>
    private readonly Signal<int> _revision = new(0);

    private ApertureStage _stage = ApertureStage.Connect;

    public ApertureApp(Application app, Window window, ApertureSettings? settings = null,
        IMediaLibrary? library = null, Func<IMediaBackend>? backends = null, HttpClient? posterHttp = null,
        Aperture.Core.Requests.IRequestServer? requests = null,
        Aperture.Core.Downloads.IDownloadPlatform? downloads = null, HttpMessageHandler? downloadHttp = null)
    {
        _app = app;
        _window = window;
        _backends = backends;
        // No platform, no download controls: a TV (docs/design/OFFLINE-DOWNLOADS.md §1).
        _downloadPlatform = downloads;
        _downloadHttp = downloadHttp;
        // The built-in widgets read the Application theme rather than the colours this app
        // paints with, so an unthemed Application leaves every text box flat white in an
        // otherwise Halide window. Program.cs sets it too, before the first frame; doing it
        // here as well means anything hosting this directly (tests, the screenshot driver)
        // gets the same window the user sees. Mirrors the other three apps.
        _app.Theme = Halide.ToHultTheme();

        _settings = settings ?? new ApertureSettings(CredentialStore.Default);
        // A toast that comes builds the parts too, as the change it reports may be theirs; one
        // that goes builds the view alone: the toast is the window's, not a part's.
        _toasts = new ToastHost(() => { if (_toasts!.IsShowing) MarkDirty(); else MarkViewDirty(); }) { Seconds = 2.6f };
        _posters = new PosterCache(PostArtworkLanded, http: posterHttp);

        if (library is not null)
        {
            // Handed a signed-in library (tests, the screenshot driver, an API-key run):
            // skip the connect screen entirely. The poster cache still needs the session's
            // header — scrubber tiles are behind it — and this path does not go through
            // Adopt, which is where a normal sign-in sets it.
            _library = library;
            _posters.Authorize(library.Server.Address, _settings.Device.AuthorizationHeader(library.User.AccessToken));
            _stage = ApertureStage.Browsing;
            // A request server handed in the same way (tests, the driver) is simply in use.
            _requestServer = requests;
            if (requests is not null) StartArrivalWatch();
            StartSeasonWatch();
            AttachDownloads(library);
        }
        else
        {
            _address = _settings.Data.Active?.Address ?? "";
            _username = _settings.Data.Active?.UserName ?? "";
        }

        Ui.DisplayScale = _window.DisplayScale;
        _artworkScale = ArtworkScaleFor(_window.DisplayScale);
        _window.Resized += OnWindowResize;
        // On a D-pad the first page starts on its first card, as every page opened later does
        // (Arrive): with no pointer, a window that opened on the title bar's account button made OK
        // open the account menu (Window.ArrowKeysMoveFocus, docs/design/DPAD-FOCUS.md §5).
        if (_window.ArrowKeysMoveFocus) Arrive(_history[_at]);

        // Global keys land on the host when nothing is focused.
        Mount().OnPassive<KeyDownEvent>(OnRootKeyDown);
        // The mouse's back and forward buttons, anywhere in the window (ApertureApp.History.cs).
        Mount().OnPassive<PointerDownEvent>(OnRootPointerDown);
        // A download running asks before the window closes (ApertureApp.Downloads.cs).
        // The desktop asks before quitting with a download running; Android's window ends with its
        // activity, which nothing may stop, and its downloads go on without it.
        if (_downloadPlatform is not null && !OperatingSystem.IsAndroid()) _window.CloseRequested += OnCloseRequested;
    }

    /// <summary>The root hears every key passively and asks for the frame an ordinary handler's key
    /// gets (a handler may change something without marking it), except for a modifier key on its
    /// own (Shift, Ctrl, Alt) and its auto-repeats, which change nothing on screen: each drew a frame
    /// of the same pixels, and a held Shift about 30 a second (plan 17 round 15). Nor for a cursor key
    /// that leaves the cursor where it was (<see cref="_cursorKeyChangedNothing"/>): an arrow held at
    /// the end of a grid or a shelf drew a frame a key, 50 Downs at a library grid's end 50 frames of
    /// the same pixels (plan 17 round 21).</summary>
    private void OnRootKeyDown(KeyDownEvent e)
    {
        // A press the user made, before what it does (an Enter that opens a page counts as made
        // before the page): KeyboardMovedSinceArrival.
        _inputs++;
        _cursorKeyChangedNothing = false;
        HandleKeyDown(e);
        if (!KeyChord.IsModifierKey(e.Key) && !_cursorKeyChangedNothing) Mount().MarkPaintDirty();
    }

    /// <summary>The signed-in server, for tests and the views.</summary>
    internal IMediaLibrary? Library => _library;
    internal PosterCache Posters => _posters;
    internal ApertureSettings Settings => _settings;
    internal ApertureStage Stage => _stage;

    /// <summary>The toast on screen, for tests.</summary>
    internal ToastHost Toasts => _toasts;

    /// <summary>Rebuilds the window: the view, and a part when what it shows moved
    /// (ApertureApp.Parts.cs).</summary>
    private void Rerender() => _revision.Value++;

    // A monitor change arrives as a resize: retire the icon rasters cached for the old
    // scale, or every icon disappears until the next build. Artwork is fetched at the new
    // scale as tiles are next built (SyncArtworkScale). Any other resize builds only when a
    // build would read something else off the window's size (ApertureApp.WindowFit.cs).
    private void OnWindowResize()
    {
        MeasureDialogRoom();
        float scale = _window.DisplayScale;
        bool artwork = SyncArtworkScale();
        if (artwork || MathF.Abs(Ui.DisplayScale - scale) >= 0.001f)
        {
            Ui.DisplayScale = scale;
            // The page kept for Back was cut for the old scale (ApertureApp.KeptPage.cs).
            DropKeptPage();
            Rerender();
        }
        else if (WindowFitChanged())
        {
            MarkViewDirty();
        }
        else
        {
            FollowWindowWithoutBuild();
        }
    }

    protected override void OnAfterBuild()
    {
        FocusCursorCard();
        FocusPendingSearchField();
        FocusArrival();
        FocusAfterPlay();
        FocusSkip();
        LetGoOfLeftCursorCard();
        DropKeptPageIfStale();
        AskToPruneArtWaits();
    }

    /// <summary>How many times <see cref="Build"/> has run, for the tests.</summary>
    internal int Builds { get; private set; }

    public override Element Build()
    {
        Builds++;
        // Track the revision signal so Rerender() re-runs Build through the Effect.
        _ = _revision.Value;
        StartWindowFit();

        var root = Flex.Column(gap: 0)
            .FlexGrow(1)
            .Background(Halide.Bg)
            .TextColor(Halide.Text)
            .FontSize(13f);

        // Full screen means the window has no chrome — so neither do we. The app's own
        // title bar is the only chrome there is here, and leaving it up would put a strip
        // of app furniture across the top of a film.
        // While a film plays, what the player covers is no part of what a reader meets: TalkBack
        // swiped from the player into the film's page behind it (a Galaxy S25).
        bool covered = _playingItem is not null;
        if (!_window.IsFullscreen)
        {
            var titleBar = PlaceTitleBar().FlexShrink(0);
            titleBar.AccessibilityHidden = covered;
            root.AddChild(titleBar);
        }

        var body = _stage == ApertureStage.Connect ? BuildConnectView() : BuildBrowsing();
        body.Key = BodyKey;
        body.AccessibilityHidden = covered;
        root.AddChild(body);
        // A ref into a view holds the whole view through its parents (REACTIVITY.md, "A ref into a
        // view keeps the whole view"): a build that shows no library grid lets go of the last one.
        if (_stage == ApertureStage.Connect || Current.View != ApertureView.Library) LetGoOfGrid();

        // The player is a sheet over everything, so the view underneath keeps its state
        // (and its scroll position) while a film plays. It goes up the moment Play is
        // pressed — before the server has answered — because the wait is part of playing
        // and belongs on the sheet, not as a frozen library behind a spinner-less pause.
        if (_playingItem is not null)
        {
            var sheet = BuildPlayerSheet();
            sheet.Key = "player";
            root.AddChild(sheet);
        }

        if (_toasts.Build() is { } toast)
        {
            toast.Key = "toast";
            root.AddChild(toast);
        }
        return root;
    }

    private Element BuildBrowsing()
    {
        // The request server rides along with the library: reopened from its stored
        // session once the library is up, and asked for its waiting count for the rail. Not
        // offline, where there is no server to pair it with.
        if (!IsOffline)
        {
            EnsureRequestServer();
            EnsurePendingCount();
            EnsureIssueCounts();
            EnsureMyIssues();
            // New seasons of series watched through: on whatever page is open, so the row is ready
            // when Home is next drawn (ApertureApp.NewSeasons.cs).
            EnsureSeasonWatch();
            EnsureMetadataPermission();
        }

        var row = Flex.Row(gap: 0).FlexGrow(1).AlignItems(AlignItems.Stretch);
        row.AddChild(PlaceRail().FlexShrink(0));

        _cursorListSet = false;
        var view = Current.View switch
        {
            ApertureView.Library => BuildLibraryView(Current),
            ApertureView.Detail => BuildDetailView(Current),
            ApertureView.Person => BuildPersonView(Current),
            ApertureView.Favourites => BuildFavouritesView(),
            ApertureView.ContinueWatching => BuildContinueWatchingView(),
            ApertureView.NextUp => BuildNextUpView(),
            ApertureView.Search => BuildSearchView(),
            ApertureView.Settings => BuildSettingsView(),
            ApertureView.Discover => BuildDiscoverView(),
            ApertureView.DiscoverTitle => BuildDiscoverTitleView(Current),
            ApertureView.DiscoverGenre => BuildDiscoverGenreView(Current),
            ApertureView.DiscoverCompany => BuildDiscoverCompanyView(Current),
            ApertureView.DiscoverAll => BuildDiscoverAllView(Current),
            ApertureView.DiscoverGenres => BuildDiscoverGenresView(Current),
            ApertureView.DiscoverCompanies => BuildDiscoverCompaniesView(Current),
            ApertureView.DiscoverPerson => BuildDiscoverPersonView(Current),
            ApertureView.Requests => BuildRequestsView(),
            ApertureView.Issues => BuildIssuesView(),
            ApertureView.Issue => BuildIssueView(Current),
            ApertureView.Downloads => BuildDownloadsView(),
            ApertureView.Metadata => BuildMetadataView(Current),
            // Offline there is no Home: the downloads are what there is.
            _ when IsOffline => BuildDownloadsView(),
            _ => BuildHomeView(),
        };
        // A view with no cards (an item's page, Settings) walks nothing: left as it was, the arrows
        // walked the last view's cards out of sight, and Enter and Space opened and played them.
        if (!_cursorListSet) SetCursorList("", [], 1);
        view.Key = ViewKey(Current.View);
        row.AddChild(view.FlexGrow(1));
        return row;
    }

    // ── Title bar ────────────────────────────────────────────────────────

    /// <summary>The wordmark, the server and who is signed in, and the window's buttons. Built
    /// from <paramref name="shows"/> alone, the value the title bar part compares
    /// (ApertureApp.Parts.cs).</summary>
    private Element BuildTitleBar(in TitleBarShows shows)
    {
        var bar = Flex.Row(gap: 0)
            .Height(Halide.TitleBarHeight).FlexShrink(0)
            .AlignItems(AlignItems.Stretch)
            .Background(Halide.Surface)
            .BorderColor(Halide.Border).BorderWidth(new Thickness(0, 0, 1, 0));

        // On a phone the server's name gives way to who is signed in, the door to Settings; a narrow
        // window has no room for it at all.
        var left = Flex.Row(gap: Halide.S3).FlexShrink(Halide.Phone ? 1 : 0).AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, 0, 0, Halide.S4));
        left.AddChild(Ui.Wordmark(12f, Halide.TextMuted).FlexShrink(0));
        if (shows.Server is { } server && !Halide.Narrow)
        {
            // Decoration: TalkBack said "middle dot" between the app's name and the server's.
            var dot = Text.New("·").FontSize(12f).TextColor(Halide.TextFaint);
            dot.AccessibilityHidden = true;
            left.AddChild(dot);
            left.AddChild(Ui.Line(server.Name, 12f, Halide.TextDim).FlexShrink(1));
        }
        left.WindowDrag();
        bar.AddChild(left);

        var right = Flex.Row(gap: 0).FlexGrow(1).FlexShrink(Halide.Narrow ? 1 : 0).AlignItems(AlignItems.Center);
        right.AddChild(Flex.Row(gap: 0).FlexGrow(1).AlignSelf(AlignSelf.Stretch).WindowDrag());

        if (shows.User is { } signedIn)
        {
            var who = Flex.Row(gap: 6).AlignItems(AlignItems.Center)
                .Padding(new Thickness(3, Halide.S2, 3, Halide.S2))
                .CornerRadius(Halide.Radius1)
                .Cursor(CursorType.Pointer)
                .Tooltip($"Signed in as {signedIn.Name} — settings")
                .AccessibleRole(AccessibilityRole.Button)
                .AccessibleName($"Signed in as {signedIn.Name}")
                .AutomationId("titlebar-user");
            who.AddChild(Ui.Icon(Icons.User, 14f, Halide.TextMuted));
            who.AddChild(Ui.Line(signedIn.Name, 12f, Halide.TextDim).FlexShrink(1));
            who.Pressable(() => Navigate(new Route(ApertureView.Settings)));
            who.HoverBg(Halide.Raised);
            right.AddChild(who);
            right.AddChild(Box.New().Width(Halide.S3));
        }

        // The window's own buttons, where the app has a window to minimise and close: not on
        // Android, where the system's Home, Back and recents do it, nor in a phone's look elsewhere.
        if (!OperatingSystem.IsAndroid() && !Halide.Phone)
        {
            var controls = Flex.Row(gap: 0).AlignItems(AlignItems.Stretch);
            controls.AddChild(WinButton(Icons.WinMinimize, "Minimize", () => _window.Minimize(), Halide.Raised));
            // Flagged so the Windows custom frame reports HTMAXBUTTON and Windows 11 shows its
            // Snap Layouts flyout on hover.
            controls.AddChild(WinButton(Icons.WinMaximize, "Maximize", () => _window.ToggleMaximize(), Halide.Raised)
                .WindowMaximizeButton());
            // Asked, not done: a download running asks first (ApertureApp.Downloads.cs).
            controls.AddChild(WinButton(Icons.WinClose, "Close", () => _window.RequestClose(), new Color(232, 17, 35)));
            right.AddChild(controls);
        }

        bar.AddChild(right);
        return bar;
    }

    private BoxElement WinButton(string glyph, string tooltip, Action onClick, Color hoverBg)
    {
        // No pointer cursor — Windows caption buttons keep the arrow. Nor a Tab stop, as a
        // native window's are not: the system's keys (Alt+F4, Win+↑/↓) do what they do.
        var b = Flex.Row(gap: 0).Width(46).Height(Halide.TitleBarHeight)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Tooltip(tooltip)
            .AccessibleRole(AccessibilityRole.Button).AccessibleName(tooltip);
        b.AddChild(Ui.Icon(glyph, 13f, Halide.Alpha(Halide.Text, 0.75)));
        b.On<ClickEvent>(_ => onClick());
        return b.HoverBg(hoverBg);
    }

    // ── Rail ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Home, one button per library, then search and settings at the foot. The libraries
    /// are on the rail rather than behind a menu because a media server has two or three
    /// of them and they are the app's top-level nouns — keys 2… land on them in the order
    /// the server lists them. Built from <paramref name="shows"/>, the value the rail part
    /// compares, and its doors, each a part of its own lit by the light (ApertureApp.Parts.cs),
    /// so nothing it shows can move without one of the two moving.
    /// </summary>
    private Element BuildRail(in RailShows shows)
    {
        var rail = Flex.Column(gap: Halide.S1).FlexShrink(0)
            .Width(Halide.RailWidth)
            .Padding(new Thickness(Halide.S2, 0, Halide.S2, 0))
            .AlignItems(AlignItems.Center)
            .Background(Halide.Surface)
            .BorderColor(Halide.Border).BorderWidth(new Thickness(0, 1, 0, 0));
        // The doors at the top and the ones at the foot. A phone's window can be lower than all of them
        // together (turned, or at a large font size), where the last ones were off the screen: each
        // group scrolls there, the foot only once the top is down to two doors.
        Element top = rail, foot = rail;
        if (Halide.Phone)
        {
            rail.AlignItems(AlignItems.Stretch);
            top = DoorsThatScroll(rail, "doors-top", out var above);
            above.FlexGrow(1).FlexShrink(1000).MinHeight(Dimension.Px(100));
            foot = DoorsThatScroll(rail, "doors-foot", out var below);
            below.FlexShrink(1);
        }

        StartDoors();
        // Offline there is no Home, no library and nothing to search: the downloads and Settings.
        if (!shows.Offline)
            top.AddChild(PlaceDoor(ref _homeDoor, RailDoor.Home,
                door => RailButton(Icons.Home, "Home", "1", active: IsLit(door), onClick: () => GoHome())).FlexShrink(0));

        for (int i = 0; i < shows.Libraries.Count; i++)
            top.AddChild(PlaceDoor(LibraryDoor(i), new RailLight(RailDoor.Library, shows.Libraries[i].Id)).FlexShrink(0));

        // The request server's two doors, under the libraries they fill — and only when one
        // is connected: a rail button that leads to "connect something first" is furniture.
        if (shows.Requests is { } user)
        {
            top.AddChild(Box.New().Height(Halide.S2));
            top.AddChild(PlaceDoor(ref _discoverDoor, RailDoor.Discover, door => RailButton(Icons.Discover, "Discover", "",
                active: IsLit(door),
                onClick: () => Navigate(new Route(ApertureView.Discover)))).FlexShrink(0));
            top.AddChild(PlaceDoor(ref _requestsDoor, RailDoor.Requests, BuildRequestsDoor).FlexShrink(0));
            if (user.CanSeeIssues || CanReport(user))
                top.AddChild(PlaceDoor(ref _issuesDoor, RailDoor.Issues, BuildIssuesDoor).FlexShrink(0));
        }

        if (!Halide.Phone) rail.AddChild(Box.New().FlexGrow(1));
        // Once anything is downloaded or on its way (ApertureApp.Downloads.cs).
        if (shows.Downloads)
            foot.AddChild(PlaceDoor(ref _downloadsDoor, RailDoor.Downloads, door => RailButton(Icons.DownloadsDoor, "Downloads", "",
                active: IsLit(door),
                onClick: () => Navigate(new Route(ApertureView.Downloads)))).FlexShrink(0));
        if (!shows.Offline)
        {
            foot.AddChild(PlaceDoor(ref _favouritesDoor, RailDoor.Favourites, door => RailButton(Icons.FavoriteOn, "Favourites", "0",
                active: IsLit(door),
                onClick: () => Navigate(new Route(ApertureView.Favourites)))).FlexShrink(0));
            foot.AddChild(PlaceDoor(ref _searchDoor, RailDoor.Search, door => RailButton(Icons.Search, "Search", "/",
                active: IsLit(door),
                onClick: () => Navigate(new Route(ApertureView.Search)))).FlexShrink(0));
        }
        foot.AddChild(PlaceDoor(ref _settingsDoor, RailDoor.Settings, door => RailButton(Icons.Settings, "Settings", "",
            active: IsLit(door),
            onClick: () => Navigate(new Route(ApertureView.Settings)))).FlexShrink(0));
        foot.AddChild(Box.New().Height(Halide.S2));
        // Passive: it acts on a D-pad only, and only by moving the focus, which draws (the window's own
        // rule); as an ordinary handler every key in the rail drew a frame, an arrow at the grid's end too.
        rail.OnPassive(_railKey ??= OnRailKey);
        return rail;
    }

    /// <summary>A group of the rail's doors that scrolls when the rail is lower than its doors: the
    /// column the doors go into.</summary>
    private static Element DoorsThatScroll(Element rail, string key, out ScrollViewElement scroll)
    {
        scroll = ScrollView.Vertical();
        scroll.Key = key;
        var doors = Flex.Column(gap: Halide.S1).AlignItems(AlignItems.Center);
        scroll.AddChild(doors);
        rail.AddChild(scroll);
        return doors;
    }

    /// <summary>A library's door, from the library in its slot as the rail last built. A slot the
    /// rail has since left builds nothing; the rail builds again in the same pass.</summary>
    private Element BuildLibraryDoor(RailDoorPart door, int slot)
    {
        var libraries = _railShown.Libraries;
        if (slot >= libraries.Count) return Box.New();
        var lib = libraries[slot];
        var id = lib.Id;
        // 1 is Home; 2… are the libraries in the order the rail lists them.
        string num = slot + 2 <= 9 ? (slot + 2).ToString() : "";
        return RailButton(Icons.ForLibrary(lib.Kind), lib.Name, num, active: IsLit(door),
            onClick: () => Navigate(new Route(ApertureView.Library, id, lib.Name)));
    }

    private Element BuildRequestsDoor(RailDoorPart door)
    {
        if (_railShown.Requests is not { } user) return Box.New();
        return RailButton(Icons.Requests, "Requests", "",
            active: IsLit(door),
            onClick: () => Navigate(new Route(ApertureView.Requests)),
            badge: user.CanManageRequests && _railShown.Waiting > 0 ? _railShown.Waiting : 0);
    }

    private Element BuildIssuesDoor(RailDoorPart door)
    {
        // Everyone's reports are for whoever looks after the library; the badge only for
        // someone who can do something about them.
        if (_railShown.Requests is { CanSeeIssues: true } reader)
            return RailButton(Icons.Report, "Issues", "",
                active: IsLit(door),
                onClick: () => Navigate(new Route(ApertureView.Issues)),
                badge: reader.CanManageIssues ? _railShown.Open : 0, badgeWord: "open");
        // Someone who files reports but may not read everyone's: their own, and a
        // badge for the ones answered or resolved since they last looked.
        if (_railShown.Requests is { } reporter && CanReport(reporter))
            return RailButton(Icons.Report, "Your reports", "",
                active: IsLit(door),
                onClick: () => Navigate(new Route(ApertureView.Issues)),
                badge: _railShown.News, badgeWord: "new");
        return Box.New();
    }

    private Action<KeyDownEvent>? _railKey;

    /// <summary>
    /// Gives the keyboard to the page's content where it was left: the cursor's card when it is on
    /// screen. False when there is none (a page with no cards, a list still loading). For a D-pad's
    /// Right from the rail, and its OK on the door of the page already open.
    /// </summary>
    private bool FocusPageContent()
    {
        if (_cursorCard.Current is not { IsHosted: true } card || !_window.IsInTree(card)) return false;
        card.Focus();
        RevealCursorCard(laidOut: true);
        return true;
    }

    /// <summary>
    /// On a D-pad (<see cref="Window.ArrowKeysMoveFocus"/>) Up and Down walk the rail's doors in its
    /// order, as a TV app's side rail keeps the D-pad in it: the lower doors sit at the window's foot,
    /// and the nearest thing below the last upper door was a shelf's menu button, which the window's
    /// own rule picks. At either end the key is left to the window.
    /// </summary>
    private void OnRailKey(KeyDownEvent e)
    {
        if (!_window.ArrowKeysMoveFocus || e.Key is not (KeyCode.Up or KeyCode.Down or KeyCode.Right) || e.Handled
            || (e.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0)
            return;
        // Right goes back to where the page was left, the cursor's card, as a TV app's side rail
        // returns to the content: by the window's rule it went to whatever sat level with the door, a
        // shelf's arrows from the top doors. A page with no cursor's card on screen leaves it to the rule.
        if (e.Key == KeyCode.Right)
        {
            if (FocusPageContent()) e.StopPropagation = true;
            return;
        }
        var doors = new List<Element>();
        Doors(e.CurrentTarget, doors);
        int at = doors.FindIndex(d => ReferenceEquals(d, _window.FocusedElement));
        int next = at + (e.Key == KeyCode.Down ? 1 : -1);
        if (at < 0 || next < 0 || next >= doors.Count) return;
        doors[next].Focus();
        e.StopPropagation = true;

        static void Doors(Element e, List<Element> into)
        {
            if (e.IsFocusable && e.TabIndex >= 0 && e.AutomationId?.StartsWith("rail-", StringComparison.Ordinal) == true)
                into.Add(e);
            foreach (var child in e.Children) Doors(child, into);
        }
    }

    private Element RailButton(string glyph, string label, string key, bool active, Action onClick, int badge = 0,
        string badgeWord = "waiting")
    {
        var fg = active ? Halide.Accent : Halide.TextMuted;
        // No digit to press on a phone or a TV's remote: neither drawn nor named.
        if (!Ui.HasKeyboard) key = "";
        var name = key.Length > 0 ? $"{label} ({key})" : label;
        if (badge > 0) name += $", {badge} {badgeWord}";
        var b = Flex.Column(gap: 2)
            .Width(Halide.Narrow ? 40 : 48).Height(Halide.Narrow ? 40 : 48).FlexShrink(0)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .CornerRadius(Halide.Radius1)
            // The edge is reserved (transparent) when inactive so activation never shifts
            // the glyph by two pixels.
            .BorderColor(active ? Halide.Accent : Color.Transparent)
            .BorderWidth(new Thickness(2, 0, 0, 0))
            .Cursor(CursorType.Pointer)
            .Tooltip(name)
            .AccessibleRole(AccessibilityRole.Button)
            .AccessibleName(name)
            .AutomationId("rail-" + label.ToLowerInvariant().Replace(' ', '-'));
        if (active) b.Background(Halide.Tint(Halide.Accent));
        // One of a set, the lit one said as selected: TalkBack read every door the same, and which
        // view is open was only drawn.
        b.AccessibleSelected = active;
        b.AddChild(Ui.Icon(glyph, 18f, fg));
        if (key.Length > 0)
            b.AddChild(Ui.Mono(key, 9f, active ? Halide.Alpha(Halide.Accent, 0.85) : Halide.TextFaint));
        if (badge > 0)
        {
            // A count, top-right: requests waiting on someone who can approve them.
            var dot = Box.New().Height(15).Padding(new Thickness(0, 4, 0, 4))
                .CornerRadius(7.5f).Background(Halide.Accent)
                .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
                .Children(Ui.Mono(badge > 99 ? "99+" : badge.ToString(), 9f, new Color(35, 23, 4)));
            dot.IsHitTestVisible = false;
            dot.Position.Type = PositionType.Absolute;
            dot.Position.Right = Dimension.Px(3);
            dot.Position.Top = Dimension.Px(4);
            b.AddChild(dot);
        }
        b.Pressable(onClick);
        if (!active) b.HoverBg(Halide.Raised);
        return b;
    }

    // ── Keys ─────────────────────────────────────────────────────────────

    private void HandleKeyDown(KeyDownEvent e)
    {
        // While the sheet is up the film has the keyboard. The transport overlay owns the
        // full key map — but only once it has focus, which it takes on a click; these three
        // are the ones someone reaches for without clicking the picture first. Escape works
        // during the opening wait too, which is when someone is most likely to press it.
        if (_playingItem is not null)
        {
            // Typing a problem report over the film: the text field has the keys, and a
            // space in "out of sync" must not pause it. Escape closes the report, not the film.
            if (e.Target is TextInputElement or TextAreaElement)
            {
                if (e.Key == KeyCode.Escape && _reportOpen)
                {
                    CloseReport();
                    e.Handled = true;
                }
                return;
            }
            // A key something over the film took: Escape that closed the chapter list, Space or
            // Enter that pressed a button or a row. It stopped the film, or paused it, as well.
            if (e.Handled) return;
            // Matched exactly (see Shortcuts): these answered to any modifier, so Ctrl+F made
            // the film full screen and Ctrl+Q opened the queue.
            switch (Shortcuts.Find(e, "Player")?.Id)
            {
                case "player.stop" when _reportOpen:
                    CloseReport();
                    e.Handled = true;
                    break;
                case "player.stop":
                    StopPlayback(report: true);
                    e.Handled = true;
                    break;
                case "player.play":
                    _player?.TogglePlay();
                    e.Handled = true;
                    break;
                case "player.fullscreen":
                    ToggleFullscreen();
                    e.Handled = true;
                    break;
                case "player.chapters":
                    ToggleChapters();
                    e.Handled = true;
                    break;
                case "player.queue":
                    ToggleQueue();
                    e.Handled = true;
                    break;
                case "player.skip" when Skip():
                    e.Handled = true;
                    break;
                // Page keys step chapters without opening anything — the transport keys
                // the overlay owns are all taken, and these two are idle in a player.
                case "player.nextChapter":
                    StepChapter(1);
                    e.Handled = true;
                    break;
                case "player.previousChapter":
                    StepChapter(-1);
                    e.Handled = true;
                    break;
                // A remote's next and previous: through the queue while one runs, else the chapters.
                case "player.next":
                    if (QueueIsRunning && QueueNext is not null) PlayQueueAt(QueueIndex + 1);
                    else StepChapter(1);
                    e.Handled = true;
                    break;
                case "player.previous":
                    if (QueueIsRunning && QueueIndex > 0) PlayQueueAt(QueueIndex - 1);
                    else StepChapter(-1);
                    e.Handled = true;
                    break;
            }
            return;
        }
        if (_stage == ApertureStage.Connect) return;

        // The shelves take the arrows, Enter and Space — but only when the keyboard is not
        // in a text field, where they mean what they always mean, and only a key nothing else
        // took: Space on a button pressed the button and played the card under the cursor too.
        if (!e.Handled && !e.TargetTakesText && e.Target is not TextInputElement && CursorHasTheKeyboard()
            && HandleCursorKey(e))
        {
            e.Handled = true;
            return;
        }

        switch (Shortcuts.Find(e, "Browse")?.Id)
        {
            case "browse.back":
                // Backspace in a text field is the field's: it erased a character and went back
                // as well, out of Search or away from a half-written reply. Escape still goes back.
                if (e.Key == KeyCode.Backspace && e.Target is TextInputElement or TextAreaElement) return;
                if (GoBack()) e.Handled = true;
                return;
            case "browse.forward":
                if (GoForward()) e.Handled = true;
                return;
            case "browse.search" when !IsOffline:
                Navigate(new Route(ApertureView.Search));
                e.Handled = true;
                return;
            case "browse.favourites" when !IsOffline:
                Navigate(new Route(ApertureView.Favourites));
                e.Handled = true;
                return;
            case "browse.refresh":
                Refresh();
                e.Handled = true;
                return;
        }

        // 1 is Home; 2… are the libraries in the order the rail lists them.
        int digit = Shortcuts.Pressed("browse.library", e) && e.Digit is { } d ? d - 1 : -1;
        if (digit is >= 0 and <= 8)
        {
            if (digit == 0) { GoHome(); e.Handled = true; return; }
            var libs = Libraries;
            int index = digit - 1;
            if (index < libs.Count)
            {
                Navigate(new Route(ApertureView.Library, libs[index].Id, libs[index].Name));
                e.Handled = true;
            }
        }
    }

    /// <summary>Drops every cached list and re-asks the server — F5, and what the views'
    /// own refresh buttons call.</summary>
    internal void Refresh()
    {
        _dataGeneration++;
        _gridItems.Clear();
        _gridKey = null;
        // The page kept for Back shows the data being dropped (ApertureApp.KeptPage.cs).
        DropKeptPage();
        // F5 is also "look for new seasons now", before the watch's first look is due — and for
        // seasons out but not in the library, with a request server connected.
        _seasonLookArmed = _library is not null;
        if (_requestServer is not null) _ = LookForOutSeasonsAsync();
        Rerender();
    }

    /// <summary>Says something, briefly, at the bottom of the window; for <paramref name="seconds"/>
    /// when given (a long sentence), or longer when it carries an action.</summary>
    internal void Flash(string message, ToastSeverity severity = ToastSeverity.None,
        (string Label, Action Run)? action = null, float? seconds = null) =>
        _toasts.Flash(message, severity, action, seconds ?? (action is null ? null : 6f));

    /// <summary>The failure copy for a call that did not work, as a toast.</summary>
    internal void FlashFailure(ApertureFailure failure, string what = "That")
    {
        var host = _library?.Server.Host ?? "the server";
        Flash(failure.UserMessage(host, what), ToastSeverity.Error);
        // A token that stopped working mid-session is the one failure that has to change
        // what the window shows: everything else is a retry, this one is a sign-in.
        if (failure.Kind == ApertureFailureKind.Unauthorized) SignOut(keepAccount: true);
    }

    private bool _disposed;

    public void Dispose()
    {
        // Twice is once: Android's host ends the app through DisposeKeepingDownloads, its caller's
        // using block too.
        if (_disposed) return;
        _disposed = true;
        StopPlayback(report: true);
        // Closing the window is the ordinary way to stop watching, so the resume point has
        // to survive it: give the report its moment before the connection goes.
        WaitForStopReport();
        StopQuickConnectTimer();
        StopProgressTimer();
        StopArrivalWatch();
        StopSeasonWatch();
        ForgetRefreshes();
        DropKeptPage();
        _quickConnectCts?.Cancel();
        _quickConnectCts?.Dispose();
        _quickConnectCts = null;
        _posters.Dispose();
        _requestServer?.Dispose();
        _requestServer = null;
        // Android hands a queue with work in it on, with the session it downloads with.
        if (!_keepDownloads || (_handoff = HandOffDownloads()) is null) CloseDownloads();
        if (_downloadPlatform is not null) _window.CloseRequested -= OnCloseRequested;
        _library?.Dispose();
        _library = null;
    }
}
