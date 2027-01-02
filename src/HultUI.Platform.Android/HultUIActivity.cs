using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Org.Libsdl.App;
using Log = Android.Util.Log;

namespace HultUI.Platform.Android;

/// <summary>
/// The activity a HultUI app's own activity derives from (docs/design/ANDROID-PLATFORM.md §2).
/// SDL's activity underneath loads SDL, makes the surface the app draws into, and calls
/// <see cref="RunApp"/> on its own thread, which is HultUI's UI thread for the life of the
/// process. What every app would otherwise write is done here: SDL's entry, the platform's
/// services, and Android's default focus highlight, which washes the app white after typing
/// and Back.
/// </summary>
/// <example>
/// <code>
/// [Activity(Label = "Aperture", MainLauncher = true, Exported = true, Theme = HultUIActivity.DefaultTheme,
///     ConfigurationChanges = HultUIActivity.ConfigurationChanges, LaunchMode = HultUIActivity.LaunchMode)]
/// public sealed class MainActivity : HultUIActivity
/// {
///     protected override void RunApp()
///     {
///         using var app = new HultUI.Application("Aperture");
///         app.SetRoot(new ApertureApp(app, app.PrimaryWindow).Mount());
///         app.Run();
///     }
/// }
/// </code>
/// </example>
public abstract class HultUIActivity : SDLActivity
{
    /// <summary>
    /// SDL's recommended set, for the <c>[Activity]</c> attribute: SDL handles these changes
    /// itself, and an activity Android re-created on rotation or a keyboard plugged in would start
    /// a second SDL. A constant, so it fits the attribute.
    ///
    /// The last three are the system's bold text, a grammatical gender the app asks for, and the
    /// system's colours (a wallpaper, a theme colour, a contrast level). .NET for Android's manifest
    /// generator does not know them and leaves them out, so the package's build step writes them
    /// into the manifest (HultUI.Platform.Android.targets).
    /// </summary>
#pragma warning disable CA1416 // bits for the manifest: an older Android passes over the ones it does not know
    public const ConfigChanges ConfigurationChanges =
        ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden
        | ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density
        | ConfigChanges.FontScale | ConfigChanges.Locale | ConfigChanges.LayoutDirection
        | ConfigChanges.FontWeightAdjustment | ConfigChanges.GrammaticalGender | ConfigChanges.AssetsPaths;
#pragma warning restore CA1416

    /// <summary>
    /// One activity per task, for the <c>[Activity]</c> attribute. SDL quits the process when
    /// Android creates the activity a second time. With the default launch mode, Android does
    /// that whenever an app's task was started by another intent: the TV's launcher returning to
    /// an app adb started, a voice launch, or a store's Open button. Each of those then stacks
    /// a new activity on the old one, and the app restarts instead of resuming. With
    /// <c>SingleTask</c>, every launch brings back the one activity, and its new intent goes
    /// to <c>OnNewIntent</c>. Not <c>SingleInstance</c>, as in SDL's template: that runs every
    /// activity the app starts in a task of its own, and Android cancels the result an
    /// activity started for a result would have returned.
    /// </summary>
    public const LaunchMode LaunchMode = global::Android.Content.PM.LaunchMode.SingleTask;

    /// <summary>A theme with no action bar, for the <c>[Activity]</c> attribute. Android draws the
    /// app edge to edge; HultUI keeps content inside <c>Window.SafeArea</c>. Not called
    /// <c>Theme</c>: that would hide the activity's own <c>Theme</c> (Android's
    /// <c>Resources.Theme</c>) from an app's code.</summary>
    public const string DefaultTheme = "@android:style/Theme.Material.NoActionBar";

    private const string Tag = "HultUI";

    /// <summary>The <c>AppContext</c> data the Java VM's pointer goes in, as a long. HultUI.Media.Mpv
    /// reads the same name; neither assembly references the other.</summary>
    internal const string JavaVmSlot = "HultUI.Android.JavaVM";

    /// <summary>
    /// Builds and runs the app: make the <c>HultUI.Application</c>, set its root, and
    /// <c>Run()</c> it. Called on SDL's thread once the surface exists; returning ends the
    /// activity.
    /// </summary>
    protected abstract void RunApp();

