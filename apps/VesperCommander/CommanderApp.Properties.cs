using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using VesperCommander.Theme;

namespace VesperCommander;

/// <summary>
/// Properties (Alt+Enter) on Linux, where there is no shell sheet to hand off to: the
/// permissions, owner and group of the marked files or the one under the cursor, to read and
/// to change.
///
/// <para>Every bit is a three-way box: on for all the files, off for all, or mixed. Only the
/// boxes the user changes are applied, so marking three files with different modes and taking
/// away "others: write" takes away just that and leaves each the rest of its own mode. The
/// octal field speaks for every bit at once: typing a mode sets all twelve.</para>
/// </summary>
public partial class CommanderApp
{
    private bool _propsOpen;
    private char _propsSide;
    private List<FileEntry> _propsItems = [];
    /// <summary>What each item is now, read off the UI thread when the dialog opens. Null while
    /// it is being read.</summary>
    private List<UnixFileInfo>? _propsInfo;
    private int _propsRead;                       // drops a read the dialog was closed on
    private UnixFileMode _propsAll, _propsAny;    // bits every item has · bits some item has
    private UnixFileMode _propsSet, _propsClear;  // what the user turned on and off
    private string _propsOctal = "";
    private string _propsOwner = "", _propsGroup = "";
    private string _propsOwnerWas = "", _propsGroupWas = "";
    private bool _propsRecursive;
    private string? _propsError;
    private IReadOnlyList<string> _propsOwnGroups = [];
    private readonly Ref<TextInputElement> _propsOctalRef = new();
    private bool _pendingPropsFocus;

    /// <summary>Bumped when Vesper changes a file's permissions, which moves neither its
    /// modified time nor its size: part of the preview's key for the mode and owner, so they
    /// are read again.</summary>
    private int _unixInfoGen;

    private const UnixFileMode AllBits = (UnixFileMode)0xFFF;

    private enum Tri { Off, On, Mixed }

    private void OpenUnixProperties(char side)
    {
        if (AnyOverlayOpen) return;
        var items = OperationTargets(side).ToList();
        if (items.Count == 0) return;   // an empty folder, or the cursor on ".."
        if (items.Any(e => ArchivePath.InArchive(e.FullPath)))
        {
            Notice("No properties for archive members");
            return;
        }

        _propsSide = side;
        _propsItems = items;
        _propsInfo = null;
        _propsSet = _propsClear = 0;
        _propsAll = _propsAny = 0;
        _propsOctal = _propsOwner = _propsGroup = _propsOwnerWas = _propsGroupWas = "";
        _propsRecursive = false;
        _propsError = null;
        _propsOpen = true;
        MarkDirty();

        // A stat can hang on a dead mount and a name lookup can wait on a directory server, so
        // the dialog opens at once and fills in when they answer.
        int read = ++_propsRead;
        var paths = items.Select(e => e.FullPath).ToList();
        System.Threading.Tasks.Task.Run(() =>
        {
            var infos = paths.Select(UnixPermissions.Read).OfType<UnixFileInfo>().ToList();
            var groups = UnixPermissions.OwnGroups();
            _app.Post(() => PropertiesRead(read, infos, groups));
        });
    }

    private void PropertiesRead(int read, List<UnixFileInfo> infos, IReadOnlyList<string> groups)
    {
        if (!_propsOpen || read != _propsRead) return;
        _propsInfo = infos;
        _propsOwnGroups = groups;
        // A link's own bits are always rwxrwxrwx and can't be changed, so they say nothing
        // about the boxes: only the other items count. A selection of nothing but links
        // shows their bits.
        var modal = infos.Where(i => i.Type != 'l').ToList();
        if (modal.Count == 0) modal = infos;
        _propsAll = modal.Aggregate(AllBits, (m, i) => m & i.Mode);
        _propsAny = modal.Aggregate((UnixFileMode)0, (m, i) => m | i.Mode);
        _propsOctal = OctalNow();
        _propsOwnerWas = _propsOwner = Common(infos.Select(i => i.Owner));
        _propsGroupWas = _propsGroup = Common(infos.Select(i => i.Group));
        _pendingPropsFocus = true;
        MarkDirty();

        static string Common(IEnumerable<string> names) =>
            names.Distinct().Take(2).ToList() is [var one] ? one : "";
    }

