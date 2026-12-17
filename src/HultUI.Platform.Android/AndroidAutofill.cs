using Android.App;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Views.Autofill;
using HultUI.Core.Platform;
using HultUI.Platform.SDL3;
using Log = Android.Util.Log;
using Rect = Android.Graphics.Rect;

namespace HultUI.Platform.Android;

/// <summary>
/// Android's autofill for HultUI's text fields (docs/design/AUTOFILL.md): each field is a virtual
/// view of SDL's surface (<see cref="HultUISurface"/>), so a password manager sees a username and a
/// password field where Android otherwise sees one opaque surface, and SDL's hidden keyboard view.
/// The window tells it, on HultUI's UI thread, as the focus enters and leaves fields and their
/// values change (<see cref="IAutofillPlatform"/>); it tells Android's
/// <see cref="AutofillManager"/>, on Android's main thread, which asks the surface for the fields
/// and fills them back through it. Values are never logged.
/// </summary>
internal sealed class AndroidAutofill : IAutofillPlatform
{
    private const string Tag = "HultUI";

    private readonly Activity _activity;

    // Android's main thread only, from here down.
    private View? _host;
    private AutofillManager? _manager;
    private Form? _form;
    // The field whose list of logins Android shows under it, if any, and the place Android was
    // last given for the focused field.
    private int? _listShown;
    private Rect? _placed;

    public AndroidAutofill(Activity activity) => _activity = activity;

    /// <summary>The view the fields are virtual views of: SDL's surface, as HultUIActivity makes it.</summary>
    public void SetHost(View host) => _host = host;

    private AutofillManager? Manager
    {
        get
        {
            if (_manager is null
                && _activity.GetSystemService(Java.Lang.Class.FromType(typeof(AutofillManager)))?.JavaCast<AutofillManager>() is { } manager)
            {
                _manager = manager;
                // When the list shows and hides (Moved).
                manager.RegisterCallback(new ListEvents(this));
            }
            return _manager;
        }
    }

    // ──── The window's side: HultUI's UI thread, each handed to Android's main thread ────

    public void Entered(HultUI.Window window, IReadOnlyList<AutofillField> form, int focused)
    {
        var next = new Form(window, [.. form], focused);
        _activity.RunOnUiThread(() =>
        {
            TellHeldValue();
            _form = next;
            if (_host is not { } host || Manager is not { IsEnabled: true } manager || next.Find(focused) is not { } field) return;
            var bounds = ScreenBounds(host, field);
            Log.Debug(Tag, $"autofill: entered field {focused} of {next.Fields.Length} at {bounds.ToShortString()}");
            _placed = bounds;
            manager.NotifyViewEntered(host, focused, bounds);
        });
    }

    public void Exited(HultUI.Window window, int id) => _activity.RunOnUiThread(() =>
    {
        TellHeldValue();
        if (_host is { } host && Manager is { IsEnabled: true } manager) manager.NotifyViewExited(host, id);
    });

    /// <summary>
    /// A field's value, told Android once it has stayed the same for <see cref="QuietMillis"/>
    /// (docs/design/AUTOFILL.md §8). Android's list of logins under a field takes the window's key
    /// focus and hands the keys it does not use back to the app; once a value matches none of its
    /// logins, it hides itself, and the keys still on their way are lost: the app drops those
    /// that come back after the list's popup closed, as its window has no focus, and Android's
    /// input dispatcher drops those sent to the list's window after it went, until the focus is the
    /// app's again (65 ms on the emulator). A burst of keys (a hardware keyboard's macro, a
    /// security key typing a static password, <c>adb shell input text</c>) lost a third of a
    /// 64-character token in a password field, and an <c>EditText</c> lost as much. Told only
    /// when typing pauses, the list hides with no key on its way. The form's copy, which a fill
    /// request reads, takes the value at once.
    /// </summary>
    public void ValueChanged(HultUI.Window window, int id, string value) => _activity.RunOnUiThread(() =>
    {
        _form?.SetValue(id, value);
        if (_held is { } held && held.Id != id) TellHeldValue();
        _held = (id, value);
        _heldAt = SystemClock.UptimeMillis();
        if (_tellScheduled) return;
        _tellScheduled = true;
        Handler.PostDelayed(TellWhenQuiet, QuietMillis);
    });

    /// <summary>How long a value stays the same before Android is told it: longer than the time
    /// between a typist's keys, so the list hides in a pause.</summary>
    private const long QuietMillis = 500;

    // The last value not yet told, and when it changed (SystemClock.UptimeMillis).
    private (int Id, string Value)? _held;
    private long _heldAt;
    private bool _tellScheduled;
    private Handler? _handler;

    private Handler Handler => _handler ??= new Handler(Looper.MainLooper!);

