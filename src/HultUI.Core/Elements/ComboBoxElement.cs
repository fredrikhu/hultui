using System.Runtime.ExceptionServices;
using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// An editable combo box: a text field with a list under it. The list shows the field's
/// <see cref="History"/>, filtered by what is typed, or the completions its
/// <see cref="CompletionSource"/> found. The W3C combobox pattern: focus stays in the field, Up and
/// Down move through the open list, Enter takes the highlighted entry, and Escape closes the list.
/// Keys the open list does not use (and every key while it is closed, except the open keys and
/// Tab) bubble as they would from a TextInput.
/// </summary>
/// <remarks>It is the field itself, not a box holding one: <see cref="TextInputElement.Select"/>,
/// <see cref="TextInputElement.InsertText"/>, <see cref="TextInputElement.AtomicRuns"/>, the
/// clipboard, the input method and readers' text all work on it as on any TextInput.</remarks>
public class ComboBoxElement : TextInputElement, IWindowClaimant
{
    public ComboBoxElement()
    {
        Role = AccessibilityRole.ComboBox;
        AccessibleExpanded = false;
        OnOwn<KeyDownEvent>(OnComboKeyDown);
        OnOwn<PointerDownEvent>(OnComboPointerDown);
        OnOwn<ClickEvent>(OnComboTap);
        OnOwn<BlurEvent>(_ =>
        {
            Close();
            CancelCompletion();
        });
    }

