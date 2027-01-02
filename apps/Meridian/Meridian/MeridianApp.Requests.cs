using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Meridian.Core;
using Meridian.Theme;

namespace Meridian;

public partial class MeridianApp
{
    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    private readonly HultUI.Core.Reactivity.Ref<TextInputElement> _urlRef = new();
    private bool _pendingUrlFocus;

    // ── The collection shell: tree · editor ──────────────────────────────

    /// <summary>
    /// The Requests view once a collection is open. A ScrollView rather than a
    /// VirtualList for the tree on purpose: a collection is tens of requests,
    /// not thousands, and the rows are heterogeneous (folder headers between
    /// request rows).
    /// </summary>
    private Element BuildCollectionShell()
    {
        var row = Flex.Row(gap: 0).FlexGrow(1).AlignItems(AlignItems.Stretch);
        // The tree and the response pane are parts of their own (see Part), keyed by their hosts.
        row.AddChild(TreePart.Mount().FlexShrink(0));

        var editor = BuildEditorColumn(); editor.Key = "editor";
        if (ActiveTab is null)
        {
            row.AddChild(editor);
            return row;
        }

        // The response pane: right of the editor by default, under it when
        // flipped or forced by the breakpoint. One part per place, so the two
        // shapes never patch into each other (ResponsePart).
        //
        // The editor's container is one element in both, keyed the same, its direction the
        // pane's place, so the editor stays the element it was when the pane moves. Keyed per
        // place (main-right, main-bottom), a crossing of the breakpoint or a flip made the
        // container again, and the editor in it: the field being typed in (the body, the URL, a
        // header value) left the window with the keyboard, and the next key landed nowhere (plan
        // 17 round 22). The pane's own controls are handed the keyboard back in its new place
        // (NoteResponseFocusMoving).
        NoteResponseFocusMoving(ResponseAtBottom);
        var response = ResponsePart(ResponseAtBottom).Mount();
        _responsePlaced = true;
        BoxElement main;
        if (ResponseAtBottom)
        {
            // The editor starts from its floor and takes whatever the pane's 380 leaves; when
            // the column is too short for both, the pane shrinks instead (to its own floor),
            // since the editor's floor holds it. See EditorMinHeight. The host takes the pane's
            // height and floor from the pane (BuildResponsePanel).
            editor.FlexBasis(Dimension.Px(EditorMinHeight)).MinHeight(EditorMinHeight);
            main = Flex.Column(gap: 0).FlexGrow(1);
        }
        else
        {
            response.FlexShrink(0);
            main = Flex.Row(gap: 0).FlexGrow(1).AlignItems(AlignItems.Stretch);
        }
        main.Children(editor, response);
        main.Key = "main";
        row.AddChild(main);
        return row;
    }

    // ── Tree ─────────────────────────────────────────────────────────────

    // A row comes back from the build before when nothing it shows or does moved (KeptElements;
    // REACTIVITY.md, "Hand back the elements a key does not change"). The tree builds with every
    // MarkDirty — opening a request, a send's start and its end, a save, each toast — and made each
    // row again with its ⋯ and its menu: at 200 requests 1,389 KB of a 1,588 KB build, 133 KB a
    // build with the rows kept (REACTIVITY.md has the numbers). A row is keyed
    // by its path, and its state is all it shows; its handlers capture the path alone, and its menu
    // reads the tabs and the tree as they are when it opens. The scale is there for the icons cut at
    // it, and a workspace opened lets them all go (a folder row names its path in the collection).
    private readonly record struct RequestRowState(string? Method, string DisplayName, bool Active, bool Dirty,
        string? Produces, int UsesCount, int Depth, float Scale);
    private readonly record struct FolderRowState(string Name, int Depth, float Scale);
    private readonly KeptElements<RequestRowState> _requestRows = new();
    private readonly KeptElements<FolderRowState> _folderRows = new();
    private int _treeBuilds;

    /// <summary>Request rows the tree has made so far, for tests: a build that changes no row makes none.</summary>
    internal int RequestRowsMade { get; private set; }

    /// <summary>At the start of every build of the tree part, one that shows no tree too, so that
    /// rows a build left out are never handed back (<see cref="KeptElements{TState}.Begin"/>).</summary>
    private void BeginTreeRows()
    {
        _treeBuilds++;
        _requestRows.Begin(_treeBuilds);
        _folderRows.Begin(_treeBuilds);
    }

    /// <summary>Lets every kept row go, so the next build makes them all: for a workspace opened,
    /// and for tests, whose oracle is a build that keeps nothing.</summary>
    internal void ForgetTreeRows()
    {
        _requestRows.Clear();
        _folderRows.Clear();
    }

