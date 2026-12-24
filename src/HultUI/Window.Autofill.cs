using System.Runtime.CompilerServices;
using HultUI.Core.Elements;
using HultUI.Core.Platform;

namespace HultUI;

/// <summary>
/// A text field as a platform's autofill service is shown it (docs/design/AUTOFILL.md): a password
/// manager reads these to offer a login, and fills them by <see cref="Id"/>.
/// </summary>
/// <param name="Id">The field's number: the same for the same field while it lives, never 0.</param>
/// <param name="Kind">What it holds, as its keyboard is asked for it: a masked field is
/// <see cref="TextInputKind.Password"/>. A service tells a username from a password by it.</param>
/// <param name="Name">Its accessible name, if it has one.</param>
/// <param name="Placeholder">Its placeholder, if it has one.</param>
/// <param name="Value">Its value.</param>
/// <param name="X">Its border box's left edge in window pixels (the surface's).</param>
/// <param name="Y">Its border box's top edge in window pixels.</param>
/// <param name="Width">Its border box's width in window pixels.</param>
/// <param name="Height">Its border box's height in window pixels.</param>
internal readonly record struct AutofillField(int Id, TextInputKind Kind, string? Name, string? Placeholder,
    string Value, int X, int Y, int Width, int Height);

/// <summary>
/// A platform's autofill (HultUI.Platform.Android's, Android's autofill framework), told by the
/// window on HultUI's UI thread what its text fields do. The platform fills them back through
/// <see cref="Window.ApplyAutofill"/>, on the same thread.
/// </summary>
internal interface IAutofillPlatform
{
    /// <summary>The focus entered a field. <paramref name="form"/> is every field the window has
    /// around it, it among them, in the order they are laid out in the tree.</summary>
    void Entered(Window window, IReadOnlyList<AutofillField> form, int focused);

    /// <summary>The focus left the field it entered.</summary>
    void Exited(Window window, int id);

    /// <summary>A field's value changed: typed, pasted, or filled.</summary>
    void ValueChanged(Window window, int id, string value);

    /// <summary>The focused field moved or changed size in the window: the page moved up for the
    /// keyboard, scrolled, or a line came in above it. A service's list of logins sits under the
    /// field, so it moves with it.</summary>
    void Moved(Window window, AutofillField field);

    /// <summary>Every field of the form left the window: a form sent and replaced by the next
    /// page, which is when a service offers to save what was typed.</summary>
    void Gone(Window window);
}

public sealed partial class Window
{
    /// <summary>The platform's autofill, set by HultUI.Platform.Android before the app runs; null
    /// on the desktop, where no system service fills an app's fields.</summary>
    internal static IAutofillPlatform? AutofillPlatform { get; set; }

    // Each field's number, the same for its life: a service matches its answer to the fields by it.
    private static readonly ConditionalWeakTable<TextInputElement, StrongBox<int>> s_autofillIds = new();
    private static int s_lastAutofillId;

    // The field the focus is in, as the platform was told, and its value and place as last told.
    private TextInputElement? _autofillFocused;
    private string? _autofillValue;
    private AutofillField _autofillPlace;
    // The fields the platform was last shown, until they have all left the window.
    private List<TextInputElement>? _autofillForm;

    private static int AutofillId(TextInputElement field) =>
        s_autofillIds.GetValue(field, static _ => new StrongBox<int>(Interlocked.Increment(ref s_lastAutofillId))).Value;

    private static bool TakesAutofill(TextInputElement field) => field.IsEnabledForAccessibility && !field.ReadOnly;

    /// <summary>The key target moved (<see cref="ResolveTextInput"/>): the platform is told the focus
    /// left a field, and entered one, with the fields around it.</summary>
    private void AutofillFocusMoved(Element? target)
    {
        if (AutofillPlatform is not { } platform) return;
        var field = target is TextInputElement { IsHosted: true } input && TakesAutofill(input) ? input : null;
        if (ReferenceEquals(field, _autofillFocused)) return;
        if (_autofillFocused is { } left) platform.Exited(this, AutofillId(left));
        _autofillFocused = null;
        _autofillValue = null;
        if (field is null) return;

        var form = AutofillForm(field);
        _autofillForm = form;
        _autofillFocused = field;
        _autofillValue = field.Text;
        var described = new List<AutofillField>(form.Count);
        foreach (var each in form)
        {
            var one = DescribeForAutofill(each);
            if (ReferenceEquals(each, field)) _autofillPlace = one;
            described.Add(one);
        }
        platform.Entered(this, described, AutofillId(field));
    }