    private void CloseProperties()
    {
        _propsOpen = false;
        _propsRead++;
        PaneRef(_propsSide).Current?.Focus();
        MarkDirty();
    }

    private Tri BitState(UnixFileMode bit) =>
        (_propsSet & bit) != 0 ? Tri.On
        : (_propsClear & bit) != 0 ? Tri.Off
        : (_propsAll & bit) != 0 ? Tri.On
        : (_propsAny & bit) == 0 ? Tri.Off
        : Tri.Mixed;

    /// <summary>On goes off; off and mixed go on.</summary>
    private void ToggleBit(UnixFileMode bit)
    {
        if (BitState(bit) == Tri.On) { _propsSet &= ~bit; _propsClear |= bit; }
        else { _propsClear &= ~bit; _propsSet |= bit; }
        _propsOctal = OctalNow();
        _propsError = null;
        MarkDirty();
    }

    /// <summary>The mode the boxes show, when none of them is mixed.</summary>
    private UnixFileMode? ModeNow()
    {
        var mixed = (_propsAny & ~_propsAll) & ~(_propsSet | _propsClear);
        return mixed != 0 ? null : (_propsAll & ~_propsClear) | _propsSet;
    }

    private string OctalNow() => ModeNow() is { } m ? UnixPermissions.Octal(m) : "";

    /// <summary>The octal field as it is typed: a whole mode (three digits, or four with the
    /// special bits) sets every box; anything short of one waits for more.</summary>
    private void OctalTyped(string text)
    {
        _propsOctal = text;
        _propsError = null;
        if (TryOctal(text, out var mode))
        {
            _propsSet = mode;
            _propsClear = AllBits & ~mode;
        }
        MarkDirty();
    }

    internal static bool TryOctal(string text, out UnixFileMode mode)
    {
        mode = 0;
        text = text.Trim();
        if (text.Length is < 3 or > 4) return false;
        int bits = 0;
        foreach (char c in text)
        {
            if (c is < '0' or > '7') return false;
            bits = bits * 8 + (c - '0');
        }
        mode = (UnixFileMode)bits;
        return true;
    }

    private bool PropsHasFolder => _propsInfo?.Any(i => i.Type == 'd') == true;

    private void HandlePropertiesKey(KeyDownEvent e)
    {
        switch (e.Key)
        {
            case KeyCode.Escape: CloseProperties(); e.StopPropagation = true; break;
            case KeyCode.Enter: CommitProperties(); e.StopPropagation = true; break;
        }
    }

    private void CommitProperties()
    {
        if (_propsInfo is not { Count: > 0 }) { CloseProperties(); return; }
        if (_propsOctal.Trim().Length > 0 && !TryOctal(_propsOctal, out _))
        {
            _propsError = "A mode is 3 or 4 digits from 0 to 7, like 644 or 2775";
            MarkDirty();
            return;
        }
        uint? uid = null, gid = null;
        string owner = _propsOwner.Trim(), group = _propsGroup.Trim();
        if (owner.Length > 0 && owner != _propsOwnerWas)
        {
            uid = UnixPermissions.UserId(owner);
            if (uid is null) { _propsError = $"There is no user called \"{owner}\""; MarkDirty(); return; }
        }
        if (group.Length > 0 && group != _propsGroupWas)
        {
            gid = UnixPermissions.GroupId(group);
            if (gid is null) { _propsError = $"There is no group called \"{group}\""; MarkDirty(); return; }
        }

        var change = new PermissionChange(_propsSet, _propsClear, uid, gid, _propsRecursive && PropsHasFolder);
        var paths = _propsItems.Select(e => e.FullPath).ToList();
        CloseProperties();
        if (change.IsEmpty) return;

        _notice = "Changing permissions…";
        MarkDirty();
        System.Threading.Tasks.Task.Run(() =>
        {
            var outcome = UnixPermissions.Apply(paths, change);
            _app.Post(() => PermissionsApplied(paths, change, outcome));
        });
    }

