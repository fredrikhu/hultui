using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Theme;
using HultUI;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace Aperture;

/// <summary>
/// Where downloads go (docs/design/OFFLINE-DOWNLOADS.md §3): on Android the device's own storage or a
/// memory card, on the desktop the default folder or one the user picks. New downloads go where
/// Settings → Downloads → Storage says; those already made stay where they are, and the catalogue
/// stays in the account's own folder. Also the sign-out question, which offers to delete the
/// account's downloads with it.
/// </summary>
public sealed partial class ApertureApp
{
    /// <summary>The desktop picks any folder; Android chooses among its volumes.</summary>
    private static bool CanChooseDownloadFolder => !OperatingSystem.IsAndroid();

    /// <summary>The folder dialog, for tests; null asks the window's own.</summary>
    internal Func<string?, Task<string?>>? PickFolder { get; set; }

    /// <summary>Points the queue's new downloads at the storage Settings names, when it is one this
    /// device has: a memory card that was taken out leaves them on the device's own.</summary>
    private void ApplyDownloadFolder()
    {
        if (_downloads is not { } queue || _downloadPlatform is not { } platform) return;
        queue.NewRoot = ChosenRoot(platform);
    }

    private string? ChosenRoot(IDownloadPlatform platform)
    {
        var chosen = _settings.Data.DownloadFolder;
        if (chosen is not { Length: > 0 } || SameFolder(chosen, platform.StorageRoot)) return null;
        if (platform.Storages.Any(s => SameFolder(s.Root, chosen))) return chosen;
        return CanChooseDownloadFolder ? chosen : null;
    }

    /// <summary>Where new downloads go, for "… free on …": "this device", or "the SD card" when
    /// Settings chose a memory card. A folder chosen on the desktop is still on this device.</summary>
    internal string NewDownloadsPlace()
    {
        if (_downloads?.NewRoot is { } root && _downloadPlatform is { } platform
            && platform.Storages.Skip(1).FirstOrDefault(s => SameFolder(s.Root, root)) is { Name.Length: > 0 } storage)
        {
            // "Other storage" reads lower-case mid-sentence; "SD card" keeps its capitals.
            var name = storage.Name;
            if (name.Length > 1 && char.IsUpper(name[0]) && char.IsLower(name[1]))
                name = char.ToLowerInvariant(name[0]) + name[1..];
            return "the " + name;
        }
        return "this device";
    }

    private static bool SameFolder(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Settings → Downloads → Storage: new downloads go under <paramref name="root"/>; null for
    /// the device's own. A folder Aperture cannot write to is refused, with why.</summary>
    internal void SetDownloadFolder(string? root)
    {
        if (_downloads is not { } queue || _downloadPlatform is not { } platform) return;
        if (root is { Length: > 0 } && SameFolder(root, platform.StorageRoot)) root = null;
        if (root is { Length: > 0 } folder)
        {
            try
            {
                Directory.CreateDirectory(queue.Catalog.FolderUnder(folder));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                           or NotSupportedException)
            {
                Flash($"Aperture cannot save downloads in {folder}", ToastSeverity.Error);
                return;
            }
        }
        _settings.Data.DownloadFolder = root;
        _settings.Save();
        ApplyDownloadFolder();
        RerenderView();
    }

    /// <summary>The desktop's Change…: the system's folder dialog, then the folder it gives.</summary>
    private void ChooseDownloadFolder()
    {
        if (_downloads is not { } queue) return;
        var start = queue.Catalog.FolderUnder(queue.NewRoot);
        Task<string?> picked;
        if (PickFolder is { } pick) picked = pick(start);
        else if (_window.FileDialogs.IsAvailable) picked = _window.FileDialogs.OpenFolderAsync(start);
        else return;
        _ = picked.ContinueWith(answer =>
        {
            if (answer.Status != TaskStatus.RanToCompletion || answer.Result is not { Length: > 0 } folder) return;
            _app.Post(() => SetDownloadFolder(folder));
        }, TaskScheduler.Default);
    }

    /// <summary>The storage rows of Settings → Downloads: where new downloads go and how much room is
    /// left there, with what changes it.</summary>
    private void AddStorageRows(BoxElement card)
    {
        if (_downloads is not { } queue || _downloadPlatform is not { } platform) return;
        var storages = platform.Storages;
        if (!CanChooseDownloadFolder && storages.Count > 1)
        {
            card.AddChild(SettingRow("Storage", StorageChip(queue, storages)));
        }
        else
        {
            card.AddChild(Row("Folder", queue.Catalog.FolderUnder(queue.NewRoot)));
            if (CanChooseDownloadFolder)
            {
                var buttons = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center);
                buttons.Flex.Wrap = FlexWrap.Wrap;
                buttons.AddChild(Ui.Button(ButtonVariant.Secondary, "Change…", ChooseDownloadFolder, "settings-download-folder"));
                if (queue.NewRoot is not null)
                    buttons.AddChild(Ui.Button(ButtonVariant.Ghost, "Use the default folder", () => SetDownloadFolder(null),
                        "settings-download-folder-default"));
                card.AddChild(buttons);
            }
        }
        if (StorageLine() is { } storage) card.AddChild(Row("Space", storage));
        if (queue.NewRoot is not null || queue.Catalog.Snapshot().Any(r => r.Root is not null))
            card.AddChild(Text.New("New downloads go here. Downloads already made stay where they are.")
                .FontSize(11.5f).TextColor(Halide.TextFaint));
    }