    private void TellWhenQuiet()
    {
        _tellScheduled = false;
        if (_held is null) return;
        long quiet = SystemClock.UptimeMillis() - _heldAt;
        if (quiet < QuietMillis)
        {
            _tellScheduled = true;
            Handler.PostDelayed(TellWhenQuiet, QuietMillis - quiet);
            return;
        }
        TellHeldValue();
    }

    /// <summary>The value held back, told now: before the focus moves and before the form is
    /// committed, so Android has each field's last value.</summary>
    private void TellHeldValue()
    {
        if (_held is not { } held) return;
        _held = null;
        if (_host is { } host && Manager is { IsEnabled: true } manager)
            manager.NotifyValueChanged(host, held.Id, AutofillValue.ForText(held.Value));
    }

    /// <summary>
    /// The focused field moved (the page moved up for the keyboard). A list of logins under it is
    /// moved with it (<see cref="PlaceList"/>) once Android shows it; a list in the keyboard's strip
    /// has no place.
    /// </summary>
    public void Moved(HultUI.Window window, AutofillField field) => _activity.RunOnUiThread(() =>
    {
        _form?.SetPlace(field);
        if (_listShown == field.Id) PlaceList(field.Id);
    });

    /// <summary>
    /// The list of logins under the focused field, moved to the field's place: the field left and
    /// entered again there. Entered alone does not move it: Android takes a second entry into the
    /// view it is in as the same and keeps the old place (on the emulator the list sat 410 pixels
    /// below the field, where it was before the keyboard came up). Only while the list shows, when
    /// Android has the service's answer: before it, leaving and entering again cancelled the
    /// request to the service and started one the keyboard never answered (a Galaxy S25), so no
    /// list came at all.
    /// </summary>
    private void PlaceList(int id)
    {
        if (_host is not { } host || Manager is not { IsEnabled: true } manager
            || _form is not { } form || form.Focused != id || form.Find(id) is not { } field) return;
        var bounds = ScreenBounds(host, field);
        if (_placed is { } placed && (placed.Left, placed.Top, placed.Right, placed.Bottom) == (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)) return;
        Log.Debug(Tag, $"autofill: list of field {id} moved to {bounds.ToShortString()}");
        _placed = bounds;
        TellHeldValue();
        manager.NotifyViewExited(host, id);
        manager.NotifyViewEntered(host, id, bounds);
    }

    /// <summary>Android's word that a field's list of logins shows or hid. A list shown where the
    /// field was before it moved is moved to it.</summary>
    private void OnListEvent(int id, AutofillEventType e)
    {
        if (e == AutofillEventType.InputShown)
        {
            _listShown = id;
            PlaceList(id);
        }
        else if (_listShown == id)
            _listShown = null;
    }

    private sealed class ListEvents(AndroidAutofill owner) : AutofillManager.AutofillCallback
    {
        public override void OnAutofillEvent(View view, int virtualId, [GeneratedEnum] AutofillEventType e) =>
            owner.OnListEvent(virtualId, e);
    }

    /// <summary>The form left the window: the page after a sign-in, say. Committed, so a service
    /// that filled or saw typed a login offers to save it, as for an activity's own fields when it
    /// ends.</summary>
    public void Gone(HultUI.Window window) => _activity.RunOnUiThread(() =>
    {
        TellHeldValue();
        _form = null;
        _listShown = null;
        _placed = null;
        if (Manager is { IsEnabled: true } manager) manager.Commit();
    });

    // ──── The surface's side: Android's main thread ────

    /// <summary>
    /// The fields, as the virtual children of the surface's node (<c>onProvideAutofillVirtualStructure</c>):
    /// each an <c>EditText</c> with its autofill hint from its kind, its keyboard's input type,
    /// its place in the surface, and its value, marked sensitive so a fill request carries none of it.
    /// </summary>
    public void ProvideStructure(View host, ViewStructure structure)
    {
        if (_form is not { } form || structure.AutofillId is not { } hostId) return;
        string? package = host.Context?.PackageName;
        int first = structure.AddChildCount(form.Fields.Length);
        for (int i = 0; i < form.Fields.Length; i++)
        {
            var field = form.Fields[i];
            if (structure.NewChild(first + i) is not { } child) continue;
            child.SetAutofillId(hostId, field.Id);
            child.SetAutofillType(AutofillType.Text);
            child.SetAutofillValue(AutofillValue.ForText(field.Value));
            child.SetDataIsSensitive(true);
            if (Hint(field.Kind) is { } hint)
            {
                child.SetAutofillHints([hint]);
                // The resource name some services read where an app gives no hint.
                child.SetId(field.Id, package, "id", hint);
            }
            child.SetInputType(SDL3Window.AndroidInputType(field.Kind, multiline: false));
            child.SetClassName("android.widget.EditText");
            child.SetDimens(ToView(field.X), ToView(field.Y), 0, 0, ToView(field.Width), ToView(field.Height));
            child.SetVisibility(ViewStates.Visible);
            child.SetEnabled(true);
            child.SetFocusable(true);
            child.SetFocused(field.Id == form.Focused);
            if ((field.Placeholder ?? field.Name) is { } shown) child.Hint = shown;
            if (field.Name is { } name) child.SetContentDescription(name);
        }
    }

