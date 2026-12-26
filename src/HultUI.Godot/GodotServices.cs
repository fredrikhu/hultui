using System.Text;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using G = global::Godot;
using GDisplay = global::Godot.DisplayServer;

namespace HultUI.Godot;

/// <summary>Whether text is being typed here, and Godot's input method calls.</summary>
internal sealed class GodotTextInput(HultUIControl control) : ITextInputHost
{
    private bool _password;

    /// <summary>A text field has the keyboard.</summary>
    public bool Active { get; private set; }

    /// <summary>The input method composes in the field. Not in a password, which it would show and learn from.</summary>
    public bool Composes => Active && !_password;

    public void StartTextInput() => StartTextInput(TextInputKind.Text);

    public void StartTextInput(TextInputKind kind)
    {
        Active = true;
        _password = kind == TextInputKind.Password;
        control.SetInputMethod(!_password);
    }

    public void StopTextInput()
    {
        Active = false;
        control.SetInputMethod(false);
    }

    public void SetInputArea(Rect caretRect, int cursorOffset) => control.PlaceInputMethod(caretRect, cursorOffset);

    // Godot has no call for it. Taken from the window and given back, the input method drops what it was composing.
    public void ClearComposition()
    {
        control.SetInputMethod(false);
        if (Composes) control.SetInputMethod(true);
    }
}

/// <summary>
/// The system's clipboard, as far as Godot goes: text both ways, and a picture to read. Godot cannot write a picture, and
/// has neither HTML nor files.
/// </summary>
internal sealed class GodotClipboard : IClipboard
{
    private static bool Works => GDisplay.HasFeature(GDisplay.Feature.Clipboard);

    /// <summary>Null for an empty text too, which Godot also says is there.</summary>
    public string? GetText() => Works && GDisplay.ClipboardHas() && GDisplay.ClipboardGet() is { Length: > 0 } text ? text : null;

    public void SetText(string text)
    {
        if (Works) GDisplay.ClipboardSet(text);
    }

    public bool HasFormat(string mimeType) => Works && mimeType switch
    {
        ClipboardFormats.PlainText => GetText() is not null,
        ClipboardFormats.Png => GDisplay.ClipboardHasImage(),
        _ => false,
    };

    public byte[]? GetData(string mimeType)
    {
        if (mimeType == ClipboardFormats.PlainText) return GetText() is { } text ? Encoding.UTF8.GetBytes(text) : null;
        if (!HasFormat(mimeType)) return null;
        using var picture = GDisplay.ClipboardGetImage();
        return picture is null || picture.IsEmpty() ? null : picture.SavePngToBuffer();
    }

    /// <summary>The text of the selection. One without text leaves the clipboard as it was.</summary>
    public void SetData(IReadOnlyDictionary<string, byte[]> data)
    {
        if (data.TryGetValue(ClipboardFormats.PlainText, out var text)) SetText(Encoding.UTF8.GetString(text));
    }

    public void Clear() => SetText("");
}

/// <summary>The system's own file dialogs, which Godot opens over the control's window.</summary>
internal sealed class GodotFileDialogs(HultUIControl control) : IFileDialogs
{
    public bool IsAvailable => GDisplay.HasFeature(GDisplay.Feature.NativeDialogFile);

    public Task<string?> OpenFolderAsync(string? initialDirectory, CancellationToken cancellationToken) =>
        One(GDisplay.FileDialogMode.OpenDir, "", initialDirectory, null, cancellationToken);

    public Task<string?> OpenFileAsync(string? initialDirectory, IReadOnlyList<FileDialogFilter>? filters, CancellationToken cancellationToken) =>
        One(GDisplay.FileDialogMode.OpenFile, "", initialDirectory, filters, cancellationToken);

    public Task<IReadOnlyList<string>> OpenFilesAsync(string? initialDirectory, IReadOnlyList<FileDialogFilter>? filters, CancellationToken cancellationToken) =>
        Show(GDisplay.FileDialogMode.OpenFiles, "", initialDirectory, filters, cancellationToken);

    public Task<string?> SaveFileAsync(string suggestedFileName, string? initialDirectory, IReadOnlyList<FileDialogFilter>? filters, CancellationToken cancellationToken) =>
        One(GDisplay.FileDialogMode.SaveFile, suggestedFileName, initialDirectory, filters, cancellationToken);

    private async Task<string?> One(GDisplay.FileDialogMode mode, string name, string? directory, IReadOnlyList<FileDialogFilter>? filters, CancellationToken cancellationToken)
    {
        var chosen = await Show(mode, name, directory, filters, cancellationToken);
        return chosen.Count > 0 ? chosen[0] : null;
    }

    private Task<IReadOnlyList<string>> Show(GDisplay.FileDialogMode mode, string name, string? directory, IReadOnlyList<FileDialogFilter>? filters, CancellationToken cancellationToken)
    {
        if (!IsAvailable || !control.IsInsideTree()) return Task.FromResult<IReadOnlyList<string>>([]);
        var answer = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Godot calls back on its main thread, from the frame after the user has answered.
        var done = G.Callable.From((bool chosen, string[] paths, long filter) =>
        {
            answer.TrySetResult(chosen ? [.. paths.Select(GodotFileFilters.ToSystem)] : []);
        });
        string start = directory is not null && Directory.Exists(directory) ? directory : "";
        // Without a title Windows says what the dialog is for, in the user's language.
        var error = GDisplay.FileDialogShow("", start, name, showHidden: false, mode, GodotFileFilters.ToGodot(filters), done,
            control.GetWindow().GetWindowId());
        if (error != G.Error.Ok) answer.TrySetResult([]);
        return cancellationToken.CanBeCanceled ? answer.Task.WaitAsync(cancellationToken) : answer.Task;
    }
}
