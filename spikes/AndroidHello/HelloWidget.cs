using System.Diagnostics;
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Util;
using Android.Widget;
using SkiaSharp;
using Log = Android.Util.Log;
using Process = Android.OS.Process;
using Environment = System.Environment;

namespace AndroidHello;

/// <summary>
/// Plan 21 §3.4 step 1, the widgets spike: one home-screen widget built by hand from
/// <see cref="RemoteViews"/>, as HultUI's mapper would build it from a tree. Nested <c>addView</c>
/// trees from one small layout per kind (<c>Resources/layout/widget_*.xml</c>), a background button,
/// a check box (a real one from Android 12, a drawn one before), a poster bitmap, and a tree per size
/// (Android 12's size map; a portrait and a landscape tree before). It logs what the spike measures:
/// how long after its process started each broadcast arrived and how long the update took.
/// </summary>
/// <remarks>
/// Probes for the limits, sent with <c>am broadcast -n org.hultui.spike.androidhello/org.hultui.spike.HelloWidget</c>:
/// <list type="bullet">
/// <item><c>-a org.hultui.spike.widget.UPDATE</c>: an update, as the app would send when its data changed.
/// Android's own APPWIDGET_UPDATE is a protected broadcast: the shell may not send it.</item>
/// <item><c>-a org.hultui.spike.widget.POSTER --ei px N</c>: a poster of N × 1.5N pixels, in a tree of one size.</item>
/// <item><c>-a org.hultui.spike.widget.DEPTH --ei depth N</c>: N columns nested in each other, a text at the bottom.</item>
/// <item><c>-a org.hultui.spike.widget.SKIA --ei px N</c>: the poster drawn with SkiaSharp, to time Skia in a receiver's process.</item>
/// </list>
/// Exported, so the shell can send those; a widget of an app's own would not be (the system's updates
/// reach a receiver that isn't).
/// </remarks>
[BroadcastReceiver(Label = "HultUI spike", Exported = true, Name = "org.hultui.spike.HelloWidget")]
[IntentFilter(["android.appwidget.action.APPWIDGET_UPDATE"])]
[MetaData("android.appwidget.provider", Resource = "@xml/hello_widget")]
public sealed class HelloWidget : AppWidgetProvider
{
    private const string Refresh = "org.hultui.spike.widget.UPDATE";
    private const string Add = "org.hultui.spike.widget.ADD";
    private const string Toggle = "org.hultui.spike.widget.TOGGLE";
    private const string Poster = "org.hultui.spike.widget.POSTER";
    /// <summary>The build's probe (WIDGETS.md §5.9): one poster bitmap in each of a size map's three
    /// trees, the same object or a copy each (<c>--ei px N --ez copies true</c>), to see whether the
    /// cap counts it once.</summary>
    private const string Shared = "org.hultui.spike.widget.SHARED";
    private const string Depth = "org.hultui.spike.widget.DEPTH";
    private const string Skia = "org.hultui.spike.widget.SKIA";
    /// <summary>The extra a tap on the widget opens the app with; MainActivity logs it.</summary>
    internal const string OpenExtra = "org.hultui.spike.widget.open";

    private enum Kind { Small, Medium, Large }

    /// <summary>The sizes the trees are made for, in dp: the launcher shows the largest that fits.</summary>
    private static readonly (float Width, float Height, Kind Kind)[] Sizes =
        [(110, 50, Kind.Small), (160, 100, Kind.Medium), (160, 190, Kind.Large)];

    private static void Info(string message) => Log.Info(HelloApp.Tag, "widget: " + message);

    /// <summary>Milliseconds since Android started this process.</summary>
    internal static long SinceStart => SystemClock.ElapsedRealtime() - Process.StartElapsedRealtime;