    /// <summary>
    /// A service's values (a login picked from a password manager's list), handed to the window on
    /// HultUI's UI thread, which fills the fields as a paste would. <paramref name="values"/> is
    /// Android's <c>SparseArray&lt;AutofillValue&gt;</c>, read through JNI: the binding's own
    /// <c>SparseArray</c> could not be made for it (<see cref="HultUISurface"/>).
    /// </summary>
    public void Fill(IntPtr values)
    {
        if (values == IntPtr.Zero || _form is not { } form) return;
        var filled = new List<(int Id, string Value)>();
        IntPtr type = JNIEnv.GetObjectClass(values);
        try
        {
            IntPtr size = JNIEnv.GetMethodID(type, "size", "()I");
            IntPtr keyAt = JNIEnv.GetMethodID(type, "keyAt", "(I)I");
            IntPtr valueAt = JNIEnv.GetMethodID(type, "valueAt", "(I)Ljava/lang/Object;");
            int count = JNIEnv.CallIntMethod(values, size);
            for (int i = 0; i < count; i++)
            {
                int id = JNIEnv.CallIntMethod(values, keyAt, new JValue(i));
                var value = Java.Lang.Object.GetObject<AutofillValue>(
                    JNIEnv.CallObjectMethod(values, valueAt, new JValue(i)), JniHandleOwnership.TransferLocalRef);
                if (value is { IsText: true } && value.TextValue is { } text) filled.Add((id, text));
            }
        }
        finally
        {
            JNIEnv.DeleteLocalRef(type);
        }
        if (filled.Count == 0) return;
        // A value typed before the pick and not yet told is older than the fill: told after it,
        // Android would take the filled field for one the user changed.
        if (_held is { } held && filled.Exists(f => f.Id == held.Id)) _held = null;
        Log.Info(Tag, $"autofill: {filled.Count} field(s) filled");
        var window = form.Window;
        window.Application.Post(() => window.ApplyAutofill(filled));
    }

    /// <summary>Android's hint for a kind, or none: a field of no kind a service fills (a server's
    /// address, a search) is still shown it, as an <c>EditText</c> of no hint is.</summary>
    private static string? Hint(TextInputKind kind) => kind switch
    {
        TextInputKind.Username => View.AutofillHintUsername,
        TextInputKind.Password => View.AutofillHintPassword,
        TextInputKind.Email => View.AutofillHintEmailAddress,
        TextInputKind.Phone => View.AutofillHintPhone,
        TextInputKind.Name => View.AutofillHintName,
        _ => null,
    };

    /// <summary>Window pixels (the surface's buffer) as the view's: the same but on a TV, whose
    /// surface is drawn at the panel's size (<see cref="SDL3Window.PlatformSurfaceScale"/>).</summary>
    private static int ToView(int pixels) => (int)MathF.Round(pixels / SDL3Window.PlatformSurfaceScale);

    private static Rect ScreenBounds(View host, AutofillField field)
    {
        var at = new int[2];
        host.GetLocationOnScreen(at);
        int left = at[0] + ToView(field.X), top = at[1] + ToView(field.Y);
        return new Rect(left, top, left + ToView(field.Width), top + ToView(field.Height));
    }

    /// <summary>The fields the window last showed, with their values as last told.</summary>
    private sealed class Form(HultUI.Window window, AutofillField[] fields, int focused)
    {
        public HultUI.Window Window { get; } = window;
        public AutofillField[] Fields { get; } = fields;
        public int Focused { get; } = focused;

        public AutofillField? Find(int id)
        {
            foreach (var field in Fields)
                if (field.Id == id) return field;
            return null;
        }

        public void SetValue(int id, string value)
        {
            for (int i = 0; i < Fields.Length; i++)
                if (Fields[i].Id == id) Fields[i] = Fields[i] with { Value = value };
        }

        public void SetPlace(AutofillField moved)
        {
            for (int i = 0; i < Fields.Length; i++)
                if (Fields[i].Id == moved.Id)
                    Fields[i] = Fields[i] with { X = moved.X, Y = moved.Y, Width = moved.Width, Height = moved.Height };
        }
    }
}
