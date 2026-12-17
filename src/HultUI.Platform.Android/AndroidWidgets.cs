using System.Diagnostics;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views.Accessibility;
using Android.Widget;
using HultUI.Core.Widgets;
using Log = Android.Util.Log;
using SizeF = Android.Util.SizeF;
using Uri = Android.Net.Uri;

namespace HultUI.Platform.Android;

/// <summary>
/// The receiver behind a home-screen widget that shows <typeparamref name="T"/> (docs/design/WIDGETS.md
/// §5.1). An app's Android head declares one per widget, with Android's attributes and its
/// <c>appwidget-provider</c> XML (docs/WIDGETS.md has the template):
/// <code>
/// [BroadcastReceiver(Label = "Today", Exported = false)]
/// [IntentFilter(["android.appwidget.action.APPWIDGET_UPDATE"])]
/// [MetaData("android.appwidget.provider", Resource = "@xml/today_widget")]
/// public sealed class TodayWidgetReceiver : HultUIWidget&lt;TodayWidget&gt;;
/// </code>
/// </summary>
/// <remarks>
/// <b>Not exported.</b> The system's updates and the widget's own presses still reach it; other apps
/// can't send it presses.
/// </remarks>
public abstract class HultUIWidget<T> : AppWidgetProvider where T : WidgetContent, new()
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is not null && intent?.Action == AndroidWidgets.PressAction)
        {
            AndroidWidgets.Pressed(context, this, typeof(T), Make, intent);
            return;
        }
        base.OnReceive(context, intent);
    }

    /// <summary>Android's update: after the widget is placed, after a reboot or an update of the app.</summary>
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        if (context is null || appWidgetIds is not { Length: > 0 }) return;
        AndroidWidgets.UpdateNow(context, new ComponentName(context, Class), typeof(T), Make, appWidgetIds);
    }

    /// <summary>A resize. Before Android 12 the portrait and landscape trees are made again for the new
    /// size; from 12 the size map already holds a tree for it, and the launcher picks it.</summary>
    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, Bundle? newOptions)
    {
        if (context is null || OperatingSystem.IsAndroidVersionAtLeast(WidgetMapper.CheckBoxLevel)) return;
        AndroidWidgets.UpdateNow(context, new ComponentName(context, Class), typeof(T), Make, [appWidgetId]);
    }

    private static WidgetContent Make() => new T();
}

/// <summary>
/// Android's widgets behind <c>Widgets</c> (docs/design/WIDGETS.md §5): a content's trees mapped
/// (<see cref="WidgetMapper"/>) and replayed onto <c>RemoteViews</c>, the presses, and the launcher's
/// pin dialog. Registered in every process by <see cref="HultUIInitializer"/>.
/// </summary>
internal sealed class AndroidWidgets(Context context) : IWidgetPlatform
{
    /// <summary>A background press's broadcast to the widget's receiver.</summary>
    internal const string PressAction = "org.hultui.widget.PRESS";
    /// <summary>The extras an opening tap's intent carries: the action's name, its argument, and the
    /// content's type.</summary>
    internal const string OpenExtra = "org.hultui.widget.open";
    internal const string ArgumentExtra = "org.hultui.widget.argument";
    internal const string ContentExtra = "org.hultui.widget.content";
    private const string Scheme = "hultui-widget";
    private const string LogTag = "HultUI";
    /// <summary>How long after a press on a drawn check box its new state is said, at the next update:
    /// the receiver's 8 seconds, and a little more for the app's own update.</summary>
    private const long SayWithinMs = 10_000;

    private static readonly Lock s_gate = new();
    private static readonly Dictionary<Type, ComponentName?> s_providers = [];
    private static PressToSay? s_toSay;

    private readonly Context _context = context.ApplicationContext ?? context;

    public void Update(Type content, Func<WidgetContent> make)
    {
        if (Provider(_context, content) is { } provider) UpdateNow(_context, provider, content, make);
    }