    /// <summary>
    /// Once per pass, after rendering (<see cref="Application"/>): a value typed into the focused
    /// field since the last pass, the focused field moved, and a form all of whose fields have left
    /// the window.
    /// </summary>
    internal void UpdateAutofill()
    {
        if (AutofillPlatform is not { } platform) return;
        if (_autofillFocused is { IsHosted: true } focused)
        {
            if (focused.Text != _autofillValue)
            {
                _autofillValue = focused.Text;
                platform.ValueChanged(this, AutofillId(focused), focused.Text);
            }
            var place = DescribeForAutofill(focused);
            if ((place.X, place.Y, place.Width, place.Height) != (_autofillPlace.X, _autofillPlace.Y, _autofillPlace.Width, _autofillPlace.Height))
            {
                _autofillPlace = place;
                platform.Moved(this, place);
            }
        }
        if (_autofillForm is { } form && form.TrueForAll(static f => !f.IsHosted))
        {
            _autofillForm = null;
            if (_autofillFocused is { IsHosted: false })
            {
                _autofillFocused = null;
                _autofillValue = null;
            }
            platform.Gone(this);
        }
    }

    /// <summary>
    /// The platform's service filled fields (a password manager's login picked): each value
    /// replaces its field's as a paste over the whole value would, one edit that Ctrl+Z takes back
    /// and the app hears through <c>TextChanged</c>. Only fields of the form the platform was last
    /// shown, still in the window and enabled. On HultUI's UI thread.
    /// </summary>
    internal void ApplyAutofill(IReadOnlyList<(int Id, string Value)> values)
    {
        if (_autofillForm is not { } form) return;
        foreach (var (id, value) in values)
        {
            foreach (var field in form)
            {
                if (AutofillId(field) != id || !field.IsHosted || !TakesAutofill(field)) continue;
                field.SetValueFromAssistiveTool(value);
                if (ReferenceEquals(field, _autofillFocused)) _autofillValue = field.Text;
                AutofillPlatform?.ValueChanged(this, id, field.Text);
            }
        }
    }

    /// <summary>The fields a service is shown with <paramref name="focused"/>: every enabled text
    /// field on the same layer (the window's tree, or the overlay it is in) that is laid out and
    /// can be hit, in tree order.</summary>
    private static List<TextInputElement> AutofillForm(TextInputElement focused)
    {
        Element root = focused;
        while (root.Parent is { } parent) root = parent;
        var form = new List<TextInputElement>();
        Collect(root, form);
        if (!form.Contains(focused)) form.Insert(0, focused);
        return form;

        static void Collect(Element element, List<TextInputElement> form)
        {
            if (!element.IsHitTestVisible) return;
            if (element is TextInputElement { IsHosted: true } field && TakesAutofill(field)
                && field.WindowBorderBox is { Width: > 0, Height: > 0 })
                form.Add(field);
            foreach (var child in element.Children) Collect(child, form);
        }
    }

    private AutofillField DescribeForAutofill(TextInputElement field)
    {
        float scale = PlatformWindow.DisplayScale;
        var box = field.WindowBorderBox;
        int x = (int)MathF.Round(box.X * scale), y = (int)MathF.Round(box.Y * scale);
        return new AutofillField(AutofillId(field), field.RequestedInputKind,
            string.IsNullOrEmpty(field.AccessibleName) ? null : field.AccessibleName,
            string.IsNullOrEmpty(field.Placeholder) ? null : field.Placeholder,
            field.Text, x, y,
            (int)MathF.Round((box.X + box.Width) * scale) - x,
            (int)MathF.Round((box.Y + box.Height) * scale) - y);
    }
}