    private Element BuildTree()
    {
        var ws = _workspace!;
        var panel = Flex.Column(gap: 0).FlexShrink(0)
            .Width(Azimuth.TreeWidth)
            .BorderColor(Azimuth.Border).BorderWidth(new Thickness(0, 0, 0, 1));

        // The collection's own ＋ request and ＋ folder, for its root; each folder has a pair too.
        panel.AddChild(Flex.Row(gap: 2).Height(36).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S2, 0, Azimuth.S3))
            .Children(
                Text.New("Collections").FontSize(13f).FontWeight(FontWeight.Medium).TextColor(Azimuth.TextDim)
                    .MaxLines(1).FlexGrow(1),
                TreeAction(Icons.NewRequest, "New request", "tree-new-request", () => OpenNewRequestDialog(ws.Root)),
                TreeAction(Icons.NewFolder, "New folder", "tree-new-folder", () => OpenNewFolderDialog(ws.Root)),
                RowActionsButton("actions for the collection", "collection-actions", CollectionActions,
                    tooltip: "headers and auth for every request")));

        var scroll = ScrollView.New();
        var list = Flex.Column(gap: 0);
        if (_tree is { } tree)
        {
            // Every child of the list is keyed, the rows by their paths (KeptElements keys them).
            if (tree.Root.Folders.Count == 0 && tree.Root.Requests.Count == 0)
            {
                var none = Flex.Column(gap: Azimuth.S1)
                    .Padding(new Thickness(Azimuth.S3))
                    .AlignItems(AlignItems.FlexStart)
                    .Children(
                        Text.New("no requests yet").FontSize(12f).TextColor(Azimuth.TextMuted),
                        Text.New("A request is a .req file in this folder.").FontSize(11f).TextColor(Azimuth.TextFaint),
                        Box.New().Height(Azimuth.S1),
                        Ui.Button(ButtonVariant.Secondary, "New request…", () => OpenNewRequestDialog(ws.Root),
                            "tree-first-request", style: Ui.Small));
                none.Key = "no-requests";
                list.AddChild(none);
            }
            AddFolderRows(list, tree.Root, depth: 0, isRoot: true);
        }
        scroll.AddChild(list);
        var scrollBox = Box.New().FlexGrow(1);
        scrollBox.AddChild(scroll);
        panel.AddChild(scrollBox);

        // The workspace path pinned at the bottom — the file-backed honesty line.
        panel.AddChild(Flex.Row(gap: 0).Height(28).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3))
            .BorderColor(Azimuth.Border).BorderWidth(new Thickness(0, 0, 1, 0))
            .Children(Ui.Mono(ws.Root, 10.5f, Azimuth.TextFaint).TextOverflow(TextOverflow.Ellipsis).MaxLines(1)));

        return panel;
    }

    private void AddFolderRows(BoxElement list, CollectionFolder folder, int depth, bool isRoot)
    {
        int childDepth = isRoot ? 0 : depth + 1;
        if (!isRoot)
        {
            var state = new FolderRowState(folder.Name, depth, Ui.DisplayScale);
            list.AddChild(_folderRows.TryKeep(folder.Path, state, out var kept)
                ? kept
                : _folderRows.Made(folder.Path, state, FolderRow(folder.Path, state)));
            // A folder made in the app shows before its first request (its _folder.req keeps it).
            if (folder.Folders.Count == 0 && folder.Requests.Count == 0)
            {
                var empty = Flex.Row(gap: 0).Height(Azimuth.RowList).FlexShrink(0)
                    .AlignItems(AlignItems.Center)
                    .Padding(new Thickness(0, Azimuth.S2, 0, Azimuth.S3 + childDepth * Azimuth.S3))
                    .Children(Text.New("empty").FontSize(11f).TextColor(Azimuth.TextFaint)
                        .AutomationId("tree-empty-" + Relative(folder.Path)));
                empty.Key = "empty " + folder.Path;
                list.AddChild(empty);
            }
        }
        foreach (var sub in folder.Folders)
            AddFolderRows(list, sub, childDepth, isRoot: false);
        foreach (var request in folder.Requests)
            list.AddChild(RequestRow(request, childDepth));
    }

    /// <summary>Folders in mono — they are real directories. ＋ request and ＋ folder make them in
    /// this folder; rename and delete are the ⋯ at the row's end, or a right-click on the row.</summary>
    private Element FolderRow(string path, FolderRowState state)
    {
        string relative = Relative(path);
        string id = relative.Replace('/', '-');
        var row = Flex.Row(gap: 2).Height(Azimuth.RowList).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S2, 0, Azimuth.S3 + state.Depth * Azimuth.S3))
            .AccessibleRole(AccessibilityRole.Group).AccessibleName($"folder {state.Name}")
            .AutomationId("folder-" + id)
            .Children(
                Ui.Mono(state.Name + "/", 12f, Azimuth.TextMuted).MaxLines(1).TextOverflow(TextOverflow.Ellipsis),
                Box.New().FlexGrow(1),
                TreeAction(Icons.NewRequest, $"New request in {relative}", "tree-new-request-" + relative,
                    () => OpenNewRequestDialog(path)),
                TreeAction(Icons.NewFolder, $"New folder in {relative}", "tree-new-folder-" + relative,
                    () => OpenNewFolderDialog(path)),
                RowActionsButton($"actions for folder {state.Name}", "folder-actions-" + id, () => FolderActions(path),
                    tooltip: "headers and auth · rename · delete"));
        RowContextMenu(row, () => FolderActions(path));
        return row;
    }

    private Element RequestRow(RequestRef request, int depth)
    {
        bool active = ActiveTab is { } activeTab && SamePath(activeTab.Path, request.Path);
        bool dirty = false;
        foreach (var tab in _tabs)
            if (SamePath(tab.Path, request.Path)) { dirty = tab.Dirty; break; }
        var state = new RequestRowState(request.Method, request.DisplayName, active, dirty,
            request.Produces.Count > 0 ? request.Produces[0] : null, request.UsesCount, depth, Ui.DisplayScale);
        if (_requestRows.TryKeep(request.Path, state, out var kept)) return kept;
        RequestRowsMade++;
        return _requestRows.Made(request.Path, state, RequestRow(request.Path, state));
    }

    private Element RequestRow(string path, RequestRowState state)
    {
        var row = Flex.Row(gap: Azimuth.S2).Height(Azimuth.RowList).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S2, 0, Azimuth.S3 + state.Depth * Azimuth.S3))
            .CornerRadius(Azimuth.Radius1)
            .BorderColor(state.Active ? Azimuth.Accent : Color.Transparent)
            .BorderWidth(new Thickness(2, 0, 0, 0))
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.Button)
            .AccessibleName($"{state.Method ?? "?"} {state.DisplayName}")
            .AutomationId("req-" + System.IO.Path.GetFileNameWithoutExtension(path));
        if (state.Active) row.Background(Azimuth.Raised);

        row.AddChild(MethodChip(state.Method, treeScale: true));
        row.AddChild(Text.New(state.DisplayName).FontSize(12f)
            .TextColor(state.Active ? Azimuth.Text : Azimuth.TextDim)
            .TextOverflow(TextOverflow.Ellipsis).MaxLines(1).FlexGrow(1));
        // The cheap chain badges: what this request feeds forward, and how
        // many variables it consumes. The Chain tab has the full story.
        if (state.Produces is { } produces)
            row.AddChild(Ui.Mono("→" + produces, 8f, Azimuth.Accent300).FlexShrink(0));
        if (state.UsesCount > 0)
            row.AddChild(Ui.Mono("⛓" + state.UsesCount, 8f, Azimuth.TextFaint).FlexShrink(0));
        if (state.Dirty)
            row.AddChild(Dot(Azimuth.Accent));
        row.AddChild(RowActionsButton($"actions for {state.DisplayName}",
            "req-actions-" + System.IO.Path.GetFileNameWithoutExtension(path), () => RequestActions(path)));

        row.OnClick(_ => OpenRequest(path));
        RowContextMenu(row, () => RequestActions(path));
        if (!state.Active) row.HoverBg(Azimuth.Raised, Color.Transparent);
        return row;
    }

    /// <summary>The method chip: mono caps on a 16% tint of the method colour,
    /// text always present. 8px at tree scale, 10 elsewhere; DELETE abbreviates
    /// to DEL at tree scale (the sheet's rule). Below 1, <paramref name="opacity"/> fades the
    /// chip's colours, tint and label both, so a faded row draws it without a layer.</summary>
    internal static Element MethodChip(string? method, bool treeScale = false, float opacity = 1f)
    {
        string label = method ?? "?";
        if (treeScale && label == "DELETE") label = "DEL";
        var color = method != null ? Azimuth.MethodColor(method) : Azimuth.TextMuted;
        var tint = Azimuth.Tint(color);
        if (opacity < 1f)
        {
            tint = Azimuth.Fade(tint, opacity);
            color = Azimuth.Fade(color, opacity);
        }
        return Box.New()
            .Padding(new Thickness(2, 5, 2, 5))
            .CornerRadius(Azimuth.Radius1)
            .Background(tint)
            .FlexShrink(0)
            .Children(Ui.ChipLabel(label, treeScale ? 8f : 10f, color).FontWeight(FontWeight.SemiBold));
    }

    private static Element Dot(Color color)
    {
        var dot = Box.New().Width(5).Height(5).CornerRadius(2.5f).FlexShrink(0);
        dot.Background(color);
        return dot;
    }

    // ── Editor column: tabs · url bar · sub-editors · footer ─────────────

    private Element BuildEditorColumn()
    {
        var col = Flex.Column(gap: 0).FlexGrow(1);
        if (_tabs.Count == 0)
        {
            col.AddChild(Flex.Column(gap: Azimuth.S2).FlexGrow(1)
                .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
                .Children(
                    Text.New("no request open").FontSize(13f).TextColor(Azimuth.TextMuted),
                    Text.New("Pick one from the tree.").FontSize(11.5f).TextColor(Azimuth.TextFaint)));
            return col;
        }

        var tabsBar = BuildTabsBar(); tabsBar.Key = "tabs";
        col.AddChild(tabsBar);

        var tab = ActiveTab!;
        if (tab.ExternalChanged)
        {
            var bar = BuildExternalChangeBar(tab); bar.Key = "external-change";
            col.AddChild(bar);
        }

        var urlBar = tab.IsFolder ? BuildFolderBar(tab) : BuildUrlBar(tab);
        urlBar.Key = tab.IsFolder ? "folderbar" : "urlbar";
        col.AddChild(urlBar);
        if (tab.IsFolder && tab.SubTab is not (EditorTab.Headers or EditorTab.Auth)) tab.SubTab = EditorTab.Headers;

        var subTabs = BuildSubTabs(tab); subTabs.Key = "subtabs";
        col.AddChild(subTabs);

        Element body = tab.SubTab switch
        {
            EditorTab.Params => BuildParamsEditor(tab),
            EditorTab.Body => BuildBodyEditor(tab),
            EditorTab.Auth => BuildAuthEditor(tab),
            EditorTab.Assertions => BuildAssertionsEditor(tab),
            EditorTab.Chain => BuildChainEditor(tab),
            _ => BuildHeadersEditor(tab),
        };
        body.Key = "subeditor-" + tab.SubTab;
        var bodyBox = Box.New().FlexGrow(1).FlexBasis(Dimension.Px(0));
        bodyBox.AddChild(body);
        col.AddChild(bodyBox);

        var footer = BuildEditorFooter(tab); footer.Key = "footer";
        col.AddChild(footer);
        return col;
    }

    // Open-request tabs share the strip. A tab is as wide as its title, up to
    // TabTitleMaxWidth; when the strip is short every tab narrows, its title truncating
    // with an ellipsis (the whole title is the tooltip), down to TabMinWidth: the method
    // chip, and the close button on the open one. Tabs that still do not fit are cut off
    // at the strip's end, as Vesper's are; the tree opens any of them. The strip clips
    // rather than holding the editor open: a title used to wrap instead, up to eleven lines
    // deep, over the URL bar — and its words kept the editor wide enough to push the
    // response pane off the window.
    private const float TabTitleMaxWidth = 220f;
    private const float TabMinWidth = 72f;

    private Element BuildTabsBar()
    {
        var bar = Flex.Row(gap: 2).Height(34).FlexShrink(0)
            .AlignItems(AlignItems.Stretch)
            .Padding(new Thickness(0, Azimuth.S2, 0, Azimuth.S2))
            .OverflowX(Overflow.Hidden)
            .BorderColor(Azimuth.Border).BorderWidth(new Thickness(0, 0, 1, 0))
            .AutomationId("request-tabs");

        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            bool active = i == _activeTab;
            int index = i;
            var name = TabTitle(tab);

            var t = Flex.Row(gap: 6).AlignItems(AlignItems.Center)
                .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3))
                .MinWidth(Dimension.Px(TabMinWidth))
                .CornerRadius(Azimuth.Radius1)
                .BorderColor(active ? Azimuth.Accent : Color.Transparent)
                .BorderWidth(new Thickness(0, 0, 0, 2))
                .Cursor(CursorType.Pointer)
                .Tooltip(name)
                .AccessibleRole(AccessibilityRole.Button)
                .AccessibleName($"{name} tab{(tab.Dirty ? ", unsaved" : "")}")
                .AutomationId("request-tab-" + i);
            if (active) t.Background(Azimuth.Raised);
            t.AddChild(tab.IsFolder ? DefaultsChip(treeScale: true) : MethodChip(tab.Doc.Method, treeScale: true));
            t.AddChild(Text.New(name).FontSize(12f).TextColor(active ? Azimuth.Text : Azimuth.TextMuted)
                .MaxLines(1).TextOverflow(TextOverflow.Ellipsis).MaxWidth(Dimension.Px(TabTitleMaxWidth)));
            if (tab.Dirty) t.AddChild(Dot(Azimuth.Accent));
            if (active)
            {
                var close = Box.New().Padding(new Thickness(2)).FlexShrink(0).Cursor(CursorType.Pointer)
                    .AccessibleRole(AccessibilityRole.Button).AccessibleName("Close tab")
                    .Children(Text.New("✕").FontSize(10f).TextColor(Azimuth.TextFaint));
                close.On<ClickEvent>(e => { e.StopPropagation = true; CloseActiveTab(); });
                t.AddChild(close);
            }
            t.OnClick(_ => { _activeTab = index; TabDirty(); });
            if (!active) t.HoverBg(Azimuth.Raised, Color.Transparent);
            bar.AddChild(t);
        }
        return bar;
    }

    private string TabTitle(RequestTab tab) =>
        tab.IsFolder ? $"{FolderLabel(System.IO.Path.GetDirectoryName(tab.Path)!)} defaults"
        : tab.Doc.Name ?? CollectionScanner.Prettify(System.IO.Path.GetFileNameWithoutExtension(tab.Path));

    // ── URL bar ──────────────────────────────────────────────────────────

    private Element BuildUrlBar(RequestTab tab)
    {
        var bar = Flex.Row(gap: Azimuth.S2).Height(48).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3));

        // Method dropdown chip.
        var method = Flex.Row(gap: 4).AlignItems(AlignItems.Center)
            .Padding(new Thickness(5, Azimuth.S2, 5, Azimuth.S2))
            .CornerRadius(Azimuth.Radius1)
            .Background(Azimuth.Tint(tab.Doc.Method != null ? Azimuth.MethodColor(tab.Doc.Method) : Azimuth.TextMuted))
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.Button).AccessibleName($"Method: {tab.Doc.Method ?? "none"}")
            .AutomationId("method-chip");
        var mColor = tab.Doc.Method != null ? Azimuth.MethodColor(tab.Doc.Method) : Azimuth.TextMuted;
        method.AddChild(Ui.Mono(tab.Doc.Method ?? "?", 11f, mColor).FontWeight(FontWeight.SemiBold));
        method.AddChild(Text.New("▾").FontSize(9f).TextColor(mColor));
        method.On<ClickEvent>(e =>
        {
            e.StopPropagation = true;
            var box = e.CurrentTarget.Layout.AbsoluteBorderBox;
            _popoverX = box.X;
            _popoverY = box.Y + box.Height + 4f;
            _popover = Methods.Select(m => (m, (Action)(() => SetMethod(m)))).ToList();
            MarkViewDirty();   // the popover is the window's own, no part shows it
        });
        bar.AddChild(method);

        // URL: a chip-rendered display normally; a plain text input while editing. The box
        // clips: its literal parts truncate, but the variable chips keep their width, and
        // where even the chips do not fit they are cut at the box's edge instead of being
        // drawn over Send.
        var urlBox = Flex.Row(gap: 0).FlexGrow(1).Height(32)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S2, 0, Azimuth.S2))
            .OverflowX(Overflow.Hidden)
            .Background(Azimuth.Surface)
            .BorderColor(Azimuth.Border).BorderWidth(1f)
            .CornerRadius(Azimuth.Radius1);
        if (tab.UrlEditing)
        {
            var input = TextInput.New(tab.Doc.Url ?? "");
            input.OnTextChanged(url =>
                {
                    bool wasDirty = tab.Dirty;
                    tab.Doc.SetRequestLine(tab.Doc.Method ?? "GET", url);
                    // The box holds what was typed. On the Headers, Body and Auth sub-tabs nothing
                    // else the editor shows reads the URL but the Params and Chain counts, so a
                    // character that moves neither (and does not make the request unsaved) builds
                    // nothing: a build of the editor was 64 KB a character.
                    if (tab.Dirty == wasDirty && (tab.SubTab is EditorTab.Headers or EditorTab.Body or EditorTab.Auth)
                        && UrlCountsOf(tab) == _urlCountsShown)
                        return;
                    DocEdited(tab, wasDirty);
                })
                .Height(Dimension.Px(28))
                .FlexGrow(1).FlexShrink(1).FlexBasis(Dimension.Px(0))
                .FontFamily(Fonts.Mono).FontSize(13f)
                .TextColor(Azimuth.Text)
                .WithRef(_urlRef);
            input.AutomationId("url-input");
            input.On<BlurEvent>(_ => { tab.UrlEditing = false; MarkViewDirty(); });
            urlBox.AddChild(input);
        }
        else
        {
            var display = Flex.Row(gap: 2).FlexGrow(1).AlignItems(AlignItems.Center)
                .Cursor(CursorType.Text)
                .AccessibleRole(AccessibilityRole.Button)
                .AccessibleName($"URL: {tab.Doc.Url ?? "empty"}")
                .AutomationId("url-display");
            AddUrlChips(display, tab.Doc.Url ?? "");
            display.OnClick(_ => { tab.UrlEditing = true; _pendingUrlFocus = true; MarkViewDirty(); });
            urlBox.AddChild(display);
        }
        bar.AddChild(urlBox);

        // Send / Cancel.
        // Keyed by state so the two swap as fresh elements: a retained Send patched into a
        // Cancel would keep Send's focus and pointer state across the swap.
        if (tab.Sending == null)
        {
            var send = Ui.Button(ButtonVariant.Primary, "Send", SendActive, "send", kbd: Shortcuts.Keys("send"));
            send.Key = "send";
            bar.AddChild(send);
        }
        else
        {
            var cancel = Ui.Button(ButtonVariant.Secondary, "Cancel", CancelActive, "cancel", kbd: Shortcuts.Keys("cancel"), style: Ui.Warn);
            cancel.Key = "cancel";
            bar.AddChild(cancel);
        }
        return bar;
    }

    private void SetMethod(string method)
    {
        if (ActiveTab is not { } tab) return;
        bool wasDirty = tab.Dirty;
        tab.Doc.SetRequestLine(method, tab.Doc.Url ?? "");
        DocEdited(tab, wasDirty);   // the editor shows the method; the tree shows the file's
    }

    /// <summary>The URL rendered as literals + variable chips: resolved chips in
    /// accent on accent tint, unresolved in warn, secrets masked with a keyring
    /// word. Clicking anywhere switches to the plain-text input.</summary>
    private void AddUrlChips(BoxElement into, string url)
    {
        if (url.Length == 0)
        {
            into.AddChild(Text.New("https://…").FontSize(13f).TextColor(Azimuth.TextFaint));
            return;
        }
        var resolver = Resolver();
        foreach (var seg in VariableResolver.Tokenize(url))
        {
            if (!seg.IsVariable)
            {
                into.AddChild(Ui.Mono(seg.Text, 13f, Azimuth.Text).FlexShrink(1)
                    .TextOverflow(TextOverflow.Ellipsis).MaxLines(1));
                continue;
            }
            bool secret = _env?.IsSecret(seg.Text) == true;
            bool resolved = resolver.Lookup(seg.Text) != null || secret;
            var fg = resolved ? Azimuth.Accent300 : Azimuth.StatusWarn;
            var chip = Flex.Row(gap: 3).AlignItems(AlignItems.Center)
                .Padding(new Thickness(1, 4, 1, 4))
                .CornerRadius(Azimuth.Radius1)
                .Background(Azimuth.Alpha(fg, 0.12))
                .FlexShrink(0)
                .AccessibleName($"variable {seg.Text}{(resolved ? "" : ", unresolved")}");
            chip.AddChild(Ui.ChipLabel("{{" + seg.Text + "}}", 12f, fg));
            if (secret)
                chip.AddChild(Ui.Mono("••• keyring", 9f, Azimuth.TextMuted));
            into.AddChild(chip);
        }
    }

    // ── Sub-editors ──────────────────────────────────────────────────────

    /// <summary>
    /// Params · Headers · Body · Auth · Assertions · Chain, each on one line and never
    /// truncated — the counts and the verdict ("Assertions 1/3✗") are what the labels are
    /// for. Beside the response pane the editor is at least EditorMinWidth (448px), which
    /// holds the six of an ordinary request (~445px in Segoe UI), or the strip's measured width
    /// for them where the face draws them wider (<see cref="SubTabStripWidth"/>); longer labels
    /// ("Body json", "Auth inherited", "Assertions 1/3✗") can still outgrow it, and then the
    /// strip scrolls sideways under the wheel rather than wrapping its labels or holding the
    /// editor wider than the pane allows. The scroll bar stays hidden: drawn, it covers the
    /// open tab's pill.
    /// </summary>
    private Element BuildSubTabs(RequestTab tab)
    {
        var bar = ScrollView.Horizontal().Gap(SubTabGap).Height(32).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, SubTabStripPadX, 0, SubTabStripPadX))
            .BorderColor(Azimuth.Border).BorderWidth(new Thickness(0, 0, 1, 0))
            .AutomationId("subtabs");
        bar.ShowScrollbarX = false;

        var counts = _urlCountsShown = UrlCountsOf(tab);
        // What the request sends: its own headers and the ones its folders give it.
        string headers = $"Headers {CountLabel(tab.Doc.Headers.Count + InheritedHeaders(tab).Count)}";
        if (tab.IsFolder)
        {
            // A folder's defaults are headers and auth; the rest is a request's.
            bar.AddChild(SubTabButton(tab, EditorTab.Headers, headers));
            bar.AddChild(SubTabButton(tab, EditorTab.Auth, EffectiveAuth(tab) is var (spec, from) && spec.Kind != AuthKind.None
                ? from != null ? "Auth inherited" : "Auth " + KindLabel(spec.Kind)
                : "Auth"));
            return bar;
        }
        bar.AddChild(SubTabButton(tab, EditorTab.Params, $"Params {CountLabel(counts.Params)}"));
        bar.AddChild(SubTabButton(tab, EditorTab.Headers, headers));
        bar.AddChild(SubTabButton(tab, EditorTab.Body, tab.Doc.Body is { Type.Length: > 0 } b ? $"Body {b.Type}" : "Body"));
        var (authSpec, authInherited) = EffectiveAuth(tab);
        bar.AddChild(SubTabButton(tab, EditorTab.Auth,
            authSpec.Kind == AuthKind.None ? "Auth"
            : authInherited != null ? "Auth inherited"
            : "Auth " + KindLabel(authSpec.Kind)));
        bar.AddChild(SubTabButton(tab, EditorTab.Assertions, AssertionsTabLabel(tab)));
        bar.AddChild(SubTabButton(tab, EditorTab.Chain, $"Chain {CountLabel(counts.Chain)}"));
        return bar;
    }

    /// <summary>What the sub-tab strip shows of a tab's URL: the pairs Params counts, and the
    /// variables used and produced that Chain counts (the URL's, the header values' and the
    /// body's).</summary>
    private readonly record struct UrlCounts(RequestTab Tab, int Params, int Chain);

    /// <summary>The counts the last build of the strip showed, which a character in the URL, a
    /// header value or the body that moves neither leaves as they are.</summary>
    private UrlCounts _urlCountsShown;

    private UrlCounts UrlCountsOf(RequestTab tab)
    {
        var chain = ChainOf(tab);
        return new(tab, QueryParams(tab).Count, chain.Uses.Count + chain.Produces.Count);
    }

    private static string CountLabel(int n) => n > 0 ? n.ToString() : "";

    /// <summary>"Assertions", or with the live verdict: "Assertions 2✓" when
    /// all pass against the last response, "Assertions 1/3✗" when any fail.</summary>
    private string AssertionsTabLabel(RequestTab tab)
    {
        int count = tab.Doc.Asserts.Count;
        if (count == 0) return "Assertions";
        if (tab.Result?.Response is not { } response) return $"Assertions {count}";
        int failed = tab.Doc.Asserts.Count(a =>
            Directives.ParseAssert(a.Args, out _) is { } spec && !Directives.Evaluate(spec, response).Passed);
        return failed == 0 ? $"Assertions {count}✓" : $"Assertions {failed}/{count}✗";
    }

    // The strip's geometry, which its build and its measured width (SubTabStripWidth) share.
    private const float SubTabStripPadX = Azimuth.S3;   // the strip's, at either end
    private const float SubTabGap = Azimuth.S1;
    private const float SubTabPadX = Azimuth.S3;        // a tab's, either side of its label
    private const float SubTabFontSize = 12f;

    /// <summary>The six sub-tabs of an ordinary request, which the editor's floor holds.</summary>
    private static readonly string[] OrdinarySubTabs = ["Params 4", "Headers 1", "Body", "Auth", "Assertions 1", "Chain 3"];

    /// <summary>
    /// How wide the strip is with the six of an ordinary request in <paramref name="family"/>:
    /// its padding, the gaps, each tab's padding and label, and the open tab's label in medium
    /// where that is wider, whichever tab is open. Measured as the layout measures the labels
    /// (<see cref="HultUI.Core.Rendering.TextMeasure"/>, the window's measure context), so in the
    /// face the app gets; with no context the labels measure zero and the floor stays 448.
    /// </summary>
    private static float SubTabStripWidth(string family)
    {
        float width = 2 * SubTabStripPadX + (OrdinarySubTabs.Length - 1) * SubTabGap, medium = 0f;
        foreach (var label in OrdinarySubTabs)
        {
            float regular = HultUI.Core.Rendering.TextMeasure.MeasureWidth(label, SubTabFontSize, family, FontWeight.Regular);
            width += 2 * SubTabPadX + regular;
            medium = MathF.Max(medium,
                HultUI.Core.Rendering.TextMeasure.MeasureWidth(label, SubTabFontSize, family, FontWeight.Medium) - regular);
        }
        return width + medium;
    }

    private Element SubTabButton(RequestTab tab, EditorTab which, string label)
    {
        bool active = tab.SubTab == which;
        var b = Box.New()
            .Padding(new Thickness(5, SubTabPadX, 5, SubTabPadX))
            .CornerRadius(Azimuth.Radius1)
            .FlexShrink(0)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.Button).AccessibleName(label.TrimEnd())
            .AutomationId("subtab-" + which.ToString().ToLowerInvariant())
            .Children(Text.New(label.TrimEnd()).FontSize(SubTabFontSize).MaxLines(1)
                .FontWeight(active ? FontWeight.Medium : FontWeight.Regular)
                .TextColor(active ? Azimuth.Text : Azimuth.TextMuted));
        if (active) b.Background(Azimuth.Raised);
        b.OnClick(_ => { tab.SubTab = which; MarkViewDirty(); });
        if (!active) b.HoverBg(Azimuth.Raised, Color.Transparent);
        return b;
    }

    private Element BuildHeadersEditor(RequestTab tab)
    {
        var scroll = ScrollView.New();
        var col = Flex.Column(gap: 2).Padding(new Thickness(Azimuth.S2, Azimuth.S3, Azimuth.S3, Azimuth.S3));
        AddInheritedHeaders(col, tab);
        for (int i = 0; i < tab.Doc.Headers.Count; i++)
        {
            var header = tab.Doc.Headers[i];
            int index = i;
            var row = Flex.Row(gap: Azimuth.S2).Height(Azimuth.RowForm).FlexShrink(0).AlignItems(AlignItems.Center);
            row.AddChild(FormInput(header.Name, v =>
            {
                bool wasDirty = tab.Dirty;
                tab.Doc.SetHeader(index, v, CurrentHeader(tab, index).Value);
                DocEdited(tab, wasDirty);
            }, 220, $"header-name-{i}"));
            row.AddChild(FormInput(header.Value, v =>
            {
                bool wasDirty = tab.Dirty;
                tab.Doc.SetHeader(index, CurrentHeader(tab, index).Name, v);
                // The box holds what was typed; the rest of the editor reads a header's value only
                // for the Chain count, so a character that moves no count shown and leaves the
                // request as unsaved as it was builds nothing, as in the URL box (65 KB a character).
                if (tab.Dirty == wasDirty && UrlCountsOf(tab) == _urlCountsShown) return;
                DocEdited(tab, wasDirty);
            }, 0, $"header-value-{i}"));
            row.AddChild(RemoveButton($"Remove header {header.Name}", () =>
            {
                bool wasDirty = tab.Dirty;
                tab.Doc.RemoveHeader(index);
                DocEdited(tab, wasDirty);
            }));
            col.AddChild(row);
        }
        col.AddChild(AddRowButton("＋ add header", "add-header", () =>
        {
            bool wasDirty = tab.Dirty;
            tab.Doc.AddHeader("Name", "value");
            DocEdited(tab, wasDirty);
        }));
        scroll.AddChild(col);
        return scroll;
    }

    private static ReqHeader CurrentHeader(RequestTab tab, int index) => tab.Doc.Headers[index];

    private Element BuildParamsEditor(RequestTab tab)
    {
        var scroll = ScrollView.New();
        var col = Flex.Column(gap: 2).Padding(new Thickness(Azimuth.S2, Azimuth.S3, Azimuth.S3, Azimuth.S3));
        var pairs = QueryParams(tab);
        for (int i = 0; i < pairs.Count; i++)
        {
            int index = i;
            var (name, value) = pairs[i];
            var row = Flex.Row(gap: Azimuth.S2).Height(Azimuth.RowForm).FlexShrink(0).AlignItems(AlignItems.Center);
            row.AddChild(FormInput(name, v => RewriteParam(tab, index, v, null), 220, $"param-name-{i}"));
            row.AddChild(FormInput(value, v => RewriteParam(tab, index, null, v), 0, $"param-value-{i}"));
            row.AddChild(RemoveButton($"Remove param {name}", () => RemoveParam(tab, index)));
            col.AddChild(row);
        }
        col.AddChild(AddRowButton("＋ add param", "add-param", () =>
        {
            var list = QueryParams(tab);
            list.Add(("name", "value"));
            WriteParams(tab, list);
        }));
        scroll.AddChild(col);
        return scroll;
    }

    /// <summary>Query pairs parsed from the raw URL text. Template-safe: the
    /// string is split on ? &amp; = literally, so <c>{{var}}</c> pieces pass
    /// through untouched.</summary>
    internal static List<(string Name, string Value)> QueryParams(RequestTab tab)
    {
        var url = tab.Doc.Url ?? "";
        int q = url.IndexOf('?');
        if (q < 0 || q == url.Length - 1) return [];
        return url[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair =>
            {
                int eq = pair.IndexOf('=');
                return eq < 0 ? (pair, "") : (pair[..eq], pair[(eq + 1)..]);
            })
            .ToList();
    }

    private void RewriteParam(RequestTab tab, int index, string? name, string? value)
    {
        var list = QueryParams(tab);
        if (index >= list.Count) return;
        list[index] = (name ?? list[index].Name, value ?? list[index].Value);
        WriteParams(tab, list);
    }

    private void RemoveParam(RequestTab tab, int index)
    {
        var list = QueryParams(tab);
        if (index >= list.Count) return;
        list.RemoveAt(index);
        WriteParams(tab, list);
    }

    private void WriteParams(RequestTab tab, List<(string Name, string Value)> pairs)
    {
        var url = tab.Doc.Url ?? "";
        int q = url.IndexOf('?');
        string baseUrl = q < 0 ? url : url[..q];
        string query = string.Join('&', pairs.Select(p => p.Value.Length > 0 ? $"{p.Name}={p.Value}" : p.Name));
        bool wasDirty = tab.Dirty;
        tab.Doc.SetRequestLine(tab.Doc.Method ?? "GET", query.Length > 0 ? $"{baseUrl}?{query}" : baseUrl);
        DocEdited(tab, wasDirty);
    }

    private Element BuildBodyEditor(RequestTab tab)
    {
        var col = Flex.Column(gap: 0).FlexGrow(1).Padding(new Thickness(Azimuth.S2, Azimuth.S3, Azimuth.S3, Azimuth.S3));
        var box = Flex.Column(gap: 0).FlexGrow(1)
            .Padding(new Thickness(Azimuth.S2))
            .Background(Azimuth.Surface)
            .BorderColor(Azimuth.Border).BorderWidth(1f)
            .CornerRadius(Azimuth.Radius1);
        var area = TextArea.New(tab.Doc.Body?.Content ?? "");
        area.PlaceholderText("Request body — saved as a body block in the file.")
            .OnTextChanged(text =>
            {
                bool wasDirty = tab.Dirty;
                var type = tab.Doc.Body?.Type;
                tab.Doc.SetBody(type ?? "json", text);
                // As a header value: the area holds the text, and the editor reads the body only for
                // the Chain count and the sub-tab's type ("Body json", which the first character into
                // a request with no body block makes). 59 KB a character when it built.
                if (tab.Dirty == wasDirty && tab.Doc.Body?.Type == type && UrlCountsOf(tab) == _urlCountsShown) return;
                DocEdited(tab, wasDirty);
            })
            .FontFamily(Fonts.Mono).FontSize(12f)
            .TextColor(Azimuth.Text)
            // Wrapped still: a body is as often one long line of JSON as it is laid out.
            .LineNumbers().TabIndents().KeepsIndent()
            .FlexGrow(1);
        area.AutomationId("body-editor");
        box.AddChild(area);
        col.AddChild(box);
        return col;
    }

    private Element FormInput(string value, Action<string> onChanged, float width, string automationId)
    {
        var input = TextInput.New(value).Style(Ui.Field).Height(Dimension.Px(28));
        if (width > 0) input.Width(width).FlexShrink(0);
        else input.FlexGrow(1);
        input.OnTextChanged(onChanged)
            .FontFamily(Fonts.Mono).FontSize(12f)
            .TextColor(Azimuth.Text);
        input.AutomationId(automationId);
        return input;
    }

    private static Element RemoveButton(string accessibleName, Action onClick) =>
        Ui.Button(ButtonVariant.Ghost, "✕", onClick, style: Ui.Remove).AccessibleName(accessibleName);

    private static Element AddRowButton(string label, string automationId, Action onClick) =>
        Ui.Button(ButtonVariant.Ghost, label, onClick, automationId, style: Ui.AddRow)
            .AccessibleName(label.TrimStart('＋', ' '));

    /// <summary>Status glyph + colour per the Azimuth register: 2xx pass ✓,
    /// 3xx skip −, 4xx warn !, 5xx fail ✗ — glyph always beside colour.</summary>
    internal static (string Glyph, Color Color) StatusFace(int status) => status switch
    {
        >= 200 and < 300 => ("✓", Azimuth.StatusPass),
        >= 300 and < 400 => ("−", Azimuth.StatusSkip),
        >= 400 and < 500 => ("!", Azimuth.StatusWarn),
        _ => ("✗", Azimuth.StatusFail),
    };

    private static string SizeLabel(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024.0):0.#} MB",
    };

    // ── Footer + external change bar ─────────────────────────────────────

    private Element BuildEditorFooter(RequestTab tab)
    {
        var ws = _workspace!;
        var footer = Flex.Row(gap: Azimuth.S2).Height(26).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3))
            .Background(Azimuth.Surface)
            .BorderColor(Azimuth.Border).BorderWidth(new Thickness(0, 1, 0, 0));

        string relative = System.IO.Path.GetRelativePath(ws.Root, tab.Path).Replace('\\', '/');
        footer.AddChild(Ui.Mono(relative, 10.5f, Azimuth.TextMuted)
            .TextOverflow(TextOverflow.Ellipsis).MaxLines(1).FlexShrink(1));
        footer.AddChild(Box.New().FlexGrow(1));
        footer.AddChild(tab.Dirty
            ? Flex.Row(gap: 4).AlignItems(AlignItems.Center).Children(
                Dot(Azimuth.Accent),
                Text.New("unsaved").FontSize(11f).TextColor(Azimuth.TextDim).AutomationId("save-state"))
            : Text.New("saved").FontSize(11f).TextColor(Azimuth.TextFaint).AutomationId("save-state"));
        footer.AddChild(Ui.Kbd(Shortcuts.Keys("save")));
        return footer;
    }

    private Element BuildExternalChangeBar(RequestTab tab)
    {
        var bar = Flex.Row(gap: Azimuth.S3).Height(34).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3))
            .Background(Azimuth.Alpha(Azimuth.StatusWarn, 0.10))
            .BorderColor(Azimuth.StatusWarn).BorderWidth(new Thickness(0, 0, 1, 0));
        bar.AutomationId("external-change-bar");

        bar.AddChild(Text.New($"! {System.IO.Path.GetFileName(tab.Path)} changed on disk")
            .FontSize(12f).TextColor(Azimuth.StatusWarn));
        bar.AddChild(Box.New().FlexGrow(1));
        bar.AddChild(BarAction("reload", "reload-external", () =>
        {
            if (TryReadFile(tab.Path) is { } text) tab.Doc = ReqDocument.Parse(text);
            tab.ExternalChanged = false;
            MarkDirty();
        }));
        bar.AddChild(BarAction("keep mine", "keep-mine", () =>
        {
            tab.ExternalChanged = false;
            MarkDirty();
        }));
        return bar;
    }

    private static Element BarAction(string label, string automationId, Action onClick) =>
        Ui.Button(ButtonVariant.Secondary, label, onClick, automationId, style: Ui.Small);

    // ── Popover (method picker) ──────────────────────────────────────────
    //
    // Opening and closing a popover rebuild the window's view only: the popover is built by the
    // app, beside the parts, and no part shows it. A pick runs its action, which builds what it
    // changes — the editor for a method or an operator, everything for an environment — and the
    // pick builds again only when the action did not, to take the popover down. Each pick built the
    // window twice and the parts as well (plan 17 round 6: 3 window builds and 8 part builds for an
    // open and a pick, 611 KB).

    /// <summary>Runs a popover row's action, which has already taken the popover off
    /// (<see cref="_popover"/> null), and rebuilds the view when the action built nothing.</summary>
    private void Pick(Action action)
    {
        int builds = Builds;
        action();
        if (Builds == builds) MarkViewDirty();
    }

    private Element BuildPopover(IReadOnlyList<(string Label, Action Run)> items)
    {
        float x = _popoverX, y = _popoverY;

        var layer = Box.New()
            .Width(Dimension.Percent(100)).Height(Dimension.Percent(100))
            .ZIndex(60);
        layer.Position.Type = PositionType.Absolute;
        layer.Position.Top = Dimension.Px(0);
        layer.Position.Left = Dimension.Px(0);
        layer.On<ClickEvent>(e => { e.StopPropagation = true; _popover = null; MarkViewDirty(); });

        var menu = Flex.Column(gap: 0)
            .Width(140).Padding(new Thickness(4))
            .Background(Azimuth.Surface).BorderColor(Azimuth.BorderStrong).BorderWidth(1f)
            .CornerRadius(Azimuth.Radius2)
            // A menu to a reader, directly in the layer that closes it, so the layer is no button;
            // each row an entry of it. The layer and the menu were two buttons named after every row.
            .AccessibleRole(AccessibilityRole.Menu);
        menu.Position.Type = PositionType.Absolute;
        menu.Position.Left = Dimension.Px(x);
        menu.Position.Top = Dimension.Px(y);
        menu.On<ClickEvent>(e => e.StopPropagation = true);

        foreach (var (label, run) in items)
        {
            var row = Flex.Row(gap: 8).AlignItems(AlignItems.Center)
                .Padding(new Thickness(6, 9, 6, 9)).CornerRadius(Azimuth.Radius1).Cursor(CursorType.Pointer)
                .AccessibleRole(AccessibilityRole.MenuItem).AccessibleName(label)
                .AutomationId("popover-" + label);
            row.AddChild(Ui.Mono(label, 11f, Azimuth.MethodColor(label)).FontWeight(FontWeight.SemiBold));
            var action = run;
            row.On<ClickEvent>(e => { e.StopPropagation = true; _popover = null; Pick(action); });
            row.HoverBg(Azimuth.Raised, Color.Transparent);
            menu.AddChild(row);
        }
        layer.AddChild(menu);
        return layer;
    }
}