    public bool RequestPin(Type content)
    {
        var manager = AppWidgetManager.GetInstance(_context)!;
        if (!manager.IsRequestPinAppWidgetSupported || Provider(_context, content) is not { } provider) return false;
        try
        {
            return manager.RequestPinAppWidget(provider, null, null);
        }
        catch (Exception e)
        {
            Log.Error(LogTag, $"Widgets: asking to place a {content.Name} failed: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Builds <paramref name="content"/>'s trees and hands them to every placed instance in
    /// <paramref name="ids"/> (null: all of the provider's). From Android 12, one size map for all of them;
    /// before, a portrait and a landscape tree per instance, from the sizes the launcher reports.
    /// Failures are logged, not thrown.
    /// </summary>
    internal static void UpdateNow(Context context, ComponentName provider, Type content, Func<WidgetContent> make, int[]? ids = null)
    {
        var manager = AppWidgetManager.GetInstance(context)!;
        ids ??= manager.GetAppWidgetIds(provider) ?? [];
        if (ids.Length == 0) return;
        var clock = Stopwatch.StartNew();
        var views = new Replay(context, provider, content);
        try
        {
            var made = make();
            var sizes = WidgetMapper.CheckSizes(made.Sizes, content.Name);
            int level = (int)Build.VERSION.SdkInt;
            var trees = new Dictionary<WidgetSize, RemoteViews>();
            var mapped = new List<MappedView>();
            RemoteViews Tree(WidgetSize size)
            {
                if (!trees.TryGetValue(size, out var tree))
                {
                    var view = WidgetMapper.Map(made.Build(size), level, content.Name);
                    mapped.Add(view);
                    trees[size] = tree = views.Build(view);
                }
                return tree;
            }
            if (OperatingSystem.IsAndroidVersionAtLeast(WidgetMapper.CheckBoxLevel))
            {
                var map = new Dictionary<SizeF, RemoteViews>();
                foreach (var size in sizes) map[new SizeF(size.Width, size.Height)] = Tree(size);
                manager.UpdateAppWidget(ids, map.Count == 1 ? map.Values.Single() : new RemoteViews(map));
            }
            else
            {
                foreach (int id in ids)
                {
                    var options = manager.GetAppWidgetOptions(id);
                    int minWidth = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth) ?? 0;
                    int minHeight = options?.GetInt(AppWidgetManager.OptionAppwidgetMinHeight) ?? 0;
                    int maxWidth = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxWidth) ?? 0;
                    int maxHeight = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight) ?? 0;
                    var portrait = WidgetMapper.Choose(sizes, minWidth, maxHeight);
                    var landscape = WidgetMapper.Choose(sizes, maxWidth, minHeight);
                    manager.UpdateAppWidget(id, portrait == landscape ? Tree(portrait) : new RemoteViews(Tree(landscape), Tree(portrait)));
                }
            }
            Log.Info(LogTag, $"Widgets: updated {ids.Length} {content.Name} in {clock.ElapsedMilliseconds} ms");
            SayPressedCheck(context, content, mapped);
        }
        catch (Java.Lang.IllegalArgumentException e) when (e.Message?.Contains("bitmap", StringComparison.OrdinalIgnoreCase) == true)
        {
            Log.Error(LogTag, $"Widgets: Android refused {content.Name}'s update, whose images take {views.ImageBytes} bytes: {e.Message}");
        }
        catch (Exception e)
        {
            Log.Error(LogTag, $"Widgets: updating {content.Name} failed: {e}");
        }
    }

