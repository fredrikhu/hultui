using HultUI.Core.Widgets;

namespace HultUI.Headless;

/// <summary>
/// Home-screen widgets for a headless session (docs/design/WIDGETS.md §7): <c>Widgets.Update</c> and
/// <c>Widgets.RequestPin</c> are recorded, and the test presses a widget's parts as the launcher would.
/// <see cref="Map{T}"/> shows what Android would get for a content, without a device.
/// </summary>
/// <remarks>
/// <para><b>One at a time.</b> <c>Widgets</c> is static, so this replaces its platform until disposed:
/// make it before the app subscribes to <c>Widgets.Pressed</c> and <c>Widgets.Opened</c>, and keep the
/// tests that use it out of parallel runs (an xUnit collection with parallelization off).</para>
/// </remarks>
public sealed class HeadlessWidgets : IDisposable
{
    private static readonly Lock s_active = new();
    private static HeadlessWidgets? s_current;

    private readonly Lock _gate = new();
    private readonly List<Type> _updates = [];
    private readonly List<Type> _pins = [];
    private readonly Platform _platform;
    private readonly WidgetPresses _presses;
    private readonly IWidgetPlatform? _previousPlatform;
    private readonly WidgetPresses _previousPresses;
    private bool _disposed;

    /// <summary>Widgets whose presses are raised on <paramref name="session"/>'s UI thread.</summary>
    /// <exception cref="InvalidOperationException">Another one is in use.</exception>
    public HeadlessWidgets(HeadlessSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        lock (s_active)
        {
            if (s_current is not null)
                throw new InvalidOperationException("One HeadlessWidgets at a time: Widgets is static. Dispose the other first, and keep widget tests out of parallel runs.");
            s_current = this;
        }
        _platform = new Platform(this);
        _presses = new WidgetPresses(() => session.Application);
        _previousPlatform = Widgets.UsePlatform(_platform);
        _previousPresses = Widgets.UsePresses(_presses);
    }

    /// <summary>The contents <c>Widgets.Update</c> was called for, in order.</summary>
    public IReadOnlyList<Type> Updates
    {
        get
        {
            lock (_gate) return [.. _updates];
        }
    }

    /// <summary>The contents <c>Widgets.RequestPin</c> was called for, in order.</summary>
    public IReadOnlyList<Type> PinRequests
    {
        get
        {
            lock (_gate) return [.. _pins];
        }
    }

    /// <summary>What <c>Widgets.RequestPin</c> returns: whether the launcher can place widgets.</summary>
    public bool CanPin { get; set; } = true;

    /// <summary>How many presses wait for a <c>Widgets.Pressed</c> handler.</summary>
    public int HeldPresses => _presses.Pressed.HeldCount;

    /// <summary>How many taps that opened the app wait for a <c>Widgets.Opened</c> handler.</summary>
    public int HeldOpens => _presses.Opened.HeldCount;

    /// <summary>A background action pressed with the app running: <c>Widgets.Pressed</c> on the session's
    /// UI thread at its next frame, or held until a handler subscribes.</summary>
    public void Press(WidgetPress press)
    {
        ArgumentNullException.ThrowIfNull(press);
        Widgets.OnPressed(press);
    }

    /// <summary>A tap that opened the app: <c>Widgets.Opened</c> on the session's UI thread at its next
    /// frame, or held until a handler subscribes.</summary>
    public void Open(WidgetPress press)
    {
        ArgumentNullException.ThrowIfNull(press);
        Widgets.OnOpened(press);
    }

    /// <summary>
    /// What Android would get for <typeparamref name="T"/> at <paramref name="size"/> on Android
    /// <paramref name="androidLevel"/>: HultUI's root, with the content's tree for that size mapped
    /// under it. Throws as the device would refuse: a tree nested too deep, or sizes that break the rules.
    /// </summary>
    /// <exception cref="ArgumentException">The tree or the sizes break a rule; the message says which.</exception>
    public static HeadlessWidgetView Map<T>(WidgetSize size, int androidLevel = 35) where T : WidgetContent, new()
    {
        var content = new T();
        WidgetMapper.CheckSizes(content.Sizes, typeof(T).Name);
        return HeadlessWidgetView.From(WidgetMapper.Map(content.Build(size), androidLevel, typeof(T).Name));
    }

    /// <summary>Puts <c>Widgets</c> back as it was: its platform, and where presses go. Presses still
    /// held are dropped.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        Widgets.UsePlatform(_previousPlatform);
        Widgets.UsePresses(_previousPresses);
        _presses.Pressed.ClearHeld();
        _presses.Opened.ClearHeld();
        lock (s_active) s_current = null;
    }

    private sealed class Platform(HeadlessWidgets owner) : IWidgetPlatform
    {
        public void Update(Type content, Func<WidgetContent> make)
        {
            lock (owner._gate) owner._updates.Add(content);
        }

        public bool RequestPin(Type content)
        {
            lock (owner._gate) owner._pins.Add(content);
            return owner.CanPin;
        }
    }
}

/// <summary>
/// One of the views Android would show for a widget (<see cref="HeadlessWidgets.Map{T}"/>): HultUI's
/// layout for the part, the calls made on it as text (<c>Text { Value = Today }</c>), and its children.
/// </summary>
/// <param name="Layout">HultUI's layout: <c>hultui_widget_text_title_onsurface</c>.</param>
/// <param name="Calls">The calls, in order, as text.</param>
/// <param name="Children">The views added to it, in order.</param>
public sealed record HeadlessWidgetView(string Layout, IReadOnlyList<string> Calls, IReadOnlyList<HeadlessWidgetView> Children)
{
    /// <summary>Every text, label and description in the tree, depth first: what the widget says.</summary>
    public IEnumerable<string> Texts => All().SelectMany(v => v._texts);

    /// <summary>The views nested under this one, this one counted.</summary>
    public int Depth => 1 + (Children.Count == 0 ? 0 : Children.Max(c => c.Depth));

    private IReadOnlyList<string> _texts = [];

    /// <summary>Every view, this one first, depth first.</summary>
    public IEnumerable<HeadlessWidgetView> All() => Children.SelectMany(c => c.All()).Prepend(this);

    internal static HeadlessWidgetView From(MappedView view) =>
        new(view.Layout, [.. view.Calls.Select(Describe)], [.. view.Children.Select(From)])
        {
            _texts = [.. view.Calls.Select(c => c switch
            {
                WidgetCall.Text t => t.Value,
                WidgetCall.Description d => d.Value,
                _ => null,
            }).OfType<string>()],
        };

    // A record's own text, except an image's bytes.
    private static string Describe(WidgetCall call) => call switch
    {
        WidgetCall.Image i => $"Image {{ Size = {i.Size}, Bytes = {i.Source.Encoded.Length} }}",
        WidgetCall.Click c => $"Click {{ Action = {(c.Action.OpensApp ? "Open" : "Background")}({c.Action.Name}{(c.Action.Argument is { } a ? ", " + a : "")}){(c.CheckedAfter is { } after ? $", CheckedAfter = {after}" : "")} }}",
        WidgetCall.CheckedChange c => $"CheckedChange {{ Action = Background({c.Action.Name}{(c.Action.Argument is { } a ? ", " + a : "")}) }}",
        _ => call.ToString(),
    };
}