    /// <summary>Only SDL itself: the app is managed, so there is no native "main" library.</summary>
    protected sealed override string[] GetLibraries() => ["SDL3"];

    // A password manager's view of the text fields (docs/design/AUTOFILL.md); made as the activity is.
    private AndroidAutofill? _autofill;

    /// <summary>SDL's surface, as <see cref="HultUISurface"/>: the text fields are its virtual views
    /// for Android's autofill. SDL's own <c>onCreate</c> asks for it.</summary>
    protected sealed override SDLSurface CreateSDLSurface(global::Android.Content.Context? context)
    {
        _autofill ??= new AndroidAutofill(this);
        var surface = new HultUISurface(context ?? this, _autofill);
        _autofill.SetHost(surface);
        _surface = surface;
        return surface;
    }

    private HultUISurface? _surface;

    /// <summary>
    /// SDL's keyboard view, made here before SDL makes it, with the surface's autofill id
    /// (docs/design/AUTOFILL.md §6). A password manager that offers its logins in the keyboard's
    /// strip (Proton Pass) is asked for them only once the keyboard has said what it can show, and
    /// the keyboard says so only for the field it types into: Android compares the keyboard view's
    /// autofill id with the field's host view, not its virtual child. With SDL's own view, another
    /// id, the keyboard never answered and the password manager was never asked (Android 17,
    /// SwiftKey, a Galaxy S25). SDL makes its view only when it has none, and adds it to its
    /// layout; this one is that view, hidden until SDL's first show. The surface comes first in
    /// the layout, so a fill finds the surface by the id they share.
    ///
    /// The view also keeps the keyboard's copy of the focused field (docs/design/SOFT-KEYBOARD.md
    /// §11): HultUI's window tells it the field's text and selection
    /// (<see cref="global::HultUI.Platform.SDL3.SDL3Window.TextInputSynced"/>), and the keyboard's
    /// edits come back to the window through SDL's queue (<see cref="KeyboardEdits"/>).
    /// </summary>
    private void MakeKeyboardView()
    {
        if (MLayout is not { } layout || _surface?.AutofillId is not { } id) return;
        try
        {
            // SDL's static mTextEdit, which the binding leaves out, through reflection, which Android
            // allows an app's own classes. The view is SDL's, subclassed in SDL's package
            // (Java/org/libsdl/app/HultUIKeyboardView.java) for its package-private constructor;
            // its input connection's own text tells autofill nothing (docs/design/AUTOFILL.md §8).
            var textEdit = Java.Lang.Class.FromType(typeof(SDLActivity)).GetDeclaredField("mTextEdit");
            textEdit.Accessible = true;
            if (textEdit.Get(null) is not null) return;
            var view = new HultUIKeyboardView(this);
            // Before it is attached: Android refuses an attached view a new id.
            view.AutofillId = id;
            view.Visibility = ViewStates.Gone;
            layout.AddView(view, new global::Android.Widget.RelativeLayout.LayoutParams(0, 0));
            textEdit.Set(null, view);
            view.SetEditListener(new KeyboardEdits());
            global::HultUI.Platform.SDL3.SDL3Window.TextInputSynced = (text, start, end, seen) => view.Sync(text, start, end, seen);
            Log.Info(Tag, "keyboard: SDL's keyboard view shares the surface's autofill id and keeps the field's text");
        }
        catch (Java.Lang.Exception e)
        {
            // SDL's own view then, as before: a password manager may still show its list, and the
            // keyboard knows only what it typed.
            Log.Warn(Tag, "keyboard: SDL's keyboard view could not be made: " + e.Message);
        }
    }