    /// <summary>
    /// A press on a background action, in the widget's receiver on Android's main thread: to
    /// <c>Widgets.Pressed</c> where a HultUI application runs in this process and listens, otherwise to the
    /// content's <see cref="WidgetContent.OnAction"/> through <see cref="ReceiverWork"/>, then an update.
    /// </summary>
    internal static void Pressed(Context context, BroadcastReceiver receiver, Type content, Func<WidgetContent> make, Intent intent)
    {
        if (intent.Data is not { } data || data.LastPathSegment is not { Length: > 0 } name) return;
        // From 12 a real check box: the launcher adds its new state. Before, a drawn one's intent carries it.
        bool real = intent.HasExtra(RemoteViews.ExtraChecked);
        bool? isChecked = real
            ? intent.GetBooleanExtra(RemoteViews.ExtraChecked, false)
            : data.GetQueryParameter("c") switch
            {
                "1" => true,
                "0" => false,
                _ => null,
            };
        var press = new WidgetPress(content, name, data.GetQueryParameter("a"), isChecked);
        // A drawn check box: the update replaces its row, and the screen reader, whose focus was on it,
        // says nothing. The next update of this content says the row's new text.
        if (isChecked is not null && !real)
        {
            lock (s_gate) s_toSay = new PressToSay(content, name, press.Argument, SystemClock.ElapsedRealtime() + SayWithinMs);
        }
        if (global::HultUI.Application.Current is { IsDisposed: false } && Widgets.IsPressedHandled)
        {
            Log.Info(LogTag, $"Widgets: {content.Name} \"{name}\" pressed");
            Widgets.OnPressed(press);
            return;
        }
        Log.Info(LogTag, $"Widgets: {content.Name} \"{name}\" pressed with no app listening; {content.Name}.OnAction runs it");
        var provider = new ComponentName(context, receiver.Class);
        ReceiverWork.Run(receiver, () => make().OnAction(press), $"Widgets: {content.Name}.OnAction for \"{name}\"",
            then: () => UpdateNow(context, provider, content, make));
    }

    /// <summary>
    /// After an update of <paramref name="content"/>: if a drawn check box of it was pressed in the last
    /// <see cref="SayWithinMs"/>, the screen reader says that box's description in <paramref name="trees"/>,
    /// which tells its new state ("Walk, ticked"). Nothing where no screen reader is on, or the box is gone.
    /// From 12 the launcher flips a real check box, which the screen reader hears itself.
    /// </summary>
    private static void SayPressedCheck(Context context, Type content, IReadOnlyList<MappedView> trees)
    {
        PressToSay? pressed;
        lock (s_gate)
        {
            if (s_toSay is not { } waiting || waiting.Content != content) return;
            pressed = waiting;
            s_toSay = null;
        }
        if (SystemClock.ElapsedRealtime() > pressed.Until) return;
        string? text = null;
        foreach (var tree in trees)
            if ((text = WidgetMapper.DrawnCheckDescription(tree, pressed.Name, pressed.Argument)) is not null) break;
        if (text is null || context.GetSystemService(Context.AccessibilityService) is not AccessibilityManager { IsEnabled: true } accessibility) return;
        // An announcement is sent from any app, in front or not: Android dispatches every one.
        var said = OperatingSystem.IsAndroidVersionAtLeast(30)
            ? new AccessibilityEvent { EventType = EventTypes.Announcement }
            : AccessibilityEvent.Obtain(EventTypes.Announcement)!;
        said.PackageName = context.PackageName;
        said.ClassName = "android.widget.TextView";
        said.Text!.Add(new Java.Lang.String(text));
        accessibility.SendAccessibilityEvent(said);
        Log.Info(LogTag, $"Widgets: said \"{text}\" after a press on {content.Name}'s \"{pressed.Name}\"");
    }

    /// <summary>A press on a drawn check box whose new state is still to be said.</summary>
    private sealed record PressToSay(Type Content, string Name, string? Argument, long Until);

    /// <summary>A tap that opened the app, read where a notification's tap is (HultUIActivity's
    /// <c>OnCreate</c> on a first delivery, and <c>OnNewIntent</c>).</summary>
    internal static void Opened(Intent? intent)
    {
        if (intent?.GetStringExtra(OpenExtra) is not { } name) return;
        string key = intent.GetStringExtra(ContentExtra) ?? "";
        if (Type.GetType(key) is not { } content)
        {
            Log.Warn(LogTag, $"Widgets: \"{name}\" opened the app from a widget whose content \"{key}\" isn't found; dropped");
            return;
        }
        Log.Info(LogTag, $"Widgets: {content.Name} \"{name}\" opened the app");
        Widgets.OnOpened(new WidgetPress(content, name, intent.GetStringExtra(ArgumentExtra), null));
    }