    public static new ComboBoxElement New(string text = "", [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var combo = new ComboBoxElement { Text = text };
        combo.CursorPosition = text.Length;
        return combo.WithOrigin(file, line);
    }

    // ──── Properties ────

    /// <summary>Earlier values, newest first. Compared by reference: a new list re-filters an open
    /// history list.</summary>
    public IReadOnlyList<string> History
    {
        get => _history;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_history, value)) return;
            bool slot = ShowsSlot;
            _history = value;
            SlotMayHaveChanged(slot);
            if (_open == ComboListKind.History) RefilterHistory();
        }
    }
    private IReadOnlyList<string> _history = [];

    /// <summary>How the history list matches what is typed (case-insensitive). The list is
    /// unfiltered while the field is empty or wholly selected.</summary>
    public ComboFilter HistoryFilter { get; set; } = ComboFilter.Contains;

    /// <summary>Keys that open (and close) the history list. Alt+Down and F4 by default.</summary>
    public IReadOnlyList<KeyChord> OpenKeys { get; set; } = DefaultOpenKeys;

    public static IReadOnlyList<KeyChord> DefaultOpenKeys { get; } =
        [new KeyChord(KeyCode.Down, KeyModifiers.Alt), new KeyChord(KeyCode.F4)];

    /// <summary>
    /// Finds completions for the text and caret. Awaited on the UI thread; the combo never starts
    /// a thread or a pool task, so the source decides where its work runs. The token is
    /// cancelled when the text changes, on Escape, on blur, when another request starts and when
    /// the field leaves the window (a rebuild that drops it, <c>SetRoot</c>, its overlay's or its
    /// window's close); a source that does not watch the token is then no longer waited for. An
    /// exception other than cancellation counts as no completions and is passed to
    /// <see cref="CompletionFailed"/>.
    /// </summary>
    public Func<CompletionRequest, CancellationToken, Task<CompletionResult>>? CompletionSource
    {
        get => _source;
        set
        {
            if (ReferenceEquals(_source, value)) return;
            bool slot = ShowsSlot;
            _source = value;
            SlotMayHaveChanged(slot);
        }
    }
    private Func<CompletionRequest, CancellationToken, Task<CompletionResult>>? _source;

    /// <summary>Whether Tab completes (when the caret is at the end of a non-empty value with no
    /// selection). False leaves Tab to focus traversal; <see cref="CompleteAsync"/> still works.</summary>
    public bool TabCompletes { get; set; } = true;

    /// <summary>How long a completion may run before the field shows a busy indicator.</summary>
    public TimeSpan BusyDelay { get; set; } = TimeSpan.FromMilliseconds(350);

    /// <summary>Told the exception a <see cref="CompletionSource"/> threw (other than a
    /// cancellation); the request ends as no completions.</summary>
    public Action<Exception>? CompletionFailed { get; set; }

    /// <summary>Whether the field draws a drop button that opens the history (shown only while
    /// <see cref="History"/> is not empty).</summary>
    public bool ShowsDropButton
    {
        get => _showsDropButton;
        set
        {
            if (_showsDropButton == value) return;
            bool slot = ShowsSlot;
            _showsDropButton = value;
            SlotMayHaveChanged(slot);
            MarkPaintDirty();
        }
    }
    private bool _showsDropButton = true;
    // A finger's press on the chevron, kept for its tap.
    private bool _chevronTap;

    /// <summary>The most rows the list shows before it scrolls.</summary>
    public int MaxVisibleRows { get; set; } = 10;

    /// <summary>Which list is open: none, the history or the completions.</summary>
    public ComboListKind OpenList => _open;
    public bool IsOpen => _open != ComboListKind.None;
    /// <summary>Whether a completion request is pending.</summary>
    public bool IsCompleting => _requesting;
    /// <summary>Whether the pending request has run longer than <see cref="BusyDelay"/>.</summary>
    public bool IsBusy => _busy;
    /// <summary>The highlighted row of the open list; -1 when it is closed.</summary>
    public int HighlightedIndex => _highlight;

    /// <summary>What accepting the highlighted entry inserts: the history entry, or the
    /// completion's text. Null when nothing is highlighted.</summary>
    public string? HighlightedText => _highlight < 0 ? null
        : _open == ComboListKind.History ? _historyRows[_highlight]
        : _open == ComboListKind.Completions ? _listAnswer!.Items[_highlight].Text
        : null;

    // ──── The trailing slot ────

    private bool ShowsButton => _showsDropButton && _history.Count > 0;
    private bool ShowsSlot => _source is not null || ShowsButton;

    /// <summary>One font size wide while there is a drop button or a source to show busy for.</summary>
    internal override float TrailingReserve => ShowsSlot ? ResolvedInherited.FontSize : 0f;

    private void SlotMayHaveChanged(bool before)
    {
        if (before != ShowsSlot) MarkLayoutDirty();
    }

    private ChevronShape _chevronShape = ChevronShape.Triangle;
    private Color _chevronColor;
    private float _chevronStroke = 1f;
    private float _popupGap = 2f;
    private Color _ringColor;
    private int _ringDots = 8;
    private float _ringPeriod = 1f;
    private float _ringTail = 0.15f;

    protected internal override void ApplyTheme(Theme theme)
    {
        base.ApplyTheme(theme);
        var dt = theme.Dropdown;
        _chevronShape = dt.ChevronShape;
        _chevronColor = dt.ChevronColor;
        _chevronStroke = dt.ChevronStrokeWidth;
        _popupGap = dt.PopupGap;
        var st = theme.Spinner;
        _ringColor = st.Color ?? theme.Primary;
        _ringDots = st.DotCount;
        _ringPeriod = st.PeriodSeconds;
        _ringTail = st.TailAlpha;
    }

    public override void Render(IRenderContext ctx)
    {
        base.Render(ctx);
        float reserve = TrailingReserve;
        if (reserve <= 0) return;
        var content = Layout.AbsoluteContentBox;
        var slot = FromStart(content, new Rect(Math.Max(content.X, content.Right - reserve), content.Y, reserve, content.Height));
        if (_busy)
            SpinnerRingPainter.Draw(ctx, slot.X + slot.Width / 2, slot.Y + slot.Height / 2,
                reserve * 0.8f, _ringColor, _ringDots, _ringPhase, _ringTail, _ringPulsing);
        else if (ShowsButton)
        {
            var style = ResolvedInherited with { TextColor = _chevronColor };
            ChevronPainter.Draw(ctx, _chevronShape, slot, _chevronColor, _chevronStroke, style, style.FontSize);
        }
    }

    private void OnComboPointerDown(PointerDownEvent evt)
    {
        _chevronTap = false;
        if (evt.Button != 0 || !OnTrailingSlot(evt)) return;
        // A finger opens the list at its tap, so a scroll that starts on the chevron leaves it shut
        // (SOFT-KEYBOARD.md §15).
        if (evt.PointerType == PointerType.Touch)
        {
            _chevronTap = true;
            return;
        }
        ToggleFromChevron();
    }

    private void OnComboTap(ClickEvent evt)
    {
        if (evt.PointerType != PointerType.Touch || !_chevronTap) return;
        _chevronTap = false;
        ToggleFromChevron();
    }

    private void ToggleFromChevron()
    {
        // A press on the field while its list is open is taken by the overlay host, which closes
        // the list (the anchored overlay's rule), so this only ever opens.
        if (IsOpen) Close();
        else OpenHistory();
    }

    // ──── Keys ────

    private void OnComboKeyDown(KeyDownEvent e)
    {
        if (!IsFocused || ReadOnly || IsComposing || e.IsComposing) return;

        bool openKey = false;
        foreach (var chord in OpenKeys)
            if (chord.Matches(e)) { openKey = true; break; }

        if (_open == ComboListKind.None)
        {
            if (openKey)
            {
                OpenHistory();
                e.StopPropagation = true;
            }
            else if (e.Key == KeyCode.Tab && e.Modifiers == KeyModifiers.None)
                TabComplete(e);
            else if (e.Key == KeyCode.Escape)
                CancelCompletion();   // and the key goes on: one Escape leaves the wait and the app's state
            return;
        }

        bool bare = e.Modifiers == KeyModifiers.None;
        int count = RowCount;
        switch (e.Key)
        {
            case var _ when openKey:
            case KeyCode.Escape:
                CancelCompletion();
                Close();
                break;
            case KeyCode.Down when bare:
                SetHighlight((_highlight + 1) % count);
                break;
            case KeyCode.Up when bare:
                SetHighlight((_highlight - 1 + count) % count);
                break;
            case KeyCode.PageDown when bare:
                SetHighlight(Math.Min(count - 1, _highlight + Math.Max(1, MaxVisibleRows - 1)));
                break;
            case KeyCode.PageUp when bare:
                SetHighlight(Math.Max(0, _highlight - Math.Max(1, MaxVisibleRows - 1)));
                break;
            case KeyCode.Enter when bare:
            case KeyCode.Tab when bare:
                AcceptHighlighted();
                break;
            default:
                return;
        }
        e.StopPropagation = true;
    }

    // ──── Completion ────

    private CancellationTokenSource? _cts;
    private int _version;
    private bool _requesting;
    // The window asked to say when the field leaves it while a request is pending.
    private IWindowClaimHost? _goneHost;
    private Task? _pendingTask;
    private string? _pendingText;
    private int _pendingCaret;

    // The answer for one text and caret, kept until they change. Compared by value: a rebuild hands
    // the field an equal string that is a new object.
    private CompletionResult? _known;
    private string? _knownText;
    private int _knownCaret;

    // What a Tab that met several items left: the next Tab on it opens the list.
    private CompletionResult? _left;
    private string? _leftText;
    private int _leftCaret;

    private TweenHandle _busyDelay;
    private TweenHandle _ring;
    private bool _busy;
    private float _ringPhase;
    private bool _ringPulsing;

    private void TabComplete(KeyDownEvent e)
    {
        if (!TabCompletes || _source is null || HasSelection || Text.Length == 0 || CursorPosition != Text.Length) return;
        if (_requesting) return;    // pending: Tab moves on, and the blur cancels it
        var pending = CompleteAsync();
        if (pending.IsCompleted && KnownNothingFor(Text, CursorPosition)) return;   // Tab moves on
        e.StopPropagation = true;
    }

    /// <summary>Whether the kept answer for this text and caret changes nothing: no items, or one
    /// that is already there (else Tab would stay in the field for good).</summary>
    private bool KnownNothingFor(string text, int caret)
    {
        if (_known is not { } known || _knownText != text || _knownCaret != caret) return false;
        if (known.Items.Count == 0) return true;
        int start = Math.Clamp(known.ReplaceStart, 0, caret);
        return known.Items.Count == 1 && text.AsSpan(start, caret - start).SequenceEqual(known.Items[0].Text);
    }

    /// <summary>
    /// What Tab does: opens the completion list when the last completion left this text and caret
    /// with several items, applies an answer already known for them, or asks
    /// <see cref="CompletionSource"/>. One item replaces the range it was made for; several put
    /// their longest common prefix in it, when that is longer. The task ends when the answer is in
    /// (at once when it was known); called again while a request for the same text and caret is
    /// pending, it returns that request's task.
    /// </summary>
    public Task CompleteAsync()
    {
        if (_source is null || !TakesEdits) return Task.CompletedTask;
        string text = Text;
        int caret = CursorPosition;
        if (_left is { } left && _leftText == text && _leftCaret == caret)
        {
            OpenCompletions(left, text, caret);
            return Task.CompletedTask;
        }
        if (_known is { } known && _knownText == text && _knownCaret == caret)
        {
            Apply(known, caret);
            return Task.CompletedTask;
        }
        if (_requesting && _pendingTask is { } pending && _pendingText == text && _pendingCaret == caret)
            return pending;

        var task = RequestAsync(text, caret);
        // Still pending, and not a newer request started from inside this one (a TextChanged handler).
        if (_requesting && _pendingTask is null) _pendingTask = task;
        return task;
    }

    private async Task RequestAsync(string text, int caret)
    {
        CancelCompletion();
        var cts = _cts = new CancellationTokenSource();
        int version = _version;
        _requesting = true;
        _pendingText = text;
        _pendingCaret = caret;
        StartBusyDelay();

        CompletionResult result;
        Task<CompletionResult>? asked = null;
        try
        {
            asked = _source!(new CompletionRequest(text, caret), cts.Token);
            if (!asked.IsCompleted && version == _version) TellWhenGone();
            // Waited for with the token: once the request is cancelled, a source that ignores the
            // token no longer holds the field, and with it its tree, for as long as it takes.
            result = await asked.WaitAsync(cts.Token) ?? CompletionResult.Empty;
        }
        catch (OperationCanceledException)
        {
            // What the source still ends in is nobody's now; a fault is seen, as the await saw it.
            if (asked is { IsCompleted: false }) ObserveFault(asked);
            if (version == _version) EndRequest();
            return;
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            EndRequest();
            Remember(CompletionResult.Empty, text, caret);
            CompletionFailed?.Invoke(ex);
            return;
        }

        if (version != _version) return;
        EndRequest();
        if (Text != text || CursorPosition != caret) return;
        // An input method's preedit is what is being typed; the answer would cancel it.
        if (IsComposing) { Remember(result, text, caret); return; }
        Remember(result, text, caret);
        try
        {
            Apply(result, caret);
        }
        catch (Exception ex) when (SynchronizationContext.Current is { } context)
        {
            // Thrown by the app's TextChanged (or its AtomicRuns): Tab drops the task, so it is
            // rethrown on the UI thread, as from a typed edit, rather than lost in it.
            var thrown = ExceptionDispatchInfo.Capture(ex);
            context.Post(static t => ((ExceptionDispatchInfo)t!).Throw(), thrown);
        }
    }

    private void Remember(CompletionResult result, string text, int caret)
    {
        _known = result;
        _knownText = text;
        _knownCaret = caret;
    }

    private void Apply(CompletionResult result, int caret)
    {
        var items = result.Items;
        if (items.Count == 0) return;
        int start = Math.Clamp(result.ReplaceStart, 0, caret);
        if (items.Count == 1)
        {
            if (!Text.AsSpan(start, caret - start).SequenceEqual(items[0].Text))
                ReplaceRange(start, caret, items[0].Text);
            return;
        }
        string prefix = items[0].Text;
        for (int i = 1; i < items.Count && prefix.Length > 0; i++)
        {
            string t = items[i].Text;
            int n = 0;
            while (n < prefix.Length && n < t.Length && prefix[n] == t[n]) n++;
            prefix = prefix[..n];
        }
        if (prefix.Length > caret - start) ReplaceRange(start, caret, prefix);
        _left = result with { ReplaceStart = start };
        _leftText = Text;
        _leftCaret = CursorPosition;
    }

    /// <summary>One undo step that raises TextChanged, as typing does.</summary>
    private void ReplaceRange(int start, int end, string text)
    {
        Select(start, end);
        InsertText(text);
    }

    /// <summary>Cancels a pending completion request: its token is cancelled and its answer, if
    /// one still comes, is ignored and not waited for.</summary>
    public void CancelCompletion()
    {
        if (!_requesting) return;
        _version++;
        _cts?.Cancel();
        EndRequest();
    }

    private void EndRequest()
    {
        _requesting = false;
        _pendingTask = null;
        _cts = null;   // not disposed: a source may still hold its token
        _busyDelay.Cancel();
        _ring.Cancel();
        if (_goneHost is { } host)
        {
            _goneHost = null;
            host.TellWhenGone(this, false);
        }
        if (_busy)
        {
            _busy = false;
            MarkPaintDirty();
        }
    }

    /// <summary>
    /// Asks the window showing the field to say when it leaves by an exit that unmounts nothing and,
    /// with the focus elsewhere, blurs nothing: <c>SetRoot</c>, an overlay's close, the window's close.
    /// The field's tree stays alive after each (a replaced root can be set again), so nothing else
    /// would end the request: its busy ring went on waking the loop every frame until the source
    /// answered, and for one that never does, it and the tree were kept for good.
    /// </summary>
    private void TellWhenGone()
    {
        if (_goneHost is not null || RootHost is not IWindowClaimHost host) return;
        _goneHost = host;
        host.TellWhenGone(this, true);
    }

    /// <summary>The window no longer shows the field: a pending request ends, as on a blur.</summary>
    void IWindowClaimant.LeftWindow()
    {
        _goneHost = null;   // the window has let go of it already
        CancelCompletion();
    }

    /// <summary>Sees a fault of a source's task that is no longer awaited, so that it does not
    /// surface as an unobserved task exception.</summary>
    internal static void ObserveFault(Task task) =>
        task.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private void StartBusyDelay()
    {
        _busyDelay.Cancel();
        _busyDelay = Animate.After((float)BusyDelay.TotalSeconds, OnBusyDelayElapsed);
    }

    private void OnBusyDelayElapsed()
    {
        if (!_requesting || _busy) return;
        // No window shows the field and none said so (a host that does not tell): no ring for nobody,
        // whose loop wakes the app every frame, and the request ends.
        if (!IsHosted)
        {
            CancelCompletion();
            return;
        }
        _busy = true;
        _ringPhase = 0f;
        TurnRing();
        MarkPaintDirty();
    }

    private void TurnRing()
    {
        _ring.Cancel();
        _ringPulsing = Animate.ReducedMotion;
        _ring = Animate.Value(0f, 1f, v =>
            {
                if (!IsHosted) { CancelCompletion(); return; }   // docs/ANIMATIONS.md: check every tick
                if (_ringPulsing != Animate.ReducedMotion) { TurnRing(); v = 0f; }
                _ringPhase = v;
                MarkPaintDirty();
            })
            .Duration(_ringPulsing ? BusyPulse.Seconds : _ringPeriod > 0 ? _ringPeriod : 1f)
            .Ease(Easing.Linear)
            .Loop()
            .Start();
    }

    private protected override void OnTakesEditsChanged()
    {
        base.OnTakesEditsChanged();
        if (TakesEdits) return;
        CancelCompletion();
        Close();
    }

    internal override void OnValueChanged()
    {
        CancelCompletion();
        if (_open == ComboListKind.Completions) Close();
        else if (_open == ComboListKind.History) RefilterHistory();
    }

    protected override void OnUnmounted()
    {
        base.OnUnmounted();
        CancelCompletion();
    }

    // ──── The list ────

    private ComboListKind _open;
    private int _highlight = -1;
    private ComboListElement? _list;
    private OverlayHandle _handle;
    private IOverlayHost? _host;
    private Point _lastAt;
    private bool _closing;
    private List<string> _historyRows = [];
    private CompletionResult? _listAnswer;
    private string? _listText;
    private int _listCaret;

    private int RowCount => _open == ComboListKind.History ? _historyRows.Count
        : _open == ComboListKind.Completions ? _listAnswer!.Items.Count
        : 0;

    /// <summary>The list as the tests see it.</summary>
    internal ComboListElement? ListElement => _list;

    /// <summary>
    /// Opens the history list, filtered by <see cref="HistoryFilter"/> against the value, with the
    /// first entry highlighted. An empty or wholly selected value shows every entry. Returns false,
    /// and opens nothing, when no entry matches or the field is read-only or disabled.
    /// </summary>
    public bool OpenHistory()
    {
        if (!TakesEdits) return false;
        var rows = FilterHistory();
        if (rows.Count == 0) return false;
        _historyRows = rows;
        return Show(ComboListKind.History);
    }

    private void RefilterHistory()
    {
        var rows = FilterHistory();
        if (rows.Count == 0)
        {
            Close();
            return;
        }
        // The highlighted entry stays highlighted while it is still listed (a rebuild that hands
        // over an equal list, a keystroke that keeps it); otherwise the first row is.
        string? keep = HighlightedText;
        _historyRows = rows;
        Show(ComboListKind.History, keep);
    }

    private List<string> FilterHistory()
    {
        string text = Text;
        bool all = text.Length == 0 || HistoryFilter == ComboFilter.None
            || (SelectionStart == 0 && SelectionEnd == text.Length);
        var rows = new List<string>(all ? _history.Count : 0);
        foreach (var entry in _history)
        {
            if (all
                || (HistoryFilter == ComboFilter.StartsWith && entry.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                || (HistoryFilter == ComboFilter.Contains && entry.Contains(text, StringComparison.OrdinalIgnoreCase)))
                rows.Add(entry);
        }
        return rows;
    }

    private void OpenCompletions(CompletionResult answer, string text, int caret)
    {
        _listAnswer = answer;
        _listText = text;
        _listCaret = caret;
        Show(ComboListKind.Completions);
    }

    private bool Show(ComboListKind kind, string? keep = null)
    {
        if (_list is null)
        {
            if (OverlayHost is not { } host) return false;
            _host = host;
            _closing = false;
            _list = new ComboListElement(this, host.ActiveTheme?.ContextMenu ?? new ContextMenuTheme(), host.ActiveTheme);
            _handle = host.ShowAnchoredOverlay(_list, this, Place, dismissOnOutsideClick: true, onDismissed: OnListDismissed);
        }
        _open = kind;
        var rows = new (string Label, string? Detail)[RowCount];
        for (int i = 0; i < rows.Length; i++)
            rows[i] = kind == ComboListKind.History
                ? (_historyRows[i], null)
                : (_listAnswer!.Items[i].Label ?? _listAnswer.Items[i].Text, _listAnswer.Items[i].Detail);
        _list.SetRows(rows, Layout.Width, MaxVisibleRows);
        AccessibleExpanded = true;
        int kept = keep is null ? -1 : _historyRows.IndexOf(keep);
        if (kept >= 0)
        {
            _highlight = kept;
            _list.SetHighlight(kept);   // the same entry: nothing new to announce
        }
        else
        {
            _highlight = -1;
            SetHighlight(0);
        }
        MarkPaintDirty();
        return true;
    }

    /// <summary>Asked by the host every frame the list is open: under the field, or above it when
    /// there is more room there.</summary>
    private Point Place(Size size, Size window)
    {
        if (!IsHosted)
        {
            // The field went with a rebuild. Closing here would change the window's overlays while
            // it is drawing them, so it waits for the frame to finish, as a popover does.
            if (!_closing && _host is { } host)
            {
                _closing = true;
                host.RequestPostFrameCallback(Close);
            }
            return _lastAt;
        }
        _list?.RoomIsNow(RoomForList(window.Height));
        var (at, _) = Popover.Position(WindowBorderBox, size, window, PopoverPlacement.Below, PopoverAlignment.Start, _popupGap, PopupFit.Margin, IsRightToLeft);
        return _lastAt = at;
    }

    /// <summary>The room for the list under the field or above it, whichever is more, clear of the
    /// window's edge.</summary>
    internal float RoomForList(float windowHeight) =>
        IsHosted ? Math.Max(0f, PopupPlace.Room(WindowBorderBox, windowHeight, _popupGap) - PopupFit.Margin) : windowHeight;

    private void SetHighlight(int index)
    {
        if (_list is null || index == _highlight || index < 0 || index >= RowCount) return;
        _highlight = index;
        _list.SetHighlight(index);
        if (AccessibilityClients.Active) Announce(_list.LabelAt(index));
    }

    /// <summary>The pointer is over a row of the open list.</summary>
    internal void HighlightFromPointer(int index) => SetHighlight(index);

    /// <summary>A row of the open list was clicked.</summary>
    internal void AcceptFromPointer(int index)
    {
        SetHighlight(index);
        AcceptHighlighted();
    }

    /// <summary>
    /// Takes the highlighted entry and closes the list. A history entry replaces the whole value
    /// with the caret at its end; a completion replaces the range its answer was made for, unless
    /// the caret has moved since, when the list just closes. Neither submits anything. Returns
    /// false when nothing is highlighted.
    /// </summary>
    public bool AcceptHighlighted()
    {
        if (_highlight < 0 || _open == ComboListKind.None) return false;
        if (_open == ComboListKind.History)
        {
            string entry = _historyRows[_highlight];
            Close();
            ReplaceRange(0, Text.Length, entry);
            return true;
        }
        var answer = _listAnswer!;
        var item = answer.Items[_highlight];
        bool moved = Text != _listText || CursorPosition != _listCaret;
        int caret = _listCaret;
        Close();
        if (!moved) ReplaceRange(Math.Clamp(answer.ReplaceStart, 0, caret), caret, item.Text);
        return true;
    }

    /// <summary>Closes the open list, if any.</summary>
    public void Close()
    {
        _closing = false;
        if (_list is null) return;
        var handle = _handle;
        ForgetList();
        _host?.CloseOverlay(handle);
    }

    /// <summary>The host closed the list on an outside press (or the window lost the foreground):
    /// the bookkeeping only, as the overlay is already gone.</summary>
    private void OnListDismissed() => ForgetList();

    private void ForgetList()
    {
        _handle = default;
        _list = null;
        _open = ComboListKind.None;
        _highlight = -1;
        _historyRows = [];
        _listAnswer = null;
        _listText = null;
        AccessibleExpanded = false;
        MarkPaintDirty();
    }

    /// <summary>What a reader's Expand and Collapse do: open the history, or close the list.</summary>
    internal void SetOpenFromAssistiveTool(bool open)
    {
        if (open) OpenHistory();
        else Close();
    }

    // ──── Patching ────

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is ComboBoxElement c)
        {
            History = c.History;
            HistoryFilter = c.HistoryFilter;
            OpenKeys = c.OpenKeys;
            CompletionSource = c.CompletionSource;
            TabCompletes = c.TabCompletes;
            BusyDelay = c.BusyDelay;
            CompletionFailed = c.CompletionFailed;
            ShowsDropButton = c.ShowsDropButton;
            MaxVisibleRows = c.MaxVisibleRows;
        }
        // The fresh build is always closed; the live field may not be.
        AccessibleExpanded = IsOpen;
    }
}