    /// <summary>The keyboard's edits of its copy of the field, from the keyboard view on Android's UI
    /// thread, on to HultUI's window through SDL's queue (docs/design/SOFT-KEYBOARD.md §11).</summary>
    private sealed class KeyboardEdits : Java.Lang.Object, HultUIKeyboardView.IEditListener
    {
        public void OnEdit(int seq, int baseLength, int baseHash, int start, int end, string? text,
            int selectionStart, int selectionEnd) =>
            global::HultUI.Platform.SDL3.SDL3Window.PostInputMethodEdit(seq, baseLength, baseHash, start, end,
                text ?? "", selectionStart, selectionEnd);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // The process's Java VM, for native code that needs it and cannot ask for it: FFmpeg's
        // MediaCodec decoders inside libmpv (HultUI.Media.Mpv's Mpv.GiveJavaVm). Android 12 and
        // later hand it to anyone through JNI_GetCreatedJavaVMs; Android 10 and 11 keep that in
        // libraries an app cannot load, and without the VM the video decoded through a copy.
        AppContext.SetData(JavaVmSlot, (long)Java.Interop.JniEnvironment.Runtime.InvocationPointer);
        // A device navigated by a D-pad with no touch screen (a TV, a set-top box): its windows' arrows
        // move the focus (Window.ArrowKeysMoveFocus, docs/design/DPAD-FOCUS.md). Before the app runs,
        // which makes its windows on SDL's thread once the surface exists.
        if (Resources?.Configuration is { } config)
            HultUI.Window.DefaultArrowKeysMoveFocus = config.Navigation == global::Android.Content.Res.Navigation.Dpad
                && config.Touchscreen == global::Android.Content.Res.TouchScreenType.Notouch;
        // The services that need only a Context (HultUIInitializer registers them first in every
        // process; this covers an app whose manifest left the provider out).
        HultUIInitializer.Register(this);
        // Less motion, more contrast, the font size: before SDL starts the app, which reads them.
        _preferences = new AndroidDesktopPreferences(this);
        base.OnCreate(savedInstanceState);
        // Runtime permissions (docs/design/PERMISSIONS.md): made before the first resume, which lets
        // questions be asked.
        _permissions = new AndroidPermissions(this);
        // Notifications (docs/design/NOTIFICATIONS.md §5): the scheduled ones' alarms set again, which
        // a force-stop removed, and a tap or a button's press that started the app.
        AndroidNotifier.Restore(this);
        if (IsFirstDelivery(Intent, savedInstanceState))
        {
            AndroidNotifier.Tapped(Intent);
            // A tap on a home-screen widget that opens the app (docs/design/WIDGETS.md §5.3).
            AndroidWidgets.Opened(Intent);
        }
        // Android 8+ draws a translucent highlight over a focused view that is not in touch
        // mode. SDLSurface keeps the focus, so after text typed as key events and Back the whole
        // app sat under a 12 % white wash (spikes/AndroidHello, finding 7).
        if (Window?.DecorView is { } decor) DisableFocusHighlight(decor);
        // A password manager's logins in the keyboard's strip (docs/design/AUTOFILL.md §6), and the
        // keyboard's copy of the field (docs/design/SOFT-KEYBOARD.md §11).
        MakeKeyboardView();
        // The safe area HultUI lays out in: the bars and the cutout, as they arrive and change.
        FindViewById(global::Android.Resource.Id.Content)?.SetOnApplyWindowInsetsListener(new ContentInsetsListener());
        // The keyboard's area is HultUI's to keep clear (Window.KeyboardInset). Under the default,
        // adjust-pan, Android moved the whole window down by the status bar when the keyboard came
        // up, to reveal SDL's hidden edit view at the window's corner: drawn and touched 49 DIP
        // lower than HultUI laid out (measured on the emulator). On an edge-to-edge window
        // adjust-resize neither resizes nor pans; it only reports the inset.
        Window?.SetSoftInputMode(SoftInput.AdjustResize);
        FollowPeakRefreshRate();
        // A TV (docs/design/TV-VIDEO.md §3, §4): drawn at its panel's resolution, and in HDR10 while an
        // HDR video is on screen where the display takes it.
        if (HultUI.Window.DefaultArrowKeysMoveFocus)
        {
            DrawAtPanelSize();
            ShowHdrVideoAsHdr10();
        }
        // Focus moved to another kind of field with the keyboard up (docs/design/SOFT-KEYBOARD.md
        // §8): SDL sends Java no new type while its keyboard shows. SDL's own show task stores
        // it, and the keyboard reads it when its input restarts, which is posted after the task.
        global::HultUI.Platform.SDL3.SDL3Window.TextInputSwitched = (inputType, area) =>
        {
            ShowTextInput(inputType, area.x, area.y, area.w, area.h);
            RunOnUiThread(() =>
            {
                if (CurrentFocus is { } editor && GetSystemService(InputMethodService) is global::Android.Views.InputMethods.InputMethodManager keyboard)
                    keyboard.RestartInput(editor);
            });
        };
    }