    /// <summary>Android with a memory card: "This device" or "SD card", each with its room.</summary>
    private Element StorageChip(DownloadQueue queue, IReadOnlyList<DownloadStorage> storages)
    {
        string Label(DownloadStorage s) =>
            _downloadPlatform!.FreeBytes(s.Root) is { } free ? $"{s.Name} · {Size(free)} free" : s.Name;
        var current = storages.FirstOrDefault(s => queue.NewRoot is { } root && SameFolder(s.Root, root)) ?? storages[0];
        var chip = Box.New()
            .Padding(new Thickness(5, Halide.S3, 5, Halide.S3))
            .CornerRadius(Halide.Radius1)
            .BorderColor(Halide.Border).BorderWidth(1f)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.ComboBox)
            .AccessibleName($"Storage: {Label(current)}")
            .AutomationId("settings-download-storage")
            .Pressable()
            .ContextMenu(() => (IReadOnlyList<ContextMenuItem>)
            [
                .. storages.Select((s, i) => new ContextMenuItem
                {
                    Label = Label(s),
                    IsChecked = ReferenceEquals(s, current),
                    Action = () => SetDownloadFolder(i == 0 ? null : s.Root),
                }),
            ])
            .Children(Ui.Line(Label(current), 11.5f, Halide.TextDim));
        chip.OnClick(e => _window.OpenContextMenu(e.CurrentTarget, e.Position));
        return chip.HoverBg(Halide.Raised);
    }

    // ── Signing out ──────────────────────────────────────────────────────

    /// <summary>
    /// Settings' Sign out (§3). With downloads on the device it asks first: they stay, hidden until the
    /// account signs in again, or go with the session. With none it signs out at once, as it always has.
    /// </summary>
    internal void AskSignOut()
    {
        var records = _downloads?.Catalog.Snapshot() ?? [];
        if (records.Count == 0 || _library is not { } library || _downloads is not { } queue)
        {
            SignOut(keepAccount: false);
            return;
        }
        long bytes = records.Sum(r => r.Bytes);
        var ids = records.Select(r => r.ItemId).ToList();
        var catalog = queue.Catalog;
        string what = records.Count == 1 ? $"1 download ({Size(bytes)}) stays" : $"{records.Count} downloads ({Size(bytes)}) stay";
        _ = Dialog.Show<int>(_window, close => SignOutPanel(close, library.Server.Name, what))
            .ContinueWith(answer =>
            {
                if (answer.Status != TaskStatus.RanToCompletion || answer.Result == 0) return;
                bool delete = answer.Result == 2;
                _app.Post(() =>
                {
                    if (!ReferenceEquals(_library, library)) return;
                    if (delete)
                        foreach (var id in ids)
                        {
                            queue.Remove(id);
                            _offlineProgress?.Forget(id);
                        }
                    SignOut(keepAccount: false);
                    // One that was running is let go of by the worker as it stops; any it left, now.
                    if (delete) foreach (var id in ids) catalog.Remove(id);
                });
            }, TaskScheduler.Default);
    }

    private static Element SignOutPanel(IDialogController<int> close, string server, string what)
    {
        var panel = Flex.Column(gap: Halide.S4)
            .Padding(new Thickness(Halide.S5))
            .CornerRadius(Halide.Radius3)
            .Background(Halide.Float)
            .BorderColor(Halide.BorderStrong).BorderWidth(1f)
            .Width(Dimension.Percent(92)).MaxWidth(Dimension.Px(460))
            .AccessibleRole(AccessibilityRole.Dialog)
            .AccessibleName($"Sign out of {server}?")
            .AutomationId("signout-question");
        panel.AddChild(Text.New($"Sign out of {server}?").FontSize(16f).FontWeight(FontWeight.SemiBold)
            .TextColor(Halide.Text).AccessibleRole(AccessibilityRole.Heading));
        panel.AddChild(Text.New($"{what} on this device, hidden until you sign in again.")
            .FontSize(13f).TextColor(Halide.TextDim));
        var actions = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center).JustifyContent(JustifyContent.FlexEnd);
        actions.Flex.Wrap = FlexWrap.Wrap;
        actions.AddChild(Ui.Button(ButtonVariant.Secondary, "Cancel", () => close.Close(0), "signout-cancel"));
        actions.AddChild(Ui.Button(ButtonVariant.Danger, "Sign out and delete them", () => close.Close(2), "signout-delete"));
        actions.AddChild(Ui.Button(ButtonVariant.Primary, "Sign out", () => close.Close(1), "signout-keep", Icons.SignOut));
        panel.AddChild(actions);
        return panel;
    }
}