    /// <summary>
    /// The widget provider in the app's package whose receiver shows <paramref name="content"/>: its Java
    /// class mapped back to its .NET type, a <see cref="HultUIWidget{T}"/> of that content. Null, logged
    /// once, where the app declares none.
    /// </summary>
    internal static ComponentName? Provider(Context context, Type content)
    {
        lock (s_gate)
        {
            if (s_providers.TryGetValue(content, out var known)) return known;
        }
        ComponentName? found = null;
        var manager = AppWidgetManager.GetInstance(context)!;
        foreach (var info in manager.GetInstalledProvidersForPackage(context.PackageName!, null) ?? [])
        {
            if (info.Provider is not { } provider) continue;
            if (ReceiverType(provider.ClassName) is { } type && ContentOf(type) == content)
            {
                found = provider;
                break;
            }
        }
        if (found is null)
            Log.Warn(LogTag, $"Widgets: the app declares no receiver for {content.Name} (a HultUIWidget<{content.Name}> with an appwidget-provider); nothing to update");
        lock (s_gate) s_providers[content] = found;
        return found;
    }

    private static Type? ReceiverType(string javaClass)
    {
        try
        {
            return Java.Interop.JniRuntime.CurrentRuntime.TypeManager.GetType(new Java.Interop.JniTypeSignature(javaClass.Replace('.', '/')));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Type? ContentOf(Type receiver)
    {
        for (var t = receiver; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(HultUIWidget<>))
                return t.GetGenericArguments()[0];
        return null;
    }

    /// <summary>A mapped tree replayed onto <c>RemoteViews</c>: one per update, so each image is decoded
    /// once and every tree shows the same <see cref="Bitmap"/>, which Android sends once (the build's
    /// probe: a size map's three trees with one bitmap counted it once).</summary>
    private sealed class Replay(Context context, ComponentName provider, Type content)
    {
        private readonly Dictionary<(WidgetImage, WidgetImageSize), Bitmap> _images = [];
        private readonly float _density = context.Resources?.DisplayMetrics?.Density ?? 1;
        private readonly string _package = context.PackageName!;
        private readonly string _contentKey = $"{content.FullName}, {content.Assembly.GetName().Name}";

        /// <summary>What the decoded images take, for a refusal's message.</summary>
        public long ImageBytes => _images.Values.Sum(b => (long)b.ByteCount);

        public RemoteViews Build(MappedView view)
        {
            var views = new RemoteViews(_package, LayoutId(view.Layout));
            int id = ViewId(view.Kind);
            foreach (var call in view.Calls) Apply(views, id, call);
            foreach (var child in view.Children) views.AddView(id, Build(child));
            return views;
        }

        private void Apply(RemoteViews views, int id, WidgetCall call)
        {
            switch (call)
            {
                case WidgetCall.Empty:
                    views.RemoveAllViews(id);
                    break;
                case WidgetCall.Text t:
                    views.SetTextViewText(id, t.Value);
                    break;
                case WidgetCall.MaxLines m:
                    views.SetInt(id, "setMaxLines", m.Lines);
                    break;
                case WidgetCall.Gravity g:
                    views.SetInt(id, "setGravity", g.Value);
                    break;
                case WidgetCall.Padding p:
                    int px = (int)Math.Round(p.Dp * _density);
                    views.SetViewPadding(id, px, px, px, px);
                    break;
                case WidgetCall.Background b:
                    views.SetInt(id, "setBackgroundResource", ColorId(b.Color));
                    break;
                case WidgetCall.Description d:
                    views.SetContentDescription(id, d.Value);
                    break;
                case WidgetCall.Click c:
                    views.SetOnClickPendingIntent(id, Pending(c.Action, c.CheckedAfter, mutable: false));
                    break;
                case WidgetCall.Checked k when OperatingSystem.IsAndroidVersionAtLeast(31):
                    views.SetCompoundButtonChecked(id, k.Value);
                    break;
                case WidgetCall.CheckedChange k when OperatingSystem.IsAndroidVersionAtLeast(31):
                    // Mutable: Android adds the new state (EXTRA_CHECKED) to it.
                    views.SetOnCheckedChangeResponse(id, RemoteViews.RemoteResponse.FromPendingIntent(Pending(k.Action, null, mutable: true)));
                    break;
                case WidgetCall.Box box:
                    views.SetTextViewCompoundDrawablesRelative(id, box.Ticked ? Resource.Drawable.hultui_widget_box_on : Resource.Drawable.hultui_widget_box_off, 0, 0, 0);
                    break;
                case WidgetCall.Image i:
                    views.SetImageViewBitmap(id, Image(i.Source, i.Size));
                    break;
                case WidgetCall.Progress g:
                    views.SetProgressBar(id, 100, g.Percent, false);
                    break;
            }
        }

        /// <summary>
        /// A background action: a broadcast to the widget's receiver. An opening one: the app's launch
        /// intent with HultUI's extras. Each has a data URI of its own, so Android merges no two of them.
        /// </summary>
        private PendingIntent Pending(WidgetAction action, bool? checkedAfter, bool mutable)
        {
            var uri = new Uri.Builder().Scheme(Scheme)!.Authority(action.OpensApp ? "open" : "press")!.AppendPath(action.Name)!;
            if (action.Argument is { } argument) uri.AppendQueryParameter("a", argument);
            if (checkedAfter is { } after) uri.AppendQueryParameter("c", after ? "1" : "0");
            var flags = (mutable ? PendingIntentFlags.Mutable : PendingIntentFlags.Immutable) | PendingIntentFlags.UpdateCurrent;
            if (!action.OpensApp)
            {
                var press = new Intent(PressAction).SetComponent(provider)!.SetData(uri.Build())!;
                return PendingIntent.GetBroadcast(context, 0, press, flags)!;
            }
            var open = context.PackageManager!.GetLaunchIntentForPackage(_package)
                ?? throw new InvalidOperationException($"The app has no launcher activity for {content.Name}'s \"{action.Name}\" to open.");
            open.SetData(uri.AppendQueryParameter("w", content.Name)!.Build())
                .PutExtra(OpenExtra, action.Name)!
                .PutExtra(ArgumentExtra, action.Argument)!
                .PutExtra(ContentExtra, _contentKey)!
                .AddFlags(ActivityFlags.NewTask);
            return PendingIntent.GetActivity(context, 0, open, flags)!;
        }

        /// <summary>The image decoded once per update, scaled down and cropped to its view's pixels.</summary>
        private Bitmap Image(WidgetImage source, WidgetImageSize size)
        {
            if (_images.TryGetValue((source, size), out var known)) return known;
            var (widthDp, heightDp) = size switch
            {
                WidgetImageSize.Icon => (24, 24),
                WidgetImageSize.Thumbnail => (48, 48),
                _ => (64, 96),
            };
            int width = (int)Math.Ceiling(widthDp * _density), height = (int)Math.Ceiling(heightDp * _density);
            byte[] bytes = source.Encoded.ToArray();
            // Read the size first: a camera's photo decoded whole would take tens of megabytes in a receiver.
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
            int sample = 1;
            while (bounds.OutWidth / (sample * 2) >= width && bounds.OutHeight / (sample * 2) >= height) sample *= 2;
            var bitmap = BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, new BitmapFactory.Options { InSampleSize = sample })
                ?? throw new ArgumentException($"{content.Name} has an image Android can't decode.");
            float scale = Math.Max((float)width / bitmap.Width, (float)height / bitmap.Height);
            if (scale < 1)
                bitmap = Replace(bitmap, Bitmap.CreateScaledBitmap(bitmap, Math.Max(width, (int)Math.Round(bitmap.Width * scale)), Math.Max(height, (int)Math.Round(bitmap.Height * scale)), true)!);
            if (bitmap.Width > width || bitmap.Height > height)
            {
                int w = Math.Min(width, bitmap.Width), h = Math.Min(height, bitmap.Height);
                bitmap = Replace(bitmap, Bitmap.CreateBitmap(bitmap, (bitmap.Width - w) / 2, (bitmap.Height - h) / 2, w, h)!);
            }
            _images[(source, size)] = bitmap;
            return bitmap;
        }

        private static Bitmap Replace(Bitmap old, Bitmap made)
        {
            if (!ReferenceEquals(old, made)) old.Recycle();
            return made;
        }

        private static int ViewId(WidgetViewKind kind) => kind switch
        {
            WidgetViewKind.Root => global::Android.Resource.Id.Background,
            WidgetViewKind.Container => Resource.Id.hultui_widget_box,
            WidgetViewKind.Text => Resource.Id.hultui_widget_text,
            WidgetViewKind.Button => Resource.Id.hultui_widget_button,
            WidgetViewKind.Check => Resource.Id.hultui_widget_check,
            WidgetViewKind.Image => Resource.Id.hultui_widget_image,
            WidgetViewKind.Progress => Resource.Id.hultui_widget_progress,
            _ => Resource.Id.hultui_widget_spacer,
        };

        private static int ColorId(WidgetColor color) => color switch
        {
            WidgetColor.Surface => Resource.Color.hultui_widget_surface,
            WidgetColor.OnSurface => Resource.Color.hultui_widget_on_surface,
            WidgetColor.Muted => Resource.Color.hultui_widget_muted,
            WidgetColor.Accent => Resource.Color.hultui_widget_accent,
            _ => Resource.Color.hultui_widget_on_accent,
        };

        private static int LayoutId(string layout) => layout switch
        {
            "hultui_widget_root" => Resource.Layout.hultui_widget_root,
            "hultui_widget_column" => Resource.Layout.hultui_widget_column,
            "hultui_widget_column_wrap" => Resource.Layout.hultui_widget_column_wrap,
            "hultui_widget_column_fill" => Resource.Layout.hultui_widget_column_fill,
            "hultui_widget_row" => Resource.Layout.hultui_widget_row,
            "hultui_widget_row_wrap" => Resource.Layout.hultui_widget_row_wrap,
            "hultui_widget_row_fill" => Resource.Layout.hultui_widget_row_fill,
            "hultui_widget_stack" => Resource.Layout.hultui_widget_stack,
            "hultui_widget_stack_wrap" => Resource.Layout.hultui_widget_stack_wrap,
            "hultui_widget_stack_fill" => Resource.Layout.hultui_widget_stack_fill,
            "hultui_widget_stack_cell" => Resource.Layout.hultui_widget_stack_cell,
            "hultui_widget_text_title_onsurface" => Resource.Layout.hultui_widget_text_title_onsurface,
            "hultui_widget_text_title_muted" => Resource.Layout.hultui_widget_text_title_muted,
            "hultui_widget_text_title_accent" => Resource.Layout.hultui_widget_text_title_accent,
            "hultui_widget_text_title_onaccent" => Resource.Layout.hultui_widget_text_title_onaccent,
            "hultui_widget_text_body_onsurface" => Resource.Layout.hultui_widget_text_body_onsurface,
            "hultui_widget_text_body_muted" => Resource.Layout.hultui_widget_text_body_muted,
            "hultui_widget_text_body_accent" => Resource.Layout.hultui_widget_text_body_accent,
            "hultui_widget_text_body_onaccent" => Resource.Layout.hultui_widget_text_body_onaccent,
            "hultui_widget_text_caption_onsurface" => Resource.Layout.hultui_widget_text_caption_onsurface,
            "hultui_widget_text_caption_muted" => Resource.Layout.hultui_widget_text_caption_muted,
            "hultui_widget_text_caption_accent" => Resource.Layout.hultui_widget_text_caption_accent,
            "hultui_widget_text_caption_onaccent" => Resource.Layout.hultui_widget_text_caption_onaccent,
            "hultui_widget_button" => Resource.Layout.hultui_widget_button,
            "hultui_widget_check" => Resource.Layout.hultui_widget_check,
            "hultui_widget_image_icon" => Resource.Layout.hultui_widget_image_icon,
            "hultui_widget_image_thumbnail" => Resource.Layout.hultui_widget_image_thumbnail,
            "hultui_widget_image_poster" => Resource.Layout.hultui_widget_image_poster,
            "hultui_widget_progress" => Resource.Layout.hultui_widget_progress,
            "hultui_widget_progress_row" => Resource.Layout.hultui_widget_progress_row,
            "hultui_widget_spacer_row" => Resource.Layout.hultui_widget_spacer_row,
            "hultui_widget_spacer_column" => Resource.Layout.hultui_widget_spacer_column,
            _ => throw new ArgumentException($"HultUI has no widget layout \"{layout}\"."),
        };
    }
}
