using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Reactivity;

namespace HultUI.Core.Builders;

/// <summary>A form's fields: a label, a control, a hint and what is wrong with the value.</summary>
/// <example><code>
/// Field.New("Email address", TextInput.New(Email).OnTextChanged(v => Email = v).MaxLength(254))
///     .Required()
///     .Hint("Used only to sign in")
///     .Error(emailError)              // null: nothing is wrong
/// </code></example>
public static class Field
{
    /// <summary>
    /// <paramref name="control"/> under <paramref name="label"/>, which is also its name for a screen reader
    /// and focuses it when clicked. The control fills the field's width unless it has one of its own. Several
    /// controls in a container, such as radio buttons, are a group with the label as its name.
    /// </summary>
    public static FieldElement New(string label, Element control, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new FieldElement(label, control, control).WithOrigin(file, line);

    /// <summary>
    /// As <see cref="New(string, Element, string?, int)"/>, for a control that has something beside it:
    /// <paramref name="content"/> is the row with both, and <paramref name="control"/> the ref to the one the
    /// label is for.
    /// <example><code>
    /// Field.New("Folder", Flex.Row(gap: 8).Children(
    ///     TextInput.New(Folder).FlexGrow(1).WithRef(_folder), Button.New("Browse…")), _folder)
    /// </code></example>
    /// </summary>
    /// <exception cref="ArgumentException">No element built so far has the ref.</exception>
    public static FieldElement New<T>(string label, Element content, Ref<T> control, [OriginFile] string? file = null, [OriginLine] int line = 0)
        where T : Element =>
        new FieldElement(label, content, control.Current ?? throw new ArgumentException("No element has this ref yet: give it to one in the content with WithRef.", nameof(control)))
            .WithOrigin(file, line);

    /// <summary>A control that says its own label, such as a check box: with a hint, an error and a star, and no
    /// text above it.</summary>
    public static FieldElement New(Element control, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new FieldElement(null, control, control).WithOrigin(file, line);

    /// <summary>
    /// Moves the focus to the first element in <paramref name="root"/> with an error
    /// (<see cref="FieldElement.Error"/> or <see cref="Element.AccessibleError"/>) and scrolls it into view: for
    /// a form that could not be sent. A reader then says that field and what is wrong with it, and the other
    /// fields' new errors are not announced: it says each as the user gets there. It looks at the
    /// start of the next frame, so a handler can set its errors and call this at once. With no error, or with
    /// <paramref name="root"/> null or not in a window, nothing happens.
    /// </summary>
    public static void FocusFirstError(Element? root)
    {
        if (root?.OverlayHost is IPreFrameHost host)
            host.RunBeforeNextFrame(() => { if (FirstError(root) is { } first) host.FocusAndReveal(first); });
    }

    private static Element? FirstError(Element element)
    {
        if (element.AccessibleError is not null)
        {
            // The control itself, or the first one in a group.
            if (element.IsFocusable) return element;
            if (FocusTraversal.FindNext(element, null, controlsOnly: true) is { } inside) return inside;
        }
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
            if (FirstError(children[i]) is { } found) return found;
        return null;
    }
}