    private void PermissionsApplied(List<string> paths, PermissionChange change, PermissionOutcome outcome)
    {
        _unixInfoGen++;
        _genL++; _genR++;   // a read-only flag in a listing may have moved with the write bits
        string changed = outcome.Changed == 1 ? "1 item" : $"{outcome.Changed} items";
        if (outcome.Failures.Count == 0)
            _notice = outcome.Changed == 0 ? "Nothing needed changing" : $"Changed {changed}";
        else if (!(outcome.AnyDenied && OfferElevation(Elevation.PermissionJob(paths, change),
                     "Changing permissions", onDone: () => _unixInfoGen++)))
        {
            var (path, error, _) = outcome.Failures[0];
            _notice = $"Changed {changed}, {outcome.Failures.Count} failed — "
                + $"{System.IO.Path.GetFileName(path)}: {error}";
        }
        MarkDirty();
    }

    // ── The card ─────────────────────────────────────────────────────────
    private Element BuildProperties()
    {
        int n = _propsItems.Count;
        string subtitle = n == 1 ? _propsItems[0].FullPath : $"{n} items · {Dir(_propsSide)}";
        var card = Card(500, "Properties", subtitle, Glyphs.Lock);

        if (_propsInfo is not { } infos)
        {
            var wait = Flex.Row(gap: 8).AlignItems(AlignItems.Center).Padding(new Thickness(18, 16, 18, 16));
            wait.AddChild(Spinner.New(12f));
            wait.AddChild(Ui.Mono("Reading…", 11f, Nocturne.On(0.45)));
            card.AddChild(wait);
            card.AddChild(PropertiesFooter(canApply: false));
            return Backdrop(card, "Properties", topAligned: true, topPad: 70f);
        }
        if (infos.Count == 0)
        {
            card.AddChild(PackProblem(n == 1 ? "Couldn't read it — is it still there?" : "Couldn't read any of them"));
            card.AddChild(PropertiesFooter(canApply: false));
            return Backdrop(card, "Properties", topAligned: true, topPad: 70f);
        }

        if (n == 1 && infos[0].LinkTarget is { } target)
        {
            var link = PackSection("LINK TO");
            link.AddChild(Ui.Mono(target, 11f, Nocturne.On(0.75)).FlexShrink(1)
                .MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
            card.AddChild(link);
        }
        if (infos.Count < n)
            card.AddChild(PackHint($"{n - infos.Count} of the {n} couldn't be read and are left out"));

        card.AddChild(PermissionGrid(infos));

        // Octal, with the ten letters it spells beside it.
        var octal = PackSection("MODE");
        var field = PropsField(_propsOctal).Width(70);
        field.PlaceholderText("mixed");
        field.AccessibleName = "Mode in octal";
        field.OnTextChanged(OctalTyped);
        field.WithRef(_propsOctalRef);
        octal.AddChild(field);
        char type = infos.Select(i => i.Type).Distinct().Count() == 1 ? infos[0].Type : '?';
        octal.AddChild(Ui.Mono(ModeNow() is { } m ? UnixPermissions.Symbolic(type, m) : "some boxes are mixed",
            11f, Nocturne.On(0.55)));
        card.AddChild(octal);

        // Owner and group.
        var owner = PackSection("OWNER");
        var ownerField = PropsField(_propsOwner).FlexGrow(1);
        ownerField.PlaceholderText("several — leave empty to keep each");
        ownerField.AccessibleName = "Owner";
        ownerField.OnTextChanged(v => { _propsOwner = v; _propsError = null; });
        owner.AddChild(ownerField);
        card.AddChild(owner);

        var group = PackSection("GROUP");
        var groupCol = Flex.Column(gap: 5).FlexGrow(1);
        var groupField = PropsField(_propsGroup);
        groupField.PlaceholderText("several — leave empty to keep each");
        groupField.AccessibleName = "Group";
        groupField.OnTextChanged(v => { _propsGroup = v; _propsError = null; });
        groupCol.AddChild(groupField);
        if (_propsOwnGroups.Count > 1)
        {
            // The groups a file you own can be given without root: a click fills the field.
            var chips = Flex.Row(gap: 6).FlexWrap(FlexWrap.Wrap).AlignItems(AlignItems.Center);
            chips.AddChild(Ui.Mono("yours:", 10f, Nocturne.On(0.40)));
            foreach (var g in _propsOwnGroups.Take(8))
            {
                var chip = Box.New().Cursor(CursorType.Pointer).Padding(new Thickness(1, 6, 1, 6))
                    .CornerRadius(4f).BorderColor(Nocturne.Divider).BorderWidth(1f)
                    .Children(Ui.Mono(g, 10f, g == _propsGroup.Trim() ? Nocturne.Accent200 : Nocturne.On(0.65)));
                chip.OnClick(_ => { _propsGroup = g; _propsError = null; MarkDirty(); });
                chips.AddChild(chip.HoverBg(Nocturne.Neutral900, Color.Transparent));
            }
            groupCol.AddChild(chips);
        }
        group.AddChild(groupCol);
        card.AddChild(group);

        if (PropsHasFolder)
        {
            var inside = Flex.Column(gap: 4).Padding(new Thickness(8, 14, 8, 14))
                .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));
            inside.AddChild(FindCheck(n == 1 ? "Change everything inside the folder too" : "Change everything inside the folders too",
                _propsRecursive, () => { _propsRecursive = !_propsRecursive; MarkDirty(); }));
            if (_propsRecursive)
                inside.AddChild(Ui.Mono("Only the boxes you changed are applied inside. Execute is added only to "
                    + "folders and to files that someone can already run.", 10f, Nocturne.On(0.42)));
            card.AddChild(inside);
        }

