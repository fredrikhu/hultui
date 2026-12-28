using HultUI;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Meridian.Core;
using Meridian.Theme;

namespace Meridian;

public partial class MeridianApp
{
    // ── Find in the response body (Ctrl+F) ───────────────────────────────
    //
    // HultUI's FindBar, the one Junction and Vesper use, so its keys and a regular expression
    // mean the same thing in all three; its look is Azimuth's FindBarTheme. What lives here is
    // where the body's selection is and how to scroll to a match.

    private readonly FindBar _responseFind;
    private readonly Ref<TextAreaElement> _responseBodyRef = new();

    // A change to the search rebuilds the response panel alone: nothing else shows the bar or its
    // hits. A step (Enter, n, p) not even the panel: the bar writes its count into the label on
    // screen, and the body takes the tints with the current one moved (FindBar.Moved,
    // ResponseFindMoved): 60 → 12.6 KB an Enter on a 2,000-line answer, NativeAOT (plan 17, round 7).
    private FindBar NewResponseFind() => new(ResponseDirty)
    {
        Placeholder = "find in response…",
        FieldWidth = 220,
        FieldHeight = 26,
        LetterKeys = true,
        Body = () => _responseBodyRef.Current,
        Reveal = RevealResponseHit,
        Moved = ResponseFindMoved,
        Selection = ResponseFindSelection,
        // Text glyphs in the chrome's mono, as the response bar has always had, and no magnifier.
        Icon = icon => icon switch
        {
            FindBarIcon.Previous => Text.New("‹"),
            FindBarIcon.Next => Text.New("›"),
            FindBarIcon.Close => Text.New("×"),
            _ => null,
        },
    };

    /// <summary>The selection in the body. One TextArea over the joined text: its offsets are
    /// absolute, and the line starts the tinting pass computed turn them back into a line and a
    /// column.</summary>
    private FindSelection? ResponseFindSelection()
    {
        if (_responseBodyRef.Current is not { HasSelection: true } area || !_window.IsInTree(area)) return null;
        int offset = area.SelectionStart;
        int line = Array.BinarySearch(_respLineStarts, offset);
        if (line < 0) line = ~line - 1;
        int column = line < 0 ? offset : offset - _respLineStarts[line];
        return new FindSelection(area.SelectedText, Math.Max(0, line), 0, column);
    }

    /// <summary>
    /// Brings the current match on screen.
    ///
    /// <para>Handed to the body as an absolute offset rather than a line number. The body wraps
    /// at the pane width, and a JSON line is routinely longer than a 560dip pane: one logical
    /// line is then several drawn rows, a line index only names the row the line <i>starts</i>
    /// on, and a match near the end of such a line would be scrolled to just off the bottom.
    /// The offsets are the ones already computed for the tinting, so this costs nothing.</para>
    /// </summary>
    private void RevealResponseHit()
    {
        if (_responseBodyRef.Current is not { } area) return;
        if (_responseFind.Search.Current is not { } hit) return;
        if (hit.Line >= 0 && hit.Line < _respLineStarts.Length)
            area.ScrollOffsetIntoView(_respLineStarts[hit.Line] + hit.Start);
        else
            area.ScrollLineIntoView(hit.Line);   // starts not built yet (nothing displayed)
    }

    // ── The response panel ───────────────────────────────────────────────

    /// <summary>The response region: status line, sub-tabs, and the active
    /// tab's content. Sits right (560dip) or bottom (380dip, less in a short
    /// window) of the editor — the caller decides which, this builds the same
    /// panel either way.</summary>
    private Element BuildResponsePanel(RequestTab tab, bool bottom)
    {
        var col = Flex.Column(gap: 0).FlexShrink(0);
        if (bottom)
        {
            // 380 (or as dragged) when the window has room for it above the editor's floor;
            // shorter windows shrink the pane, never below its own floor (see EditorMinHeight).
            col.Height(ResponsePaneSize(_responseHeight, ResponseRoom(bottom))).FlexShrink(1).MinHeight(BottomPaneMinHeight)
               .BorderColor(Azimuth.BorderStrong).BorderWidth(new Thickness(0, 2, 0, 0));
        }
        else
        {
            col.Width(ResponsePaneSize(_responseWidth, ResponseRoom(bottom)))
               .BorderColor(Azimuth.BorderStrong).BorderWidth(new Thickness(2, 0, 0, 0));
        }
        col.WithRef(_responsePanelRef);
        col.AddChild(BuildResponseResizeHandle(bottom));
        // A role, so the panel itself lands in the accessibility tree (and is
        // findable by automation id — containers without one are invisible there).
        col.AccessibleRole(AccessibilityRole.TabPanel).AccessibleName("Response");
        col.AutomationId(bottom ? "response-bottom" : "response-right");

        col.AddChild(BuildResponseStatusLine(tab));

        if (tab.Sending != null && tab.Result == null)
        {
            col.AddChild(CenterNote("The response lands here."));
            return col;
        }

        if (tab.Result?.Failure is { } failure)
        {
            col.AddChild(BuildFailureBody(failure));
            return col;
        }

        if (tab.Result?.Response is not { } response)
        {
            col.AddChild(CenterNote(tab.IsFolder
                ? "A folder's defaults aren't sent: the requests below send them"
                : "Send with Ctrl ↵ to see the response here"));
            return col;
        }

        col.AddChild(BuildResponseTabs(tab, response));

        // A response shown while the next send is in flight: greyed underneath,
        // per the mock — it is the previous answer, not this one's.
        var content = BuildResponseContent(tab, response);
        if (tab.Sending != null) content.Opacity(0.45f);
        var contentBox = Box.New().FlexGrow(1).FlexBasis(Dimension.Px(0));
        contentBox.AddChild(content);
        col.AddChild(contentBox);
        return col;
    }

    /// <summary>The size the pane is built at: the splitter's, never more than the room the
    /// editor's floor leaves (<see cref="PaneSplitter.SetMax"/>). A drag stops there, and a
    /// pane a smaller window cut short comes back when it grows.</summary>
    private static float ResponsePaneSize(PaneSplitter split, float room)
    {
        split.SetMax(room);
        return split.Size;
    }

