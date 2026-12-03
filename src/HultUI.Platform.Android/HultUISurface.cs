using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Org.Libsdl.App;
using Log = Android.Util.Log;

namespace HultUI.Platform.Android;

/// <summary>
/// SDL's surface with HultUI's text fields on it for Android's autofill (docs/design/AUTOFILL.md):
/// <see cref="HultUIActivity"/> makes it in place of SDL's own (<c>createSDLSurface</c>). Autofill
/// asks a view for its virtual children and fills them through two methods only a subclass can
/// answer, where TalkBack's provider is handed to SDL's surface through a delegate. Everything else
/// is SDL's surface as SDL made it.
/// </summary>
internal sealed class HultUISurface : SDLSurface
{
    private const string LogTag = "HultUI";

    private readonly AndroidAutofill? _autofill;

    [DynamicDependency(nameof(GetAutofill_Landroid_util_SparseArray_Handler))]
    public HultUISurface(Context context, AndroidAutofill autofill) : base(context)
    {
        _autofill = autofill;
        // The surface itself is no field, but its virtual children are.
        ImportantForAutofill = ImportantForAutofill.Yes;
    }

    // The Java VM's handle to a surface it already has; nothing to fill through.
    private HultUISurface(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { }

    public override void OnProvideAutofillVirtualStructure(ViewStructure? structure, [GeneratedEnum] AutofillFlags flags)
    {
        base.OnProvideAutofillVirtualStructure(structure, flags);
        if (structure is not null) _autofill?.ProvideStructure(this, structure);
    }

    /// <summary>
    /// Never called: Android's <c>autofill(SparseArray)</c> arrives at
    /// <see cref="OnAutofill"/> instead. The override is what puts the method on the surface's Java
    /// class; the handler of the same name as View's below is what the runtime binds it to.
    /// </summary>
    public override void Autofill(SparseArray? values) { }

    // Android's autofill(SparseArray) is bound to the handler named in View's [Register], looked for
    // from this class up, so this one, of the same name, is found first. The binding's own makes a
    // managed SparseArray of the argument and threw (CoreCLR, .NET for Android 37.2): it took the
    // generic SparseArray<E> for android.util.SparseArray, which cannot be made, and the app ended as
    // a login was picked (the emulator, 2026-12-03). This one hands the raw reference on.
    private static Delegate? s_autofillHandler;

    private delegate void AutofillMarshal(IntPtr jnienv, IntPtr native__this, IntPtr native_values);

    private static Delegate GetAutofill_Landroid_util_SparseArray_Handler() =>
        s_autofillHandler ??= new AutofillMarshal(OnAutofill);

    private static void OnAutofill(IntPtr jnienv, IntPtr native__this, IntPtr native_values)
    {
        // Nothing may be thrown back into Java.
        try
        {
            Java.Lang.Object.GetObject<HultUISurface>(native__this, JniHandleOwnership.DoNotTransfer)?._autofill?.Fill(native_values);
        }
        catch (Exception e)
        {
            Log.Error(LogTag, "autofill: the fill failed: " + e.GetType().Name + ": " + e.Message);
        }
    }
}
