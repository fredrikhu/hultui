using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Meridian.Core;
using Meridian.Theme;

namespace Meridian;

/// <summary>
/// A folder's defaults, made and changed in the app: the folder's <c>_folder.req</c> opens as a tab
/// of its own, with a request's Headers and Auth sub-tabs and no request line. What it sets goes
/// with every request at or below the folder (<see cref="FolderDefaults"/>), and a request's Headers
/// tab lists what it inherits and from where. A folder without the file gets one at the first
/// Ctrl S, as a request's edits reach its file.
/// </summary>
public partial class MeridianApp
{
    /// <summary>Opens a folder's defaults: its tab when open, else its file, else a new document
    /// that is written on the first save.</summary>
    /// <param name="subTab">The sub-tab to show: Headers, or Auth when the way here was about auth.</param>
    internal void OpenFolderDefaults(string folder, EditorTab subTab = EditorTab.Headers)
    {
        var path = Path.Combine(folder, FolderDefaults.FileName);
        int existing = _tabs.FindIndex(t => SamePath(t.Path, path));
        if (existing < 0)
        {
            string? text = TryReadFile(path);
            if (text == null && File.Exists(path)) { Flash($"Could not read {FolderLabel(folder)}{FolderDefaults.FileName}"); return; }
            _tabs.Add(new RequestTab(path, ReqDocument.Parse(text ?? FolderDefaultsText)));
            existing = _tabs.Count - 1;
        }
        _tabs[existing].SubTab = subTab;
        _activeTab = existing;
        if (View != MeridianView.Requests) SetView(MeridianView.Requests);
        TabDirty();
    }

    /// <summary>A folder as the editor names it: <c>users/</c>, or the collection's name for its root.</summary>
    private string FolderLabel(string folder) =>
        _workspace is { } ws && SamePath(Path.TrimEndingDirectorySeparator(folder), Path.TrimEndingDirectorySeparator(ws.Root))
            ? ws.Name
            : Relative(folder) + "/";

    private bool IsCollectionRoot(string folder) =>
        _workspace is { } ws && SamePath(Path.TrimEndingDirectorySeparator(folder), Path.TrimEndingDirectorySeparator(ws.Root));

    // ── What a request inherits ──────────────────────────────────────────

    /// <summary>The <c>_folder.req</c> files read from disk, with the write time and length they had
    /// then: what an open tab inherits is worked out again after every scan of the workspace
    /// (<see cref="InheritanceOf"/>), a send reads it afresh, and so does a run.</summary>
    private readonly Dictionary<string, (DateTime Written, long Length, ReqDocument? Doc)> _folderFiles =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary><c>_folder.req</c> files looked up so far, each a scan of the open tabs and, where no
    /// tab has it, a stat of the file: for tests.</summary>
    internal int FolderFileLookups { get; private set; }