        if (_propsError != null) card.AddChild(PackProblem(_propsError));
        card.AddChild(PropertiesFooter(canApply: true));
        return Backdrop(card, "Properties", topAligned: true, topPad: 70f);
    }

    /// <summary>A bordered one-line field in the monospace face. Not <see cref="Ui.Field"/>:
    /// that one grows, which inside a column stretched the field down the window.</summary>
    private static TextInputElement PropsField(string value) =>
        TextInput.New(value)
            .Style(Ui.Bordered(Nocturne.Neutral700, radius: Nocturne.RadiusSm, sidePadding: 6f))
            .FontFamily(Fonts.Mono).Height(Ui.FieldHeight);

    /// <summary>Read · Write · Execute for the owner, the group and everyone else, then the
    /// three special bits. "Execute" is "Enter" when every item is a folder, since that is
    /// what it lets you do there.</summary>
    private Element PermissionGrid(List<UnixFileInfo> infos)
    {
        bool folders = infos.All(i => i.Type == 'd');
        var wrap = Flex.Column(gap: 12).Padding(new Thickness(10, 14, 10, 14))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));
        var grid = Grid.Of("auto 1fr 1fr 1fr", "auto auto auto auto", gap: 6).ColumnGap(12);
        wrap.AddChild(grid);
        string[] heads = ["Read", "Write", folders ? "Enter" : "Execute"];
        for (int c = 0; c < 3; c++)
            grid.AddChild(Ui.Mono(heads[c].ToUpperInvariant(), 9.5f, Nocturne.On(0.40))
                .GridCell(0, c + 1).JustifySelf(JustifySelf.Center));

        string ownerName = _propsOwnerWas.Length > 0 ? _propsOwnerWas : "several";
        string groupName = _propsGroupWas.Length > 0 ? _propsGroupWas : "several";
        (string Who, string? Name, UnixFileMode R, UnixFileMode W, UnixFileMode X)[] rows =
        [
            ("Owner", ownerName, UnixFileMode.UserRead, UnixFileMode.UserWrite, UnixFileMode.UserExecute),
            ("Group", groupName, UnixFileMode.GroupRead, UnixFileMode.GroupWrite, UnixFileMode.GroupExecute),
            ("Others", null, UnixFileMode.OtherRead, UnixFileMode.OtherWrite, UnixFileMode.OtherExecute),
        ];
        for (int r = 0; r < rows.Length; r++)
        {
            var (who, name, read, write, exec) = rows[r];
            var label = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
            label.AddChild(Text.New(who).FontSize(12f).TextColor(Nocturne.Neutral300));
            if (name != null) label.AddChild(Ui.Mono(name, 10.5f, Nocturne.On(0.45)).MaxLines(1));
            grid.AddChild(label.GridCell(r + 1, 0));
            UnixFileMode[] bits = [read, write, exec];
            for (int c = 0; c < 3; c++)
                grid.AddChild(TriCheck($"{who} {heads[c].ToLowerInvariant()}", bits[c])
                    .GridCell(r + 1, c + 1).JustifySelf(JustifySelf.Center));
        }

        var special = Flex.Row(gap: 16).AlignItems(AlignItems.Center);
        special.AddChild(TriCheckLabelled("Set user ID", UnixFileMode.SetUser));
        special.AddChild(TriCheckLabelled("Set group ID", UnixFileMode.SetGroup));
        special.AddChild(TriCheckLabelled("Sticky", UnixFileMode.StickyBit));
        wrap.AddChild(special);
        return wrap;
    }

    private Element TriCheckLabelled(string label, UnixFileMode bit)
    {
        var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center).Cursor(CursorType.Pointer);
        row.AddChild(TriCheck(label, bit, clickable: false));
        row.AddChild(Text.New(label).FontSize(11.5f).TextColor(Nocturne.Neutral300));
        row.OnClick(_ => ToggleBit(bit));
        return row;
    }

    /// <summary>A check box with a third state, a dash, for a bit some of the files have.</summary>
    private BoxElement TriCheck(string name, UnixFileMode bit, bool clickable = true)
    {
        var state = BitState(bit);
        bool lit = state != Tri.Off;
        var box = Box.New().Width(16).Height(16).CornerRadius(3f).Cursor(CursorType.Pointer)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .BorderColor(lit ? Nocturne.Accent : Nocturne.Neutral600).BorderWidth(1.5f)
            .Background(state == Tri.On ? Nocturne.Accent : Color.Transparent);
        if (state == Tri.On) box.AddChild(Ui.Icon(Glyphs.Check, 10f, Nocturne.Accent100));
        else if (state == Tri.Mixed) box.AddChild(Ui.Icon(Glyphs.Minus, 10f, Nocturne.Accent));
        box.Role = AccessibilityRole.Checkbox;
        box.AccessibleName = state == Tri.Mixed ? name + " (some)" : name;
        box.AccessibleToggled = state == Tri.On;
        if (clickable) box.OnClick(_ => ToggleBit(bit));
        return box;
    }

    private Element PropertiesFooter(bool canApply)
    {
        var footer = DialogFooter();
        footer.AddChild(Ui.Kbd("↵"));
        footer.AddChild(Ui.Mono("apply · Esc cancel", 10.5f, Nocturne.On(0.45)));
        footer.AddChild(Box.New().FlexGrow(1));
        footer.AddChild(SecondaryButton("Cancel", CloseProperties));
        footer.AddChild(canApply
            ? PrimaryButton("Apply", CommitProperties)
            : Ui.PrimaryButton("Apply", null, () => { }, enabled: false));
        return footer;
    }
}