    /// <summary>What the editor's floor leaves the pane: of the window's height under the title
    /// bar, or of its width beside the rail and the tree.</summary>
    private float ResponseRoom(bool bottom) => bottom
        ? _window.LayoutHeight - TitleBarHeight - EditorMinHeight
        : _window.LayoutWidth - Azimuth.RailWidth - Azimuth.TreeWidth - EditorMinWidth;

    // The panel on screen, for a drag of its handle to size.
    private readonly Ref<BoxElement> _responsePanelRef = new();

    // The pane is one part per place (ResponsePart), so a move (a crossing of the breakpoint, a
    // flip) puts up the other place's pane and takes this one down, and the control that had the
    // keyboard with it: the body, the find field, a tab, the resize handle. The same control in
    // the pane's new place takes the keyboard back, with the selection it had (plan 17 round 22).
    // The editor beside the pane needs none of this: it stays the element it was.
    private (string Id, int Anchor, int Caret)? _responseFocusMoving;

    /// <summary>From the build that places the pane, before it does: when the pane on screen is
    /// the other place's and a control in it has the keyboard, notes which one, for
    /// <see cref="GiveResponseFocusBack"/> once the pane is in its new place.</summary>
    private void NoteResponseFocusMoving(bool bottom)
    {
        if (_responsePanelRef.Current is not { } shown || !_window.IsInTree(shown)
            || shown.AutomationId == (bottom ? "response-bottom" : "response-right")) return;
        if (_window.FocusedElement is not { AutomationId: { } id } focused) return;
        for (var e = focused.Parent; e != null; e = e.Parent)
        {
            if (!ReferenceEquals(e, shown)) continue;
            _responseFocusMoving = focused switch
            {
                TextAreaElement a => (id, a.CursorPosition == a.SelectionStart ? a.SelectionEnd : a.SelectionStart, a.CursorPosition),
                TextInputElement i => (id, i.CursorPosition == i.SelectionStart ? i.SelectionEnd : i.SelectionStart, i.CursorPosition),
                _ => (id, -1, -1),
            };
            return;
        }
    }

    /// <summary>From <c>OnAfterBuild</c>: the control <see cref="NoteResponseFocusMoving"/> noted
    /// takes the keyboard in the pane's new place, if that place shows it (the flip button is not
    /// there in a window too narrow for the side).</summary>
    private void GiveResponseFocusBack()
    {
        if (_responseFocusMoving is not { } moving) return;
        _responseFocusMoving = null;
        if (_responsePanelRef.Current is not { } panel || !_window.IsInTree(panel)
            || WithAutomationId(panel, moving.Id) is not { } control) return;
        control.Focus();
        if (moving.Caret < 0) return;
        if (control is TextAreaElement area) area.Select(moving.Anchor, moving.Caret);
        else if (control is TextInputElement input) input.Select(moving.Anchor, moving.Caret);
    }

    private static Element? WithAutomationId(Element root, string id)
    {
        if (root.AutomationId == id) return root;
        foreach (var child in root.Children)
            if (WithAutomationId(child, id) is { } found) return found;
        return null;
    }

    /// <summary>
    /// The pane's handle moved. While it is dragged the size goes straight onto the panel on
    /// screen and only layout runs: nothing in the panel reads the size but its own width or
    /// height, so a move builds nothing, where it built the panel and its body (a 2,000-line
    /// response, 38.9 KB a move; plan 17 round 10 step 13). The press, which lights the handle,
    /// the release and the arrow keys build the panel as before, which reads the size again, and
    /// the room the editor's floor leaves is the build's (<see cref="ResponsePaneSize"/>).
    /// </summary>
    private void ResponseSplitMoved(bool bottom)
    {
        var split = bottom ? _responseHeight : _responseWidth;
        if (split.IsDragging && ResponseAtBottom == bottom && _responsePanelRef.Current is { IsHosted: true } panel)
        {
            float size = ResponsePaneSize(split, ResponseRoom(bottom));
            // The press moves nothing, and builds: the handle is lit by the build.
            if ((bottom ? panel.Box.Height : panel.Box.Width) != Dimension.Px(size))
            {
                if (bottom) panel.Height(size); else panel.Width(size);
                panel.MarkLayoutDirty();
                return;
            }
        }
        ResponseDirty();
    }

    /// <summary>The grip on the pane's inner edge — its left beside the editor, its top under it —
    /// laid over the pane's border rather than beside it, so it takes nothing from the editor's
    /// floor or the breakpoint. Arrow keys move it too, with Shift for bigger steps.</summary>
    private Element BuildResponseResizeHandle(bool bottom)
    {
        var split = bottom ? _responseHeight : _responseWidth;
        var handle = split.Handle(Azimuth.Alpha(Azimuth.Accent, 0.18f), Azimuth.Alpha(Azimuth.Accent, 0.40f));
        handle.AccessibleName = bottom ? "Resize the response pane's height" : "Resize the response pane's width";
        handle.AutomationId("response-resize");
        handle.Position.Type = PositionType.Absolute;
        handle.Position.Top = Dimension.Px(0);
        handle.Position.Left = Dimension.Px(0);
        if (bottom) handle.Width(Dimension.Percent(100)).Height(6);
        else handle.Width(6).Height(Dimension.Percent(100));
        handle.ZIndex(5);
        return handle;
    }

    private static Element CenterNote(string text) =>
        Flex.Column(gap: 0).FlexGrow(1)
            .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
            .Children(Text.New(text).FontSize(12f).TextColor(Azimuth.TextFaint));