    /// <summary>
    /// Whether <paramref name="intent"/> is new to the app: false when the activity is rebuilt from its
    /// saved state (its process ended in the background) or reopened from the recent apps. Android then
    /// hands <c>OnCreate</c> the intent that first started it, with the extras it had then, so a tap or
    /// press that started the app would be delivered again; one that brings it back comes through
    /// <c>OnNewIntent</c> (docs/design/NOTIFICATION-BUTTONS.md §14).
    /// </summary>
    internal static bool IsFirstDelivery(global::Android.Content.Intent? intent, Bundle? savedInstanceState) =>
        intent is not null && savedInstanceState is null
        && (intent.Flags & global::Android.Content.ActivityFlags.LaunchedFromHistory) == 0;

    /// <summary>The app brought back by an intent (one activity per task, <see cref="LaunchMode"/>): a
    /// tap on a notification while it runs.</summary>
    protected override void OnNewIntent(global::Android.Content.Intent? intent)
    {
        base.OnNewIntent(intent);
        AndroidNotifier.Tapped(intent);
        AndroidWidgets.Opened(intent);
    }

    private AndroidDesktopPreferences? _preferences;

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        _preferences?.Read(newConfig);
    }

    // Runtime permissions behind HultUI.Permissions; told of the activity's life below.
    private AndroidPermissions? _permissions;

    protected override void OnResume()
    {
        base.OnResume();
        _permissions?.Resumed();
    }

    protected override void OnPause()
    {
        _permissions?.Paused();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        // Before SDL ends the app's loop: an open request says where its permission stands while the
        // app can still hear it.
        _permissions?.Destroyed();
        _preferences?.Destroyed();
        base.OnDestroy();
    }

    /// <summary>
    /// The display's peak refresh rate, for HultUI's frame pacing, and asked of Android for SDL's
    /// surface while it draws. SDL reads the rate an adaptive screen idles at when the app starts:
    /// 30 Hz on a Galaxy S25 that runs at 120, so HultUI paced at 30 fps.
    /// <c>Surface.setFrameRate</c> is a vote that counts only while the surface posts frames, so
    /// the screen still idles low when nothing moves.
    /// </summary>
    private void FollowPeakRefreshRate()
    {
        // The activity's display from Android 11; before it, the window manager's.
        var display = OperatingSystem.IsAndroidVersionAtLeast(30) ? Display : WindowManager?.DefaultDisplay;
        if (display is null) return;
        var current = display.GetMode();
        float peak = 0f;
        foreach (var mode in display.GetSupportedModes() ?? [])
            if (current is null || (mode.PhysicalWidth == current.PhysicalWidth && mode.PhysicalHeight == current.PhysicalHeight))
                peak = Math.Max(peak, mode.RefreshRate);
        if (peak <= 0f) return;
        global::HultUI.Platform.SDL3.SDL3Window.PlatformRefreshRate = peak;
        _peakRate = peak;
        if (FindSurfaceView(Window?.DecorView) is { } surfaceView)
            surfaceView.Holder?.AddCallback(_frameRateVote = new FrameRateVote(peak));
        Log.Info(Tag, $"display peak refresh rate {peak} Hz (SDL saw {display.RefreshRate} Hz)");
        // A film over most of a window: the display matched to its frame rate while it plays.
        global::HultUI.Window.ContentFrameRateChanged = fps => RunOnUiThread(() => MatchFrameRate(fps));
    }

    private float _peakRate;
    private FrameRateVote? _frameRateVote;

    /// <summary>
    /// SDL's surface at the panel's resolution where a TV's UI runs below it (docs/design/TV-VIDEO.md
    /// §3; a Shield: 3840×2160 under a 1920×1080 UI). The compositor maps the 1080p UI onto the 4K
    /// panel, so a buffer of the panel's size reaches it pixel for pixel: text and the film at the
    /// panel's own resolution. HultUI's scale grows by the same factor, so the layout keeps its DIP
    /// size; measured, a frame costs what it did at 1080p.
    /// </summary>
    private void DrawAtPanelSize()
    {
        var display = OperatingSystem.IsAndroidVersionAtLeast(30) ? Display : WindowManager?.DefaultDisplay;
        if (display?.GetMode() is not { } mode || FindSurfaceView(Window?.DecorView) is not { Holder: { } holder }) return;
        var metrics = new global::Android.Util.DisplayMetrics();
#pragma warning disable CA1422 // the real size of the UI's display, which the override sets
        display.GetRealMetrics(metrics);
#pragma warning restore CA1422
        if (metrics.WidthPixels <= 0 || mode.PhysicalWidth <= metrics.WidthPixels) return;
        float scale = (float)mode.PhysicalWidth / metrics.WidthPixels;
        global::HultUI.Platform.SDL3.SDL3Window.PlatformSurfaceScale = scale;
        holder.SetFixedSize(mode.PhysicalWidth, mode.PhysicalHeight);
        Log.Info(Tag, $"surface at the panel's {mode.PhysicalWidth}x{mode.PhysicalHeight}, UI {metrics.WidthPixels}x{metrics.HeightPixels}: scale x{scale}");
    }

    /// <summary>
    /// A TV whose display takes HDR10: its windows get a half-float framebuffer and show an HDR video
    /// as HDR10, the display switched to it while the video is on screen (docs/design/TV-VIDEO.md §4).
    /// From Android 9, which tags a window's buffers.
    /// </summary>
    private void ShowHdrVideoAsHdr10()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(28)) return;
        var display = OperatingSystem.IsAndroidVersionAtLeast(30) ? Display : WindowManager?.DefaultDisplay;