    public override void OnReceive(Context? context, Intent? intent)
    {
        Info($"{intent?.Action} at {SinceStart} ms after the process started (pid {Environment.ProcessId})");
        if (context is null || intent is null) return;
        var manager = AppWidgetManager.GetInstance(context)!;
        switch (intent.Action)
        {
            case Refresh:
                UpdateAll(context, manager);
                break;
            case Add:
                var state = State.Read(context);
                State.Write(context, state with { Count = state.Count + 1 });
                UpdateAll(context, manager);
                break;
            case Toggle:
                state = State.Read(context);
                // Android 12's check box says what it now is; the drawn one before it just flips.
                bool done = Build.VERSION.SdkInt >= BuildVersionCodes.S
                    ? intent.GetBooleanExtra(RemoteViews.ExtraChecked, !state.Done)
                    : !state.Done;
                State.Write(context, state with { Done = done });
                Info($"done {done}");
                UpdateAll(context, manager);
                break;
            case Shared when OperatingSystem.IsAndroidVersionAtLeast(31):
            {
                bool copies = intent.GetBooleanExtra("copies", false);
                Probe(context, manager, copies ? "copies" : "shared", intent.GetIntExtra("px", 1448), px =>
                {
                    var bitmap = Painted(px);
                    var trees = new Dictionary<SizeF, RemoteViews>();
                    foreach (var (w, h, _) in Sizes)
                        trees[new SizeF(w, h)] = PosterTree(context, copies ? bitmap.Copy(bitmap.GetConfig()!, false)! : bitmap);
                    return new RemoteViews(trees);
                });
                break;
            }
            case Poster:
                Probe(context, manager, "poster", intent.GetIntExtra("px", 512), px => PosterTree(context, Painted(px)));
                break;
            case Skia:
                Probe(context, manager, "skia poster", intent.GetIntExtra("px", 512), px =>
                {
                    var clock = Stopwatch.StartNew();
                    var bitmap = SkiaPainted(px);
                    Info($"skia drew {px} px in {clock.ElapsedMilliseconds} ms");
                    return PosterTree(context, bitmap);
                });
                break;
            case Depth:
                Probe(context, manager, "depth", intent.GetIntExtra("depth", 4), n => DepthTree(context, n));
                break;
            default:
                base.OnReceive(context, intent);
                break;
        }
    }

    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids)
    {
        if (context is null || manager is null || ids is null) return;
        foreach (int id in ids) Update(context, manager, id);
    }

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? manager, int id, Bundle? options)
    {
        if (context is null || manager is null) return;
        Info($"options of {id}: {Describe(options)}");
        Update(context, manager, id);
    }

    private static void UpdateAll(Context context, AppWidgetManager manager)
    {
        foreach (int id in manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(HelloWidget))))!)
            Update(context, manager, id);
    }

    private static void Update(Context context, AppWidgetManager manager, int id)
    {
        var clock = Stopwatch.StartNew();
        var state = State.Read(context);
        var poster = Painted(PosterPixels(context));
        RemoteViews views;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
        {
            // One tree per size; the launcher picks as it resizes, without asking the app again.
            var map = new Dictionary<SizeF, RemoteViews>();
            foreach (var (width, height, kind) in Sizes) map[new SizeF(width, height)] = Tree(context, id, kind, state, poster);
            views = new RemoteViews(map);
        }
        else
        {
            // Android 10 and 11: the launcher reports a range; portrait is min width × max height.
            var options = manager.GetAppWidgetOptions(id);
            int minW = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth) ?? 0, maxW = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxWidth) ?? 0;
            int minH = options?.GetInt(AppWidgetManager.OptionAppwidgetMinHeight) ?? 0, maxH = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight) ?? 0;
            views = new RemoteViews(Tree(context, id, KindFor(maxW, minH), state, poster), Tree(context, id, KindFor(minW, maxH), state, poster));
        }
        long built = clock.ElapsedMilliseconds;
        manager.UpdateAppWidget(id, views);
        Info($"updated {id} (count {state.Count}, done {state.Done}): built in {built} ms, sent in {clock.ElapsedMilliseconds - built} ms, {SinceStart} ms after the process started");
        Info($"sizes of {id}: {Describe(manager.GetAppWidgetOptions(id))}");
    }

    private static Kind KindFor(float width, float height) =>
        Sizes.LastOrDefault(s => width >= s.Width && height >= s.Height, Sizes[0]).Kind;

    private static RemoteViews Tree(Context context, int id, Kind kind, State state, Bitmap poster)
    {
        string package = context.PackageName!;
        var root = Root(package);
        root.SetOnClickPendingIntent(global::Android.Resource.Id.Background, Opening(context, "root"));
        root.AddView(Resource.Id.box, Text(package, Resource.Layout.widget_title, "HultUI spike"));
        root.AddView(Resource.Id.box, Text(package, Resource.Layout.widget_text, $"Count {state.Count}"));
        if (kind == Kind.Small) return root;

        var row = new RemoteViews(package, Resource.Layout.widget_row);
        var button = new RemoteViews(package, Resource.Layout.widget_button);
        button.SetTextViewText(Resource.Id.button, "+1");
        button.SetContentDescription(Resource.Id.button, "Add one");
        button.SetOnClickPendingIntent(Resource.Id.button, Broadcasting(context, Add, id));
        row.AddView(Resource.Id.box, button);
        var check = new RemoteViews(package, Resource.Layout.widget_check);
        check.SetTextViewText(Resource.Id.check, "Done");
        if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
        {
            check.SetCompoundButtonChecked(Resource.Id.check, state.Done);
            // Mutable, so the system can add EXTRA_CHECKED to it.
            check.SetOnCheckedChangeResponse(Resource.Id.check, RemoteViews.RemoteResponse.FromPendingIntent(Broadcasting(context, Toggle, id, mutable: true))!);
        }
        else
        {
            check.SetTextViewCompoundDrawables(Resource.Id.check, state.Done ? Resource.Drawable.widget_box_on : Resource.Drawable.widget_box_off, 0, 0, 0);
            check.SetContentDescription(Resource.Id.check, state.Done ? "Done, ticked" : "Done, not ticked");
            check.SetOnClickPendingIntent(Resource.Id.check, Broadcasting(context, Toggle, id));
        }
        row.AddView(Resource.Id.box, check);
        root.AddView(Resource.Id.box, row);
        if (kind == Kind.Medium) return root;

        var image = new RemoteViews(package, Resource.Layout.widget_image);
        image.SetImageViewBitmap(Resource.Id.image, poster);
        image.SetContentDescription(Resource.Id.image, "A poster");
        root.AddView(Resource.Id.box, image);
        return root;
    }

    /// <summary>
    /// The root, its container emptied first. A launcher that already shows a tree of the same layout
    /// replays the new one's actions onto the views it has (<c>RemoteViews.reapply</c>), so an
    /// <c>addView</c> alone appends a second set of children below the first, which stays on top: the
    /// count never seemed to change. Only a container in the replayed tree keeps old children; one
    /// added with <c>addView</c> is made afresh.
    /// </summary>
    private static RemoteViews Root(string package)
    {
        var root = new RemoteViews(package, Resource.Layout.widget_root);
        root.RemoveAllViews(Resource.Id.box);
        return root;
    }

    private static RemoteViews Text(string package, int layout, string text)
    {
        var views = new RemoteViews(package, layout);
        views.SetTextViewText(Resource.Id.text, text);
        return views;
    }

    private static RemoteViews PosterTree(Context context, Bitmap poster)
    {
        var root = Root(context.PackageName!);
        root.AddView(Resource.Id.box, Text(context.PackageName!, Resource.Layout.widget_title, $"Poster {poster.Width} × {poster.Height}"));
        var image = new RemoteViews(context.PackageName!, Resource.Layout.widget_image);
        image.SetImageViewBitmap(Resource.Id.image, poster);
        root.AddView(Resource.Id.box, image);
        return root;
    }

    private static RemoteViews DepthTree(Context context, int depth)
    {
        string package = context.PackageName!;
        var inner = Text(package, Resource.Layout.widget_title, $"Depth {depth}");
        for (int i = 0; i < depth; i++)
        {
            var column = new RemoteViews(package, Resource.Layout.widget_column);
            column.AddView(Resource.Id.box, inner);
            inner = column;
        }
        var root = Root(package);
        root.AddView(Resource.Id.box, inner);
        return root;
    }

    /// <summary>Sends one probe's tree to every widget and logs whether Android took it.</summary>
    private static void Probe(Context context, AppWidgetManager manager, string what, int value, Func<int, RemoteViews> tree)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var views = tree(value);
            foreach (int id in manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(HelloWidget))))!)
                manager.UpdateAppWidget(id, views);
            Info($"{what} {value}: taken in {clock.ElapsedMilliseconds} ms");
        }
        catch (Exception e)
        {
            Info($"{what} {value}: refused in {clock.ElapsedMilliseconds} ms, {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>The poster's size in pixels: its view's size in dp at the screen's density, so no
    /// bigger bitmap than the launcher draws travels to it.</summary>
    private static int PosterPixels(Context context) =>
        (int)Math.Ceiling(64 * context.Resources!.DisplayMetrics!.Density);

    /// <summary>A poster of <paramref name="px"/> × 1.5 <paramref name="px"/>, painted with Android's canvas.</summary>
    private static Bitmap Painted(int px)
    {
        int height = px * 3 / 2;
        var bitmap = Bitmap.CreateBitmap(px, height, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(bitmap);
        using var paint = new Paint();
        paint.SetShader(new LinearGradient(0, 0, px, height, Color.ParseColor("#4F46E5"), Color.ParseColor("#DB2777"), Shader.TileMode.Clamp!));
        canvas.DrawRect(0, 0, px, height, paint);
        paint.SetShader(null);
        paint.Color = Color.White;
        paint.TextSize = px / 5f;
        paint.AntiAlias = true;
        canvas.DrawText("HultUI", px / 10f, height / 2f, paint);
        return bitmap;
    }

    /// <summary>The same poster drawn with SkiaSharp, as HultUI would draw an image for a widget.</summary>
    private static Bitmap SkiaPainted(int px)
    {
        int height = px * 3 / 2;
        var info = new SKImageInfo(px, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info)!;
        var canvas = surface.Canvas;
        using (var paint = new SKPaint())
        {
            paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(px, height),
                [SKColor.Parse("#4F46E5"), SKColor.Parse("#DB2777")], SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, px, height, paint);
        }
        using (var paint = new SKPaint { Color = SKColors.White, IsAntialias = true })
        using (var font = new SKFont(SKTypeface.Default, px / 5f))
            canvas.DrawText("HultUI", px / 10f, height / 2f, SKTextAlign.Left, font, paint);
        using var pixels = surface.PeekPixels();
        var bitmap = Bitmap.CreateBitmap(px, height, Bitmap.Config.Argb8888!)!;
        // Both are R, G, B, A in memory, premultiplied.
        var buffer = new byte[pixels.BytesSize];
        System.Runtime.InteropServices.Marshal.Copy(pixels.GetPixels(), buffer, 0, buffer.Length);
        bitmap.CopyPixelsFromBuffer(Java.Nio.ByteBuffer.Wrap(buffer));
        return bitmap;
    }

    private static PendingIntent Broadcasting(Context context, string action, int id, bool mutable = false)
    {
        var intent = new Intent(context, typeof(HelloWidget)).SetAction(action)
            .SetData(global::Android.Net.Uri.FromParts("hultui-widget", $"{id}/{action}", null))
            .PutExtra(AppWidgetManager.ExtraAppwidgetId, id);
        var flags = PendingIntentFlags.UpdateCurrent | (mutable ? PendingIntentFlags.Mutable : PendingIntentFlags.Immutable);
        return PendingIntent.GetBroadcast(context, 0, intent, flags)!;
    }

    private static PendingIntent Opening(Context context, string what)
    {
        var intent = context.PackageManager!.GetLaunchIntentForPackage(context.PackageName!)!
            .PutExtra(OpenExtra, what)
            .SetData(global::Android.Net.Uri.FromParts("hultui-widget", "open/" + what, null));
        return PendingIntent.GetActivity(context, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    private static string Describe(Bundle? options)
    {
        if (options is null) return "none";
        string range = $"min {options.GetInt(AppWidgetManager.OptionAppwidgetMinWidth)}×{options.GetInt(AppWidgetManager.OptionAppwidgetMinHeight)}, " +
            $"max {options.GetInt(AppWidgetManager.OptionAppwidgetMaxWidth)}×{options.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight)} dp";
        if (Build.VERSION.SdkInt < BuildVersionCodes.S) return range;
#pragma warning disable CA1422 // the typed overload is Android 13's
        var sizes = options.GetParcelableArrayList(AppWidgetManager.OptionAppwidgetSizes);
#pragma warning restore CA1422
        return range + "; sizes " + (sizes is null ? "none" : string.Join(", ", sizes.Cast<Java.Lang.Object>().Select(s => s.ToString())));
    }

    /// <summary>Asks the launcher to put the widget on the home screen (Android 8+): it shows its own
    /// dialog, which the user (or the check) accepts.</summary>
    internal static void RequestPin(Context context)
    {
        var manager = AppWidgetManager.GetInstance(context)!;
        bool supported = manager.IsRequestPinAppWidgetSupported;
        Info($"pin supported {supported}");
        if (supported) manager.RequestPinAppWidget(new ComponentName(context, Java.Lang.Class.FromType(typeof(HelloWidget))), null, null);
    }

    /// <summary>The widget's data, in a file: what a process with no activity reads and writes.</summary>
    private sealed record State(int Count, bool Done)
    {
        private static string PathOf(Context context) => System.IO.Path.Combine(context.FilesDir!.AbsolutePath, "widget-state.txt");

        public static State Read(Context context) =>
            File.Exists(PathOf(context)) && File.ReadAllText(PathOf(context)).Split(' ') is [var count, var done]
                ? new State(int.Parse(count), done == "1")
                : new State(0, false);

        public static void Write(Context context, State state) =>
            File.WriteAllText(PathOf(context), $"{state.Count} {(state.Done ? 1 : 0)}");
    }
}