    private Element BuildResponseStatusLine(RequestTab tab)
    {
        var status = Flex.Row(gap: Azimuth.S3).Height(32).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3))
            .BorderColor(Azimuth.Border).BorderWidth(new Thickness(0, 0, 1, 0));
        status.AutomationId("response-status");

        if (tab.Sending != null)
        {
            status.AddChild(Text.New("sending…").FontSize(12.5f).TextColor(Azimuth.TextMuted));
            // Kept current by the send's tick, which rewrites it in place (TickWhileSending).
            status.AddChild(Ui.Mono(ElapsedText(tab), 11f, Azimuth.TextMuted)
                .AutomationId("send-elapsed").WithRef(_sendElapsed));
        }
        else if (tab.Result?.Response is { } response)
        {
            var (glyph, color) = StatusFace(response.StatusCode);
            status.AddChild(Text.New($"{glyph} {response.StatusCode} {response.ReasonPhrase}".TrimEnd())
                .FontSize(12.5f).FontWeight(FontWeight.Medium).TextColor(color));
            status.AddChild(Ui.Mono($"{response.Timings.Total.TotalMilliseconds:0} ms", 11f, Azimuth.TextMuted));
            status.AddChild(Ui.Mono(SizeLabel(response.Body.TotalBytes), 11f, Azimuth.TextMuted));
            if (response.Body.Kind == BodyKind.Binary && response.ContentType is { } ct)
                status.AddChild(Ui.Mono(ct, 11f, Azimuth.TextMuted));
        }
        else if (tab.Result?.Failure is { } failure)
        {
            status.AddChild(Text.New($"! {failure.Headline}").FontSize(12.5f).FontWeight(FontWeight.Medium)
                .TextColor(Azimuth.StatusWarn));
        }
        else
        {
            status.AddChild(Text.New("never sent").FontSize(12f).TextColor(Azimuth.TextFaint));
        }

        status.AddChild(Box.New().FlexGrow(1));
        if (!_forceResponseBottom)
        {
            // Keycap first, then the label — the one button whose hint leads.
            var flip = Button.New(ButtonVariant.Ghost).Gap(4).Style(Ui.Tiny)
                .AccessibleName(ResponseAtBottom ? "Move response pane right" : "Move response pane to bottom")
                .AutomationId("flip-pane")
                .Children(Ui.Kbd(Shortcuts.Keys("flip")), Text.New("flip pane"));
            flip.OnClick(_ => FlipResponsePane());
            status.AddChild(flip);
        }
        return status;
    }

    // ── Infra failure states (mock 02's four, with their actions) ────────

    private Element BuildFailureBody(InfraFailure failure)
    {
        var col = Flex.Column(gap: Azimuth.S2).FlexGrow(1)
            .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
            .Padding(new Thickness(Azimuth.S4));

        col.AddChild(Ui.Mono(failure.Detail, 12f, Azimuth.TextDim));

        switch (failure.Kind)
        {
            case InfraKind.DnsFailure:
                col.AddChild(Text.New($"Check the URL{(_envName is { } env ? $", or the variables in env: {env}" : "")}")
                    .FontSize(11.5f).TextColor(Azimuth.TextFaint));
                break;
            case InfraKind.ConnectionRefused:
                col.AddChild(Text.New("Nothing is listening. Is the server up?")
                    .FontSize(11.5f).TextColor(Azimuth.TextFaint));
                break;
            case InfraKind.Timeout:
                col.AddChild(BarAction("retry", "retry-send", SendActive));
                break;
            case InfraKind.TlsFailure when failure.CertThumbprint is { } thumbprint:
                col.AddChild(BarAction("trust for this workspace", "trust-workspace",
                    () => TrustAndResend(thumbprint)));
                break;
        }
        return col;
    }

    // ── Sub-tabs + content ───────────────────────────────────────────────

    private Element BuildResponseTabs(RequestTab tab, HttpResponseData response)
    {
        var bar = Flex.Row(gap: Azimuth.S1).Height(30).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3))
            .BorderColor(Azimuth.Border).BorderWidth(new Thickness(0, 0, 1, 0));

        int cookieCount = CookiesFor(response).Count;
        bar.AddChild(RespTabButton(tab, ResponseTab.Body, "Body"));
        bar.AddChild(RespTabButton(tab, ResponseTab.Headers, $"Headers {CountLabel(response.Headers.Count)}"));
        bar.AddChild(RespTabButton(tab, ResponseTab.Cookies, $"Cookies {CountLabel(cookieCount)}"));
        bar.AddChild(RespTabButton(tab, ResponseTab.Timeline, "Timeline"));
        if (tab.Result?.Request != null) bar.AddChild(RespTabButton(tab, ResponseTab.Request, "Request"));
        bar.AddChild(Box.New().FlexGrow(1));

        if (tab.RespTab == ResponseTab.Body && response.Body.Kind == BodyKind.Text)
        {
            bar.AddChild(PrettyRawToggle(tab, raw: false));
            bar.AddChild(PrettyRawToggle(tab, raw: true));
            if (IsHtml(response)) bar.AddChild(WebToggle(tab));
            if (!(tab.RespWeb && IsHtml(response)))
            {
                bar.AddChild(Box.New().Width(Azimuth.S2));
                bar.AddChild(Ui.Kbd(Shortcuts.Keys("find")));
            }
        }
        return bar;
    }

    private Element RespTabButton(RequestTab tab, ResponseTab which, string label)
    {
        bool active = tab.RespTab == which;
        var b = Box.New()
            .Padding(new Thickness(4, Azimuth.S3, 4, Azimuth.S3))
            .CornerRadius(Azimuth.Radius1)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.Button).AccessibleName(label.TrimEnd())
            .AutomationId("resptab-" + which.ToString().ToLowerInvariant())
            .Children(Text.New(label.TrimEnd()).FontSize(11.5f)
                .FontWeight(active ? FontWeight.Medium : FontWeight.Regular)
                .TextColor(active ? Azimuth.Text : Azimuth.TextMuted));
        if (active) b.Background(Azimuth.Raised);
        // Focusable, but no Tab stop: a click focuses the tab as it does a button, and the Request
        // tab's reveal hands the focus to its tab (RevealSent). Keys do what they did with nothing
        // focused (the tab takes none), and it draws no ring.
        b.IsFocusable = true;
        b.ShowsFocusVisual = false;
        b.TabIndex = -1;
        if (active) b.WithRef(_respTabRef);
        b.OnClick(_ => { tab.RespTab = which; ResponseDirty(); });
        if (!active) b.HoverBg(Azimuth.Raised, Color.Transparent);
        return b;
    }

    private Element PrettyRawToggle(RequestTab tab, bool raw) =>
        BodyViewToggle(raw ? "raw" : "pretty", !tab.RespWeb && tab.RespRaw == raw,
            () => { tab.RespRaw = raw; tab.RespWeb = false; });

    /// <summary>The third view of an HTML body: rendered (<see cref="BuildWebPreview"/>).</summary>
    private Element WebToggle(RequestTab tab) =>
        BodyViewToggle("web", tab.RespWeb, () => tab.RespWeb = true);

    private Element BodyViewToggle(string label, bool active, Action choose)
    {
        var b = Box.New()
            .Padding(new Thickness(3, Azimuth.S2, 3, Azimuth.S2))
            .CornerRadius(Azimuth.Radius1)
            .BorderColor(active ? Azimuth.Accent700 : Azimuth.Border).BorderWidth(1f)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.Button).AccessibleName(label)
            .AutomationId("body-" + label)
            .Children(Ui.Mono(label, 10f, active ? Azimuth.Accent300 : Azimuth.TextMuted));
        if (active) b.Background(Azimuth.Tint(Azimuth.Accent));
        b.OnClick(_ => { choose(); ResponseDirty(); });
        return b;
    }

    private BoxElement BuildResponseContent(RequestTab tab, HttpResponseData response) => tab.RespTab switch
    {
        ResponseTab.Headers => BuildHeadersTable(response),
        ResponseTab.Cookies => BuildCookiesTable(response),
        ResponseTab.Timeline => BuildTimeline(response),
        ResponseTab.Request when tab.Result?.Request is { } sent => BuildSentRequest(sent),
        _ => BuildBodyTab(tab, response),
    };

    // ── Body ─────────────────────────────────────────────────────────────

    private BoxElement BuildBodyTab(RequestTab tab, HttpResponseData response)
    {
        if (tab.RespWeb && IsHtml(response)) return BuildWebPreview(response);
        var col = Flex.Column(gap: 0).FlexGrow(1);

        if (_responseFind.IsOpen)
            col.AddChild(_responseFind.Build());

        if (response.Body.Truncated)
        {
            var banner = Flex.Row(gap: Azimuth.S3).Height(30).FlexShrink(0)
                .AlignItems(AlignItems.Center)
                .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3))
                .Background(Azimuth.Alpha(Azimuth.StatusWarn, 0.10));
            banner.AddChild(Text.New($"! showing first {SizeLabel(response.Body.Kind == BodyKind.Text ? response.Body.Text.Length : response.Body.Preview.Length)} of {SizeLabel(response.Body.TotalBytes)}")
                .FontSize(11.5f).TextColor(Azimuth.StatusWarn).AutomationId("truncated-banner"));
            banner.AddChild(Box.New().FlexGrow(1));
            if (response.Body.SpillPath is { } spill)
                banner.AddChild(BarAction("open full", "open-full", () => OpenWithShell(spill)));
            banner.AddChild(BarAction("save to file", "save-body", () => SaveBody(response)));
            col.AddChild(banner);
        }

        switch (response.Body.Kind)
        {
            case BodyKind.None:
                col.AddChild(CenterNote("empty body"));
                break;

            case BodyKind.Binary:
            {
                var box = Flex.Column(gap: Azimuth.S2).FlexGrow(1)
                    .Padding(new Thickness(Azimuth.S2, Azimuth.S3, Azimuth.S2, Azimuth.S3));
                var hex = TextArea.New(HexStub(response.Body.Preview));
                hex.FontFamily(Fonts.Mono).FontSize(11.5f).TextColor(Azimuth.TextDim).FlexGrow(1);
                hex.ReadOnly = true;
                hex.AutomationId("response-hex");
                box.AddChild(hex);
                if (!response.Body.Truncated)
                {
                    var actions = Flex.Row(gap: Azimuth.S2).FlexShrink(0);
                    actions.AddChild(BarAction("save to file", "save-body", () => SaveBody(response)));
                    box.AddChild(actions);
                }
                col.AddChild(box);
                break;
            }

            default:
            {
                if (ResponseBody(tab, response) is not { } shown)
                    break;   // this tab's first look at the body is still being formatted
                var (view, spans, stale) = shown;
                var area = TextArea.New(view.Text);
                area.FontFamily(Fonts.Mono).FontSize(12f).TextColor(Azimuth.TextDim).FlexGrow(1);
                area.ReadOnly = true;
                area.Spans = spans;
                area.Highlights = ResponseHighlights(view.LineStarts);
                area.AutomationId("response-body");
                area.WithRef(_responseBodyRef);
                var box = Flex.Column(gap: 0).FlexGrow(1)
                    .Padding(new Thickness(Azimuth.S2, Azimuth.S3, Azimuth.S2, Azimuth.S3));
                // The previous answer while the new one is formatted, greyed as during a send.
                if (stale) box.Opacity(0.45f);
                box.AddChild(area);
                col.AddChild(box);
                break;
            }
        }
        return col;
    }

    // ── The body's text and colour, made on a worker ────────────────────
    //
    // Pretty-printing, splitting and tokenizing a large response took the UI thread for as
    // long as they ran, in the build that first showed it (see ResponseView). They run on the
    // thread pool now, one job per tab, response and pretty/raw choice: the body appears when
    // its text is ready and, past ResponseView.ColourWithTextMaxLines lines, takes its colour
    // when the tokenize lands. A newer response, the other mode, another tab or a closed tab
    // stops the job that is no longer wanted (its token), and a result that lands for one is
    // dropped. The tokenize's time budget runs on the application's clock, so under a headless
    // session a body's colour does not depend on how busy the machine is.
    //
    // The last KeptBodies finished bodies — text and colour — are kept by tab, response and
    // pretty/raw, so a tab switched back to, or a toggle back, shows its coloured body in the
    // first frame and runs no worker. Until round 11 of plan 17 only the body on screen was kept:
    // each switch back formatted and tokenized again (51 MB of allocation a switch to a 3,641-line
    // HTML body, on all threads) and showed an empty pane, then plain text, then colour.

    private readonly AsyncLoader<ResponseView?> _respViews = new(null);
    private readonly AsyncLoader<ResponseColour?> _respColours = new(null);

    /// <summary>The body the pane asked for last, and the token that stops its work.</summary>
    private ResponseJob? _respJob;

    /// <summary>The tab whose body the loaders were asked for last: what their values hold.</summary>
    private RequestTab? _respLoadedFor;

    private sealed class ResponseJob(RequestTab tab, HttpResponseData response, bool raw)
    {
        public RequestTab Tab { get; } = tab;
        public HttpResponseData Response { get; } = response;
        public bool Raw { get; } = raw;
        public CancellationTokenSource Stop { get; } = new();
        /// <summary>The colour job has been asked for.</summary>
        public bool Colouring;
        /// <summary>The finished body, kept from an earlier showing or since it finished here:
        /// the pane shows it and asks the workers for nothing.</summary>
        public KeptBody? Finished;
    }

    /// <summary>A finished body: its text and its colour (null when it has none).</summary>
    private readonly record struct KeptBody(RequestTab Tab, ResponseView View, IReadOnlyList<TextSpan>? Spans);

    /// <summary>How many finished bodies are kept. A pretty 3,641-line HTML body keeps ~1.3 MB
    /// (text, lines, line starts, spans), a 2,000-line JSON one ~0.4 MB.</summary>
    internal const int KeptBodies = 4;

    /// <summary>The finished bodies, least recently shown first.</summary>
    private readonly List<KeptBody> _kept = new(KeptBodies);

    /// <summary>The theme the kept bodies were coloured under. An app changes theme by setting
    /// <c>Application.Theme</c> (and the highlighter's with it); a kept body's colours belong to
    /// the one before.</summary>
    private HultUI.Core.Styling.Theme? _keptTheme;

    /// <summary>The body the pane showed last, with its spans and the tab it was shown for —
    /// what stays up, greyed, while that tab's next body is formatted.</summary>
    private ResponseView? _respShown;
    private IReadOnlyList<TextSpan>? _respShownSpans;
    private RequestTab? _respShownTab;

    /// <summary>Character offset where each shown line begins (the shown view's). Both the
    /// search tinting and the scroll-to-match speak absolute offsets into the body.</summary>
    private int[] _respLineStarts = [];

    /// <summary>
    /// The body to show for <paramref name="response"/> in <paramref name="tab"/>, and its colour
    /// spans once they are in. A kept body shows at once; otherwise asks the workers for what is
    /// missing. While the text is being formatted: the body this tab showed last, <c>Stale</c>, or
    /// null when it showed none.
    /// </summary>
    private (ResponseView View, IReadOnlyList<TextSpan>? Spans, bool Stale)? ResponseBody(
        RequestTab tab, HttpResponseData response)
    {
        bool raw = tab.RespRaw;
        var job = _respJob;
        if (job is null || job.Tab != tab || !ReferenceEquals(job.Response, response) || job.Raw != raw
            || job.Stop.IsCancellationRequested)
        {
            job?.Stop.Cancel();
            job = _respJob = new ResponseJob(tab, response, raw);
            job.Finished = TakeKept(tab, response, raw);
            if (job.Finished is null)
            {
                var token = job.Stop.Token;
                var clock = _app.Time;
                _respLoadedFor = tab;
                ResponseWorkerJobs++;
                _respViews.Load(job, () => FormatOnWorker(response, raw, clock, token));
            }
        }
        if (job.Finished is { } finished)
            return Showing(tab, finished.View, finished.Spans);

        // Reactive reads: the view or its colour landing rebuilds.
        var view = _respViews.Value;
        if (view is null || !ReferenceEquals(view.Response, response) || view.Raw != raw)
            return _respShown is { } shown && _respShownTab == tab ? (shown, _respShownSpans, true) : null;

        var spans = view.Spans;
        bool done = !view.ColourToCome;
        if (view.ColourToCome)
        {
            if (_respColours.Value is { } colour && ReferenceEquals(colour.View, view))
            {
                spans = colour.Spans;
                done = true;
            }
            else if (!job.Colouring)
            {
                job.Colouring = true;
                var token = job.Stop.Token;
                var clock = _app.Time;
                ResponseWorkerJobs++;
                _respColours.Load(job, () => ColourOnWorker(view, clock, token));
            }
        }
        if (done)
        {
            var body = new KeptBody(tab, view, spans);
            job.Finished = body;
            Keep(body);
        }
        return Showing(tab, view, spans);
    }

    /// <summary>Records <paramref name="view"/> as the body on screen, binding the search to it
    /// when it is another.</summary>
    private (ResponseView View, IReadOnlyList<TextSpan>? Spans, bool Stale) Showing(
        RequestTab tab, ResponseView view, IReadOnlyList<TextSpan>? spans)
    {
        if (!ReferenceEquals(_respShown, view))
        {
            // (Re)bind the search to the shown text.
            _respLineStarts = view.LineStarts;
            var lines = view.Lines;
            _responseFind.Search.Bind(lines.Length, lanes: 1,
                (line, _) => line >= 0 && line < lines.Length ? lines[line] : null);
        }
        _respShown = view;
        _respShownSpans = spans;
        _respShownTab = tab;
        return (view, spans, false);
    }

    /// <summary>The kept body for <paramref name="tab"/>, <paramref name="response"/> and
    /// <paramref name="raw"/>, now the most recently shown; null when there is none. Drops the
    /// tab's bodies of an earlier response on the way.</summary>
    private KeptBody? TakeKept(RequestTab tab, HttpResponseData response, bool raw)
    {
        ForgetKeptOfAnotherTheme();
        KeptBody? found = null;
        for (int i = _kept.Count - 1; i >= 0; i--)
        {
            var kept = _kept[i];
            if (kept.Tab != tab) continue;
            if (!ReferenceEquals(kept.View.Response, response))
                _kept.RemoveAt(i);   // a newer response replaced it
            else if (kept.View.Raw == raw)
            {
                _kept.RemoveAt(i);
                found = kept;
            }
        }
        if (found is { } hit) _kept.Add(hit);
        return found;
    }

    /// <summary>Keeps a finished body as the most recently shown, letting the least recently
    /// shown go past <see cref="KeptBodies"/>.</summary>
    private void Keep(KeptBody body)
    {
        ForgetKeptOfAnotherTheme();
        for (int i = _kept.Count - 1; i >= 0; i--)
            if (_kept[i].Tab == body.Tab && ReferenceEquals(_kept[i].View.Response, body.View.Response)
                && _kept[i].View.Raw == body.View.Raw)
                _kept.RemoveAt(i);
        if (_kept.Count >= KeptBodies) _kept.RemoveAt(0);
        _kept.Add(body);
    }

    private void ForgetKeptOfAnotherTheme()
    {
        if (ReferenceEquals(_keptTheme, _app.Theme)) return;
        _kept.Clear();
        _keptTheme = _app.Theme;
    }

    /// <summary>Drops the kept bodies of <paramref name="tab"/> that are not of its response now:
    /// a send or the Runner replaced it.</summary>
    private void ForgetReplacedBodies(RequestTab tab)
    {
        var response = tab.Result?.Response;
        for (int i = _kept.Count - 1; i >= 0; i--)
            if (_kept[i].Tab == tab && !ReferenceEquals(_kept[i].View.Response, response))
                _kept.RemoveAt(i);
    }

    /// <summary>Test seam: how many finished bodies are kept.</summary>
    internal int KeptBodyCount => _kept.Count;

    /// <summary>Test seam: how many body jobs were handed to a worker (a format, and a colour
    /// when it comes later).</summary>
    internal int ResponseWorkerJobs { get; private set; }

    private static ResponseView? FormatOnWorker(HttpResponseData response, bool raw, TimeProvider clock,
        CancellationToken token)
    {
        try { return ResponseView.Format(response, raw, clock, token); }
        catch (OperationCanceledException) { return null; }
    }

    private static ResponseColour? ColourOnWorker(ResponseView view, TimeProvider clock, CancellationToken token)
    {
        try { return new ResponseColour(view, ResponseView.Highlight(view, clock, token)); }
        catch (OperationCanceledException) { return null; }
    }

    /// <summary>Test seam: the token that stops the body work the pane asked for last.</summary>
    internal CancellationToken ResponseWorkToken => _respJob?.Stop.Token ?? CancellationToken.None;

    /// <summary>Stops the body work for <paramref name="tab"/> (any tab when null) and lets go of
    /// its bodies, kept or on screen: it is closing, or the app is.</summary>
    private void StopResponseWork(RequestTab? tab = null)
    {
        if (_respJob is { } job && (tab is null || job.Tab == tab))
        {
            job.Stop.Cancel();
            _respJob = null;
        }
        for (int i = _kept.Count - 1; i >= 0; i--)
            if (tab is null || _kept[i].Tab == tab)
                _kept.RemoveAt(i);
        if (_respShownTab is { } shown && (tab is null || shown == tab))
        {
            _respShown = null;
            _respShownSpans = null;
            _respShownTab = null;
            _respLineStarts = [];
            (_highlights, _highlightsStarts) = (null, null);
            _responseBodyRef.Current = null;
            _responseFind.Search.Unbind();
        }
        if (_respLoadedFor is { } loaded && (tab is null || loaded == tab))
        {
            // The loaders hold the last body they delivered: load nothing in its place.
            _respLoadedFor = null;
            _respViews.Load(NoBody, static () => null);
            _respColours.Load(NoBody, static () => null);
        }
    }

    private static readonly object NoBody = new();

    /// <summary>The search's matches as the body's highlights, in absolute offsets: a layer
    /// over the syntax spans, which the body keeps from key to key.
    ///
    /// <para>Until round 6 of plan 17 the tints were merged into the syntax spans, so every find
    /// key and every Enter copied and sorted every span of the response (1.5 MB a key on a
    /// 2,000-line one, 14 MB on a 19,000-line one) and the body indexed the new list again.
    /// Now a key costs a highlight for each match. Kept between builds while the text and the
    /// search stay the same: the app rebuilds whole on every keystroke in the URL or body editor,
    /// and the same list again costs the body nothing.</para></summary>
    private IReadOnlyList<TextHighlight>? ResponseHighlights(int[] starts)
    {
        var search = _responseFind.Search;
        if (!search.HasHits) return null;

        // The hits follow from the query, its options and the bound text (one per shown view,
        // so its line starts name it); the tint from the current one.
        var key = (search.Query, search.MatchCase, search.UseRegex, search.Index, search.Hits.Count);
        if (_highlights is not null && ReferenceEquals(_highlightsStarts, starts) && _highlightsSearch == key)
            return _highlights;

        var hits = search.Hits;
        int count = 0;
        for (int i = 0; i < hits.Count; i++)
            if (hits[i].Length > 0 && hits[i].Line < starts.Length) count++;
        var current = search.Current;
        var hitTint = Azimuth.Alpha(Azimuth.Accent700, 0.55);
        var currentTint = Azimuth.Alpha(Azimuth.Accent, 0.55);
        var tints = new TextHighlight[count];
        int n = 0;
        for (int i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            if (hit.Length <= 0 || hit.Line >= starts.Length) continue;
            bool isCurrent = current is { } c && c.Line == hit.Line && c.Start == hit.Start;
            tints[n++] = new TextHighlight(starts[hit.Line] + hit.Start, hit.Length, isCurrent ? currentTint : hitTint);
        }
        (_highlights, _highlightsStarts, _highlightsSearch) = (tints, starts, key);
        return tints;
    }

    /// <summary>A find step (<see cref="FindBar.Moved"/>): the body on screen takes the tints with
    /// the current one moved, the list the panel's next build hands it too, with no build.</summary>
    private void ResponseFindMoved()
    {
        if (_responseBodyRef.Current is { } area && _window.IsInTree(area))
            area.Highlights = ResponseHighlights(_respLineStarts);
    }

    private IReadOnlyList<TextHighlight>? _highlights;
    private int[]? _highlightsStarts;
    private (string Query, bool MatchCase, bool UseRegex, int Index, int Count) _highlightsSearch;

    // ── Request: what went out ───────────────────────────────────────────

    private const string Masked = "••••••••";

    /// <summary>Headers whose whole value is a credential.</summary>
    private static readonly HashSet<string> CredentialHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization", "Proxy-Authorization", "Cookie",
    };

    private long _sentRevealUntilTs;

    /// <summary>
    /// The request as it went out — the line, every header, the body — which the editor can't
    /// show: it holds <c>{{variables}}</c>, and the auth header (an OAuth2 token too) is added at
    /// send time. Credentials are masked until <see cref="RevealSent"/>: the credential headers
    /// (keeping an <c>Authorization</c> scheme, "Bearer ••••••••"), and anywhere a secret's stored
    /// value appears — in the URL, a header or the body.
    /// </summary>
    private BoxElement BuildSentRequest(SentRequest sent)
    {
        bool revealed = System.Diagnostics.Stopwatch.GetTimestamp() < _sentRevealUntilTs;
        var secrets = revealed ? [] : SecretValuesInUse();
        bool masked = false;
        string Hide(string text)
        {
            foreach (var secret in secrets)
                if (text.Contains(secret, StringComparison.Ordinal))
                {
                    masked = true;
                    text = text.Replace(secret, Masked, StringComparison.Ordinal);
                }
            return text;
        }

        var col = Flex.Column(gap: 2).Padding(new Thickness(Azimuth.S2, Azimuth.S3, Azimuth.S3, Azimuth.S3));
        col.AddChild(Flex.Row(gap: Azimuth.S2).AlignItems(AlignItems.FlexStart).FlexShrink(0)
            .AutomationId("sent-request-line")
            .Children(
                Ui.Mono(sent.Method, 11.5f, Azimuth.Accent300).FlexShrink(0),
                Ui.Mono(Hide(sent.Url), 11.5f, Azimuth.TextDim).FlexShrink(1)));

        col.AddChild(Ui.Mono("HEADERS", 10f, Azimuth.TextMuted).FlexShrink(0)
            .Margin(new Thickness(Azimuth.S2, 0, 0, 0)));
        foreach (var (name, value) in sent.Headers)
        {
            string shown;
            if (!revealed && CredentialHeaders.Contains(name))
            {
                masked = true;
                int space = value.IndexOf(' ');
                shown = space > 0 && !name.Equals("Cookie", StringComparison.OrdinalIgnoreCase)
                    ? value[..space] + " " + Masked
                    : Masked;
            }
            else shown = Hide(value);
            col.AddChild(Flex.Row(gap: Azimuth.S3).AlignItems(AlignItems.FlexStart).FlexShrink(0)
                .AutomationId("sent-header-" + name.ToLowerInvariant())
                .Children(
                    Ui.Mono(name, 11.5f, Azimuth.TextMuted).Width(180).FlexShrink(0),
                    Ui.Mono(shown, 11.5f, Azimuth.TextDim).FlexShrink(1)));
        }

        if (sent.Body is { Length: > 0 } body)
        {
            bool json = sent.Headers.Any(h => h.Name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)
                && h.Value.Contains("json", StringComparison.OrdinalIgnoreCase));
            col.AddChild(Ui.Mono("BODY", 10f, Azimuth.TextMuted).FlexShrink(0)
                .Margin(new Thickness(Azimuth.S3, 0, 0, 0)));
            col.AddChild(Ui.Mono(Hide((json ? ResponseView.PrettyJson(body) : null) ?? body), 11.5f, Azimuth.TextDim)
                .FlexShrink(0).AutomationId("sent-body"));
        }
        else
            col.AddChild(Text.New("no body").FontSize(11f).TextColor(Azimuth.TextFaint).FlexShrink(0)
                .Margin(new Thickness(Azimuth.S3, 0, 0, 0)));

        var bar = Flex.Row(gap: Azimuth.S2).Height(30).FlexShrink(0).AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3));
        bar.AddChild(Text.New("as sent — variables resolved, auth added").FontSize(10.5f).TextColor(Azimuth.TextFaint));
        bar.AddChild(Box.New().FlexGrow(1));
        if (masked)
            bar.AddChild(BarAction($"reveal ({RevealSeconds} s)", "sent-reveal", RevealSent));

        var scroll = ScrollView.New();
        scroll.AddChild(col);
        var scrollBox = Box.New().FlexGrow(1).FlexBasis(Dimension.Px(0));
        scrollBox.AddChild(scroll);
        var box = Flex.Column(gap: 0).FlexGrow(1);
        box.AddChild(bar);
        box.AddChild(scrollBox);
        return box;
    }

    /// <summary>Every secret's value this machine would send, in any environment — the request
    /// may predate a switch. Longest first, so one inside another is masked whole. Values under
    /// four characters are left alone: masking each "ab" in a body would hide the body.</summary>
    private List<string> SecretValuesInUse()
    {
        var values = new List<string>();
        if (_workspace is not { } ws) return values;
        foreach (var env in _envFiles)
            if (_envDocs.GetValueOrDefault(env.Name) is { } doc)
                foreach (var key in doc.Keys)
                    if (doc.IsSecret(key) && Secrets.Resolve(_keyring, ws.Root, env.Name, key)?.Value is { Length: >= 4 } value
                        && !values.Contains(value))
                        values.Add(value);
        values.Sort((a, b) => b.Length.CompareTo(a.Length));
        return values;
    }

    /// <summary>The response's open tab (Body, Headers, … Request), as its last build made it.</summary>
    private readonly Ref<BoxElement> _respTabRef = new();

    private async void RevealSent()
    {
        // The button goes as the values show (nothing is left to reveal) and the focus went with
        // it, to nothing: a reader was told the focus on nothing. The Request tab, whose values
        // show, takes it, and keeps it when the button comes back.
        if (_window.FocusedElement is { AutomationId: "sent-reveal" } && _respTabRef.Current is { } open && _window.IsInTree(open))
            open.Focus();
        _sentRevealUntilTs = System.Diagnostics.Stopwatch.GetTimestamp()
            + System.Diagnostics.Stopwatch.Frequency * RevealSeconds;
        ResponseDirty();
        await Task.Delay(TimeSpan.FromSeconds(RevealSeconds));
        ResponseDirty();
    }

    // ── Headers / Cookies / Timeline ─────────────────────────────────────

    private static BoxElement BuildHeadersTable(HttpResponseData response)
    {
        var scroll = ScrollView.New();
        var col = Flex.Column(gap: 2).Padding(new Thickness(Azimuth.S2, Azimuth.S3, Azimuth.S3, Azimuth.S3));
        foreach (var (name, value) in response.Headers)
        {
            col.AddChild(Flex.Row(gap: Azimuth.S3).AlignItems(AlignItems.FlexStart).FlexShrink(0)
                .Children(
                    Ui.Mono(name, 11.5f, Azimuth.TextMuted).Width(180).FlexShrink(0),
                    Ui.Mono(value, 11.5f, Azimuth.TextDim).FlexShrink(1)));
        }
        scroll.AddChild(col);
        var box = Box.New().FlexGrow(1);
        box.AddChild(scroll);
        return box;
    }

    private List<System.Net.Cookie> CookiesFor(HttpResponseData response)
    {
        try
        {
            var uri = new Uri(response.FinalUrl);
            return Engine.Cookies.GetCookies(uri).Cast<System.Net.Cookie>().ToList();
        }
        catch (UriFormatException)
        {
            return [];
        }
    }

    private BoxElement BuildCookiesTable(HttpResponseData response)
    {
        var cookies = CookiesFor(response);
        if (cookies.Count == 0)
            return Flex.Column(gap: 0).FlexGrow(1)
                .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
                .Children(Text.New("no cookies for this host").FontSize(12f).TextColor(Azimuth.TextFaint));

        var col = Flex.Column(gap: 2).Padding(new Thickness(Azimuth.S2, Azimuth.S3, Azimuth.S3, Azimuth.S3));
        col.AddChild(Text.New("session only — the jar never serializes to the collection")
            .FontSize(10.5f).TextColor(Azimuth.TextFaint).FlexShrink(0));
        foreach (var cookie in cookies)
        {
            var flags = string.Join(" · ", new[]
            {
                cookie.HttpOnly ? "httponly" : null,
                cookie.Secure ? "secure" : null,
                cookie.Expires == default ? "session" : cookie.Expires.ToString("u"),
            }.Where(f => f != null));
            col.AddChild(Flex.Row(gap: Azimuth.S3).AlignItems(AlignItems.Center).FlexShrink(0)
                .Children(
                    Ui.Mono(cookie.Name, 11.5f, Azimuth.TextDim).Width(140).FlexShrink(0),
                    Ui.Mono(cookie.Value, 11.5f, Azimuth.TextMuted).FlexShrink(1),
                    Ui.Mono(flags, 10f, Azimuth.TextFaint).FlexShrink(0)));
        }
        var box = Box.New().FlexGrow(1);
        box.AddChild(col);
        return box;
    }

    /// <summary>The mini-waterfall: phase bars on a shared time axis. Phase
    /// colours borrow the method register's hues at full value — the two never
    /// appear together, so there is no collision (the sheet's note).</summary>
    private static BoxElement BuildTimeline(HttpResponseData response)
    {
        var t = response.Timings;
        var phases = new (string Label, TimeSpan Duration, Color Color)[]
        {
            ("DNS", t.Dns, Azimuth.MethodGet),
            ("TCP", t.Connect, Azimuth.MethodPost),
            ("TLS", t.Tls, Azimuth.MethodPut),
            ("TTFB", t.TimeToFirstByte - t.Dns - t.Connect - t.Tls, Azimuth.MethodPatch),
            ("Download", t.Download, Azimuth.MethodDelete),
        };
        double total = Math.Max(t.Total.TotalMilliseconds, 1);

        var col = Flex.Column(gap: Azimuth.S2).FlexGrow(1)
            .Padding(new Thickness(Azimuth.S3, Azimuth.S4, Azimuth.S3, Azimuth.S4));
        double startPct = 0;
        foreach (var (label, duration, color) in phases)
        {
            double ms = Math.Max(duration.TotalMilliseconds, 0);
            double widthPct = Math.Clamp(ms / total * 100, 0, 100);
            var row = Flex.Row(gap: Azimuth.S3).Height(20).FlexShrink(0).AlignItems(AlignItems.Center);
            row.AddChild(Ui.Mono(label, 10.5f, Azimuth.TextMuted).Width(64).FlexShrink(0));

            var track = Flex.Row(gap: 0).FlexGrow(1).Height(8).AlignItems(AlignItems.Stretch);
            if (startPct > 0) track.AddChild(Box.New().Width(Dimension.Percent((float)startPct)));
            var bar = Box.New().Width(Dimension.Percent((float)Math.Max(widthPct, 0.5))).CornerRadius(2f);
            bar.Background(color);
            track.AddChild(bar);
            row.AddChild(track);

            row.AddChild(Ui.Mono($"{ms:0} ms", 10.5f, Azimuth.TextDim).Width(64).FlexShrink(0));
            col.AddChild(row);
            startPct += widthPct;
        }

        col.AddChild(Box.New().Height(Azimuth.S2));
        col.AddChild(Ui.Mono(
            $"total {t.Total.TotalMilliseconds:0} ms · reused connection: {(t.ConnectionReused ? "yes" : "no")} · {t.HttpVersion}{(t.TlsProtocol is { } tls ? $" · {tls}" : "")}",
            10.5f, Azimuth.TextMuted).AutomationId("timeline-summary"));
        return col;
    }

    // ── Actions ──────────────────────────────────────────────────────────

    private static string HexStub(byte[] bytes)
    {
        var sb = new System.Text.StringBuilder();
        int rows = Math.Min(bytes.Length, 512) / 8 + (Math.Min(bytes.Length, 512) % 8 > 0 ? 1 : 0);
        for (int row = 0; row < rows; row++)
        {
            int start = row * 8;
            sb.Append($"{start:x8}  ");
            for (int i = 0; i < 8; i++)
                sb.Append(start + i < bytes.Length ? $"{bytes[start + i]:x2} " : "   ");
            sb.Append(' ');
            for (int i = 0; i < 8 && start + i < bytes.Length; i++)
            {
                byte b = bytes[start + i];
                sb.Append(b is >= 32 and < 127 ? (char)b : '.');
            }
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }

    private async void SaveBody(HttpResponseData response)
    {
        string suggested = "response" + (response.Body.Kind == BodyKind.Binary ? ".bin" : ".txt");
        var dest = await _fileDialogs.SaveFileAsync(suggested, _workspace?.Root);
        if (dest == null) return;
        try
        {
            if (response.Body.SpillPath is { } spill && File.Exists(spill))
                File.Copy(spill, dest, overwrite: true);
            else if (response.Body.Kind == BodyKind.Binary)
                await File.WriteAllBytesAsync(dest, response.Body.Preview);
            else
                await File.WriteAllTextAsync(dest, response.Body.Text);
            Flash($"Saved {Path.GetFileName(dest)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Flash($"Could not save: {e.Message}");
        }
    }

    private void OpenWithShell(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Flash($"Could not open: {e.Message}");
        }
    }
}