#pragma warning disable CA1422 // obsolete from Android 14, where Display.Mode says it; the Shield runs 11
        if (display?.GetHdrCapabilities()?.GetSupportedHdrTypes() is not { } types || !types.Contains(HdrType.Hdr10)) return;
#pragma warning restore CA1422
        global::HultUI.Platform.SDL3.SDL3Window.PlatformHdrOutput = true;
        Log.Info(Tag, "HDR10 display: HDR video shown as HDR10");
    }

    /// <summary>
    /// Matches the display to a film's frame rate while it plays, and lets it go after
    /// (docs/design/TV-VIDEO.md §5). Everywhere from Android 11, a vote for the film's rate as a fixed
    /// source in place of the peak: a phone picks a rate it is a multiple of where it can do so
    /// seamlessly (120 Hz for 24 fps). On a TV (no touch screen, a D-pad), the display mode outright:
    /// the panel's resolution at the highest refresh rate that is a whole multiple of the film's, which
    /// Android 11 switches to (an HDMI resynchronisation, a second or two of black) where a vote would
    /// not. A Shield ran its 4K panel at 59.94 Hz throughout, and a 23.976 fps film juddered 3:2.
    /// </summary>
    private void MatchFrameRate(double? fps)
    {
        if (_frameRateVote is { } vote)
        {
            vote.Rate = fps is { } f ? (float)f : _peakRate;
            vote.FixedSource = fps is not null;
            vote.Revote();
        }
        if (!global::HultUI.Window.DefaultArrowKeysMoveFocus || Window is not { } window) return;
        var display = OperatingSystem.IsAndroidVersionAtLeast(30) ? Display : WindowManager?.DefaultDisplay;
        if (display is null || window.Attributes is not { } attributes) return;
        int modeId = 0;   // none: the system's own
        if (fps is { } rate && display.GetMode() is { } current)
        {
            var modes = (display.GetSupportedModes() ?? [])
                .Where(m => m.PhysicalWidth == current.PhysicalWidth && m.PhysicalHeight == current.PhysicalHeight)
                .ToList();
            float? best = global::HultUI.DisplayRefresh.ForVideo(modes.Select(m => m.RefreshRate), rate);
            if (best is { } fits) modeId = modes.First(m => m.RefreshRate == fits).ModeId;
            // The frame loop at the film's mode, not the display's peak (docs/design/TV-VIDEO.md §6).
            global::HultUI.Platform.SDL3.SDL3Window.FilmDisplayRate = best;
            Log.Info(Tag, $"film at {rate:0.###} fps: display mode {modeId} ({best?.ToString("0.###") ?? "none fits"} Hz at {current.PhysicalWidth}x{current.PhysicalHeight})");
        }
        else
        {
            Log.Info(Tag, "film gone: the display's own mode");
            global::HultUI.Platform.SDL3.SDL3Window.FilmDisplayRate = null;
        }
        if (attributes.PreferredDisplayModeId == modeId) return;
        attributes.PreferredDisplayModeId = modeId;
        window.Attributes = attributes;
    }

    private static SurfaceView? FindSurfaceView(View? view)
    {
        if (view is SurfaceView surface) return surface;
        if (view is ViewGroup group)
            for (int i = 0; i < group.ChildCount; i++)
                if (FindSurfaceView(group.GetChildAt(i)) is { } found) return found;
        return null;
    }

    /// <summary>Votes for the display's peak rate each time SDL's surface is made or changes, or for a
    /// film's rate as a fixed source while one plays (<see cref="MatchFrameRate"/>).</summary>
    private sealed class FrameRateVote(float rate) : Java.Lang.Object, ISurfaceHolderCallback
    {
        public float Rate = rate;
        public bool FixedSource;
        private ISurfaceHolder? _holder;

        public void SurfaceCreated(ISurfaceHolder holder) => Vote(_holder = holder);
        public void SurfaceChanged(ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height) => Vote(_holder = holder);
        public void SurfaceDestroyed(ISurfaceHolder holder) => _holder = null;

        /// <summary>Votes again, for a rate that changed while the surface lives.</summary>
        public void Revote()
        {
            if (_holder is { } holder) Vote(holder);
        }

        private void Vote(ISurfaceHolder holder)
        {
            // From Android 11; before it, the display keeps the rate it runs at.
            if (OperatingSystem.IsAndroidVersionAtLeast(30) && holder.Surface is { IsValid: true } surface)
                surface.SetFrameRate(Rate, (int)(FixedSource ? SurfaceFrameRateCompatibility.FixedSource : SurfaceFrameRateCompatibility.Default));
        }
    }

    /// <summary>
    /// Hands SDL3Window the insets content should clear (docs/design/ANDROID-PLATFORM.md §3):
    /// the system bars and the display cutout. SDL's own safe area also takes out the gesture
    /// zones, which Android keeps for edge swipes, not content. And the soft keyboard's height,
    /// the <c>ime()</c> inset, for <c>Window.KeyboardInset</c> (docs/design/SOFT-KEYBOARD.md §3):
    /// an edge-to-edge window is no longer resized for the keyboard. With no insets animation
    /// callback set, Android hands this listener the keyboard's end height as the slide starts.
    /// Then applies the insets as the view would have, so SDL's surface below still gets them.
    /// </summary>
    private sealed class ContentInsetsListener : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View view, WindowInsets insets)
        {
            global::HultUI.Platform.SDL3.SDL3Window.SetContentInsets(OperatingSystem.IsAndroidVersionAtLeast(30)
                ? Typed(insets)
                : Legacy(insets));
            return view.OnApplyWindowInsets(insets) ?? insets;
        }

        [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
        private static global::HultUI.Platform.SDL3.SDL3Window.PixelInsets Typed(WindowInsets insets)
        {
            var bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
            int keyboard = insets.IsVisible(WindowInsets.Type.Ime()) ? insets.GetInsets(WindowInsets.Type.Ime()).Bottom : 0;
            return new(bars.Top, bars.Right, bars.Bottom, bars.Left, keyboard);
        }

        /// <summary>
        /// Before Android 11 there are no typed insets: the system window's, which an app that is
        /// not drawn under the bars gets as 0 (Android lays the window out between them), and the
        /// cutout's. The keyboard has no inset of its own: under adjust-resize Android makes the
        /// window shorter for it, and HultUI lays out in what is left, so it is 0 here and a
        /// window drawn under the keyboard would see it in the bottom inset.
        /// </summary>
        private static global::HultUI.Platform.SDL3.SDL3Window.PixelInsets Legacy(WindowInsets insets)
        {
            var cutout = insets.DisplayCutout;
#pragma warning disable CA1422 // obsolete from Android 11, which takes the typed path above
            int top = Math.Max(insets.SystemWindowInsetTop, cutout?.SafeInsetTop ?? 0);
            int right = Math.Max(insets.SystemWindowInsetRight, cutout?.SafeInsetRight ?? 0);
            int bottom = Math.Max(insets.SystemWindowInsetBottom, cutout?.SafeInsetBottom ?? 0);
            int left = Math.Max(insets.SystemWindowInsetLeft, cutout?.SafeInsetLeft ?? 0);
#pragma warning restore CA1422
            return new(top, right, bottom, left, 0);
        }
    }

    /// <summary>The status and navigation bars' icons, dark over a light theme and light over a
    /// dark one: Android's defaults for this theme are white, which vanished over HultUI's
    /// white background.</summary>
    private void FollowTheme(global::HultUI.Core.Styling.Theme theme)
    {
        var bg = theme.Background;
        bool light = 0.2126 * bg.R + 0.7152 * bg.G + 0.0722 * bg.B > 140;
        RunOnUiThread(() =>
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                const int Mask = (int)(WindowInsetsControllerAppearance.LightStatusBars | WindowInsetsControllerAppearance.LightNavigationBars);
                Window?.InsetsController?.SetSystemBarsAppearance(light ? Mask : 0, Mask);
                return;
            }
            // Before Android 11: the decor view's system UI flags (light status bar from 6, light
            // navigation bar from 8), and the bars in the app's background. The window is laid out
            // between them, not under them, and Android's own white navigation bar sat under a dark
            // app (a Galaxy Tab S4, Android 10).
            if (Window is not { DecorView: { } decor } window) return;
            var barColor = new global::Android.Graphics.Color(bg.R, bg.G, bg.B);
            window.SetStatusBarColor(barColor);
            window.SetNavigationBarColor(barColor);
#pragma warning disable CA1422 // obsolete from Android 11, which takes the path above
            const SystemUiFlags Light = SystemUiFlags.LightStatusBar | SystemUiFlags.LightNavigationBar;
            var flags = (SystemUiFlags)(int)decor.SystemUiVisibility;
            decor.SystemUiVisibility = (StatusBarVisibility)(int)(light ? flags | Light : flags & ~Light);
#pragma warning restore CA1422
        });
    }

    /// <summary>SDL's entry: the platform's services, then the app.</summary>
    protected sealed override void Main()
    {
        // SDL's Android port expects SDL_main; there is none, so say main is ready before the
        // first window initializes SDL.
        SDL.SDL3.SDL_SetMainReady();
        RegisterServices();
        try
        {
            RunApp();
        }
        catch (Exception e)
        {
            // Into logcat before the process ends, where a developer looks for it.
            Log.Error(Tag, "The app ended with an exception: " + e);
            throw;
        }
    }

    private void RegisterServices()
    {
        Permissions.UsePlatform(_permissions);
        // An unhandled Back (KeyCode.Back): Android's own back, on Android's UI thread. For a root
        // activity that moves the app to the background, as Android 12 and later do. Qualified:
        // inside an activity, Application is Android's (Activity.Application).
        global::HultUI.Application.SystemBack = () => RunOnUiThread(() => MoveTaskToBack(true));
        global::HultUI.Application.SystemBarsFollow = FollowTheme;
        // A password manager (docs/design/AUTOFILL.md): the window says where the focus is among its
        // text fields, and the service fills them through SDL's surface.
        global::HultUI.Window.AutofillPlatform = _autofill;
        var printing = new AndroidPrinting(this);
        global::HultUI.SystemPrinting.Platform = _ => printing;
        // TalkBack (docs/design/TALKBACK.md): each window's tree as virtual views on SDL's surface,
        // its actions through the window's router onto the UI thread.
        global::HultUI.AccessibilityBridgeFactory.Platform = window =>
        {
            var router = new global::HultUI.AccessibilityActionRouter(window);
            window.SetActionRouter(router);
            return global::HultUI.Platform.Accessibility.Android.AndroidAccessibility.Attach(this, router);
        };
    }

    private static void DisableFocusHighlight(View view)
    {
        view.DefaultFocusHighlightEnabled = false;
        if (view is ViewGroup group)
            for (int i = 0; i < group.ChildCount; i++)
                if (group.GetChildAt(i) is { } child) DisableFocusHighlight(child);
    }
}