    /// <summary>A <c>_folder.req</c> as the editor has it: an open tab's document, unsaved edits and
    /// all (as a run takes an open request's), else the file; null when there is none.</summary>
    private ReqDocument? ReadFolderDoc(string path)
    {
        FolderFileLookups++;
        foreach (var tab in _tabs)
            if (SamePath(tab.Path, path)) return tab.Doc;
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            _folderFiles.Remove(path);
            return null;
        }
        if (_folderFiles.TryGetValue(path, out var known) && known.Written == info.LastWriteTimeUtc && known.Length == info.Length)
            return known.Doc;
        var doc = TryReadFile(path) is { } text ? ReqDocument.Parse(text) : null;
        _folderFiles[path] = (info.LastWriteTimeUtc, info.Length, doc);
        return doc;
    }

    /// <summary>The headers a file inherits from the folders above it, in the order they are sent.
    /// Read afresh: for an open tab, <see cref="InheritedHeaders(RequestTab)"/>.</summary>
    internal IReadOnlyList<FolderDefaults.InheritedHeader> InheritedHeaders(string path, ReqDocument doc) =>
        _workspace is { } ws ? FolderDefaults.Headers(path, doc, ws.Root, ReadFolderDoc) : [];

    /// <summary>The headers an open tab inherits, as the editor shows them (<see cref="InheritanceOf"/>).</summary>
    internal IReadOnlyList<FolderDefaults.InheritedHeader> InheritedHeaders(RequestTab tab) => InheritanceOf(tab).Headers;

    /// <summary>A request's place in the chain, counting the variables its folders' headers and its
    /// auth (own or inherited) use: a folder's <c>Bearer {{token}}</c> runs after the login.</summary>
    private Chain.Node ChainOf(string path, ReqDocument doc) =>
        Chain.Analyze(path, doc, FolderDefaults.Templates(InheritedHeaders(path, doc), EffectiveAuth(path, doc).Spec));

    /// <summary><see cref="ChainOf(string, ReqDocument)"/> for an open tab, with what it inherits as kept.</summary>
    private Chain.Node ChainOf(RequestTab tab) => Chain.Analyze(tab.Path, tab.Doc, InheritanceOf(tab).Templates);

    /// <summary>
    /// What an open tab inherits from the folders above it: the headers, the auth and the templates
    /// both use, as the editor last worked them out. A character typed in the URL, a header value or
    /// the body asks for them (the Chain count), and working them out walks every folder up to the
    /// collection root twice, each a stat of its <c>_folder.req</c> on the UI thread: 8 stats and +7 KB
    /// a character in a request three folders deep (plan 17 round 22). They are kept while what they
    /// come from is as it was, which a character typed leaves alone: the tab's path, its own header
    /// names (its own header hides a folder's) and its own auth (which replaces the folders'), the
    /// open defaults tabs (their unsaved edits apply), and the workspace as last scanned. Every change
    /// to a file the app makes scans it again, and so does the watcher on a change made outside:
    /// a <c>_folder.req</c> edited outside the app shows when the watcher fires, as a request does.
    /// </summary>
    internal sealed class Inheritance
    {
        public required string Path;
        public required int Scan;
        public required string[] OwnHeaderNames;
        public required string? OwnAuth;
        /// <summary>The other open defaults tabs, in tab order, and the revision each document was at.</summary>
        public required (ReqDocument Doc, int Revision, string Path)[] Defaults;
        public required IReadOnlyList<FolderDefaults.InheritedHeader> Headers;
        public required (AuthSpec Spec, string? InheritedFrom) Auth;
        public required string[] Templates;
    }

    /// <summary>One more for every scan of the workspace (<see cref="RescanWorkspace"/>): a file
    /// written, made, moved or deleted, in the app or outside it.</summary>
    private int _workspaceScans;

    /// <summary>What <paramref name="tab"/> inherits: kept when nothing it comes from has changed,
    /// else worked out again (<see cref="Inheritance"/>).</summary>
    private Inheritance InheritanceOf(RequestTab tab)
    {
        if (tab.Inherited is { } kept && StillHolds(kept, tab)) return kept;
        var doc = tab.Doc;
        var headers = InheritedHeaders(tab.Path, doc);
        var auth = EffectiveAuth(tab.Path, doc);
        var names = new string[doc.Headers.Count];
        for (int i = 0; i < names.Length; i++) names[i] = doc.Headers[i].Name;
        var defaults = new List<(ReqDocument, int, string)>();
        foreach (var open in _tabs)
            if (!ReferenceEquals(open, tab) && open.IsFolder) defaults.Add((open.Doc, open.Doc.Revision, open.Path));
        return tab.Inherited = new Inheritance
        {
            Path = tab.Path,
            Scan = _workspaceScans,
            OwnHeaderNames = names,
            OwnAuth = doc.Auth?.Args,
            Defaults = [.. defaults],
            Headers = headers,
            Auth = auth,
            Templates = [.. FolderDefaults.Templates(headers, auth.Spec)],
        };
    }

    /// <summary>Whether what <paramref name="kept"/> was worked out from is as it was. Copies nothing.</summary>
    private bool StillHolds(Inheritance kept, RequestTab tab)
    {
        if (kept.Scan != _workspaceScans || !string.Equals(kept.Path, tab.Path, StringComparison.Ordinal)) return false;
        var doc = tab.Doc;
        if (!string.Equals(kept.OwnAuth, doc.Auth?.Args, StringComparison.Ordinal)) return false;
        if (doc.Headers.Count != kept.OwnHeaderNames.Length) return false;
        for (int i = 0; i < kept.OwnHeaderNames.Length; i++)
            if (!string.Equals(doc.Headers[i].Name, kept.OwnHeaderNames[i], StringComparison.Ordinal)) return false;
        int next = 0;
        foreach (var open in _tabs)
        {
            if (ReferenceEquals(open, tab) || !open.IsFolder) continue;
            if (next == kept.Defaults.Length) return false;   // a defaults tab opened
            var (folderDoc, revision, path) = kept.Defaults[next++];
            if (!ReferenceEquals(open.Doc, folderDoc) || folderDoc.Revision != revision
                || !string.Equals(open.Path, path, StringComparison.Ordinal))
                return false;
        }
        return next == kept.Defaults.Length;   // else a defaults tab closed
    }

    // ── The defaults tab ─────────────────────────────────────────────────

    /// <summary>In place of the URL bar: whose defaults these are, and what they do.</summary>
    private Element BuildFolderBar(RequestTab tab)
    {
        var folder = Path.GetDirectoryName(tab.Path)!;
        var bar = Flex.Row(gap: Azimuth.S2).Height(48).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3));
        bar.AddChild(DefaultsChip());
        bar.AddChild(Flex.Column(gap: 1).FlexShrink(1).JustifyContent(JustifyContent.Center).Children(
            Text.New($"Defaults for {FolderLabel(folder)}").FontSize(13f).FontWeight(FontWeight.Medium)
                .TextColor(Azimuth.Text).MaxLines(1).TextOverflow(TextOverflow.Ellipsis)
                .AutomationId("folder-defaults-title"),
            // Short enough for the editor at its narrowest beside the response pane.
            Text.New(IsCollectionRoot(folder)
                    ? "Every request gets these headers and auth, unless it sets its own."
                    : "Every request below gets these headers and auth, unless it sets its own.")
                .FontSize(11f).TextColor(Azimuth.TextMuted).MaxLines(1).TextOverflow(TextOverflow.Ellipsis)
                .AutomationId("folder-defaults-about")));
        return bar;
    }

    /// <summary>The defaults tab's chip, where a request's shows its method.</summary>
    internal static Element DefaultsChip(bool treeScale = false) =>
        Box.New()
            .Padding(new Thickness(2, 5, 2, 5))
            .CornerRadius(Azimuth.Radius1)
            .Background(Azimuth.Tint(Azimuth.TextMuted))
            .FlexShrink(0)
            .Children(Ui.ChipLabel("ALL", treeScale ? 8f : 10f, Azimuth.TextMuted).FontWeight(FontWeight.SemiBold));

    /// <summary>The headers a tab inherits, above its own rows and in the order they are sent: each
    /// with the folder that sets it, which opens that folder's defaults. A header of the same name
    /// in the tab's own rows replaces one, which then is not listed.</summary>
    private void AddInheritedHeaders(BoxElement col, RequestTab tab)
    {
        var inherited = InheritedHeaders(tab);
        for (int i = 0; i < inherited.Count; i++)
        {
            var header = inherited[i];
            string from = FolderLabel(header.Folder);
            var row = Flex.Row(gap: Azimuth.S2).Height(Azimuth.RowForm).FlexShrink(0).AlignItems(AlignItems.Center)
                .AccessibleRole(AccessibilityRole.Label)
                .AccessibleName($"{header.Name}: {header.Value}, from the defaults of {from}")
                .AutomationId($"inherited-header-{i}");
            row.AddChild(Ui.Mono(header.Name, 11.5f, Azimuth.TextMuted)
                .Width(Dimension.Px(220)).FlexShrink(0).MaxLines(1).TextOverflow(TextOverflow.Ellipsis)
                .Padding(new Thickness(0, Azimuth.S2, 0, Azimuth.S2)));
            row.AddChild(Ui.Mono(header.Value, 11.5f, Azimuth.TextMuted)
                .FlexGrow(1).FlexShrink(1).MaxLines(1).TextOverflow(TextOverflow.Ellipsis)
                .Padding(new Thickness(0, Azimuth.S2, 0, Azimuth.S2)));
            var folder = header.Folder;
            row.AddChild(BarAction($"from {from}", $"inherited-header-source-{i}", () => OpenFolderDefaults(folder))
                .Tooltip($"Set in the defaults of {from}. A header of this name here replaces it."));
            col.AddChild(row);
        }
    }
}
