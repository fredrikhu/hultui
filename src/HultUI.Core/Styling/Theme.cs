using HultUI.Core.Platform;
using HultUI.Core.Primitives;

namespace HultUI.Core.Styling;

/// <summary>
/// Root-level style defaults. Provides inherited text properties and semantic colors.
/// Swappable at runtime to toggle light/dark mode.
/// </summary>
public sealed class Theme
{
    // Inherited text defaults
    public string FontFamily { get; init; } = "sans-serif";
    public float FontSize { get; init; } = 16f;
    public FontWeight FontWeight { get; init; } = FontWeight.Regular;
    public Color TextColor { get; init; } = new(0, 0, 0);
    public TextDirection TextDirection { get; init; } = TextDirection.Ltr;
    public CursorType Cursor { get; init; } = CursorType.Default;

    // ──── Component styles ────
    //
    // These are facades over the same extension store a third-party control uses, so the
    // framework's own controls are not a privileged case with a mechanism nobody else can
    // reach. The property form stays because it reads better in an initializer and because
    // `new Theme { Button = ... }` is already written in three apps.

    public ButtonTheme Button { get => Get<ButtonTheme>(); init => Set(value); }
    public TextInputTheme TextInput { get => Get<TextInputTheme>(); init => Set(value); }
    public CheckboxTheme Checkbox { get => Get<CheckboxTheme>(); init => Set(value); }
    public SliderTheme Slider { get => Get<SliderTheme>(); init => Set(value); }
    public ToggleSwitchTheme ToggleSwitch { get => Get<ToggleSwitchTheme>(); init => Set(value); }
    public ProgressBarTheme ProgressBar { get => Get<ProgressBarTheme>(); init => Set(value); }
    public SpinnerTheme Spinner { get => Get<SpinnerTheme>(); init => Set(value); }
    public NumericUpDownTheme NumericUpDown { get => Get<NumericUpDownTheme>(); init => Set(value); }
    public SplitterTheme Splitter { get => Get<SplitterTheme>(); init => Set(value); }
    public ToastTheme Toast { get => Get<ToastTheme>(); init => Set(value); }
    public FocusVisualTheme FocusVisual { get => Get<FocusVisualTheme>(); init => Set(value); }
    public RadioButtonTheme RadioButton { get => Get<RadioButtonTheme>(); init => Set(value); }
    public TooltipTheme Tooltip { get => Get<TooltipTheme>(); init => Set(value); }
    public ContextMenuTheme ContextMenu { get => Get<ContextMenuTheme>(); init => Set(value); }
    public DropdownTheme Dropdown { get => Get<DropdownTheme>(); init => Set(value); }
    public CalendarTheme Calendar { get => Get<CalendarTheme>(); init => Set(value); }
    public TimeFieldTheme TimeField { get => Get<TimeFieldTheme>(); init => Set(value); }
    public FindBarTheme FindBar { get => Get<FindBarTheme>(); init => Set(value); }
    public FieldTheme Field { get => Get<FieldTheme>(); init => Set(value); }
    public KbdTheme Kbd { get => Get<KbdTheme>(); init => Set(value); }
    public CommandPaletteTheme CommandPalette { get => Get<CommandPaletteTheme>(); init => Set(value); }
    public MenuBarTheme MenuBar { get => Get<MenuBarTheme>(); init => Set(value); }
    public ExpanderTheme Expander { get => Get<ExpanderTheme>(); init => Set(value); }
    public PopoverTheme Popover { get => Get<PopoverTheme>(); init => Set(value); }
    public TableTheme Table { get => Get<TableTheme>(); init => Set(value); }
    public RichTextTheme RichText { get => Get<RichTextTheme>(); init => Set(value); }
    public SegmentedTheme Segmented { get => Get<SegmentedTheme>(); init => Set(value); }

    // Semantic colors
    public Color Background { get; init; } = Color.White;
    public Color Surface { get; init; } = new(248, 250, 252);       // slate-50
    public Color SurfaceVariant { get; init; } = new(241, 245, 249); // slate-100
    public Color Primary { get; init; } = new(79, 70, 229);          // indigo-600
    /// <summary>Text on <see cref="Primary"/>. When not set: white, or black where white does not
    /// read on it (<see cref="ColorContrast.TextOn"/>).</summary>
    public Color PrimaryText { get => _primaryText ?? Worked.PrimaryText; init => _primaryText = value; }
    /// <summary>Quieter text, icons and marks: placeholders, headers, hints, tabs.</summary>
    public Color Secondary { get; init; } = new(92, 107, 130);
    /// <summary>Text on <see cref="Secondary"/>. When not set: as <see cref="PrimaryText"/>.</summary>
    public Color SecondaryText { get => _secondaryText ?? Worked.SecondaryText; init => _secondaryText = value; }
    /// <summary>Hairlines that only decorate: dividers, and the edges of cards and popups. The
    /// outline that tells what a control is takes <see cref="ControlBorder"/>.</summary>
    public Color Border { get; init; } = new(226, 232, 240);         // slate-200
    /// <summary>
    /// The outline of a control that nothing else marks as one: a text field, a dropdown, a check
    /// box, a secondary button; and the unfilled part of a slider or a progress bar. When not set:
    /// <see cref="Border"/>, moved toward <see cref="Secondary"/> until it stands out from the
    /// theme's grounds (3 to 1, WCAG 1.4.11).
    /// </summary>
    public Color ControlBorder { get => _controlBorder ?? Worked.ControlBorder; init => _controlBorder = value; }
    public Color Danger { get; init; } = new(220, 38, 38);           // red-600
    /// <summary>Text on <see cref="Danger"/>. When not set: as <see cref="PrimaryText"/>.</summary>
    public Color DangerText { get => _dangerText ?? Worked.DangerText; init => _dangerText = value; }
    /// <summary>Text that acts: links, ghost buttons, the active tab. When not set:
    /// <see cref="Primary"/>, moved toward black or white until it reads as text on the theme's
    /// grounds (4.5 to 1, WCAG 1.4.3).</summary>
    public Color LinkColor { get => _linkColor ?? Worked.LinkColor; init => _linkColor = value; }
    /// <summary>Text that says what is wrong, or what an action destroys. When not set:
    /// <see cref="Danger"/>, made readable as <see cref="LinkColor"/> is.</summary>
    public Color ErrorColor { get => _errorColor ?? Worked.ErrorColor; init => _errorColor = value; }
    /// <summary>The ring around what the keyboard is on. When not set: blue, made to stand out from
    /// the theme's grounds as <see cref="ControlBorder"/> is.</summary>
    public Color FocusRing { get => _focusRing ?? Worked.FocusRing; init => _focusRing = value; }

    // Fills that lie under text, moved where the text would not read on them (ColorContrast.Under).

    /// <summary>Behind selected text: <see cref="Primary"/>, see-through, or a solid darker (on a light
    /// theme lighter) form of it where the text would not read on that.</summary>
    internal Color Selection => Worked.Selection;
    /// <summary>Behind the chosen row of the command palette, whose detail is <see cref="Secondary"/>.</summary>
    internal Color ChosenRow => Worked.ChosenRow;
    /// <summary>A scrollbar's thumb: <see cref="ControlBorder"/>, moved on until it also stands out from
    /// the bar's own track, which is all round it under the pointer.</summary>
    internal Color ScrollThumb => Worked.ScrollThumb;
    /// <summary>What a button with no fill is washed with under the pointer and pressed, at the
    /// strengths <see cref="ButtonTheme"/> says: its label's own colour.</summary>
    internal Color WashFor(Color label) =>
        label == TextColor ? Worked.TextWash : label == LinkColor ? Worked.LinkWash : label;

    private readonly Color? _primaryText, _secondaryText, _dangerText, _controlBorder, _linkColor, _errorColor, _focusRing;

    /// <summary>
    /// The colours the app did not set, worked out from those it did: once, since every themed element
    /// reads them in every style pass, and in one object, so a second thread sees all of them or none.
    /// </summary>
    private sealed class FromPalette
    {
        public readonly Color PrimaryText, SecondaryText, DangerText, ControlBorder, LinkColor, ErrorColor, FocusRing;
        public readonly Color Selection, ChosenRow, TextWash, LinkWash, ScrollThumb;

        public FromPalette(Theme t)
        {
            ReadOnlySpan<Color> grounds = [t.Ground(t.Background), t.Ground(t.Surface), t.Ground(t.SurfaceVariant)];
            PrimaryText = ColorContrast.TextOn(ColorContrast.Over(t.Primary, grounds[0]));
            SecondaryText = ColorContrast.TextOn(ColorContrast.Over(t.Secondary, grounds[0]));
            DangerText = ColorContrast.TextOn(ColorContrast.Over(t.Danger, grounds[0]));
            ControlBorder = ColorContrast.Readable(t.Border, ColorContrast.Over(t.Secondary, grounds[0]), ColorContrast.Graphic, grounds);
            LinkColor = ColorContrast.Readable(t.Primary, ColorContrast.Text, grounds);
            ErrorColor = ColorContrast.Readable(t.Danger, ColorContrast.Text, grounds);
            FocusRing = ColorContrast.Readable(new Color(59, 130, 246), ColorContrast.Graphic, grounds);   // blue-500

            var still = grounds[..2];   // what stands on a hovered row has no selection and no wash of its own
            // Laid over the page first: an app without outlines still has a thumb. The 0.05 is for the
            // renderer, which rounds each channel of the see-through track.
            ScrollThumb = ColorContrast.Readable(ColorContrast.Over(t._controlBorder ?? ControlBorder, grounds[0]), ColorContrast.Graphic + 0.05,
                [.. grounds, ColorContrast.Over(Elements.Scrollbar.DefaultTrack, still[0]), ColorContrast.Over(Elements.Scrollbar.DefaultTrack, still[1])]);
            Selection = ColorContrast.Under(t.TextColor, t.Primary with { A = 80 }, alone: true, still);
            ChosenRow = ColorContrast.Under(t.Secondary, ColorContrast.Under(t.TextColor, t.Primary with { A = 36 }, alone: false, grounds[1]), alone: false, grounds[1]);   // it has a ring
            // Not t.Button, which fills a cache: a second thread may be reading these colours.
            var button = t._overrides.GetValueOrDefault(typeof(ButtonTheme)) as ButtonTheme ?? new ButtonTheme();
            var link = t._linkColor ?? LinkColor;
            byte pressed = (byte)Math.Clamp(Math.Max(button.HoverTint, button.PressedTint) * 255f, 0f, 255f);
            TextWash = ColorContrast.Under(t.TextColor, t.TextColor with { A = pressed }, alone: false, still) with { A = 255 };
            LinkWash = ColorContrast.Under(link, link with { A = pressed }, alone: false, still) with { A = 255 };
        }
    }

    private FromPalette? _worked;
    private FromPalette Worked => _worked ??= new FromPalette(this);

    /// <summary>A see-through ground (a window with the desktop behind it) as it is over the side of
    /// the scale the text is not on.</summary>
    private Color Ground(Color c) =>
        ColorContrast.Over(c, ColorContrast.TextOn(TextColor));

    // ──── Extension store ────
    //
    // Two dictionaries rather than one: what the app said, and what CreateDefault produced.
    // Keeping them apart is what lets With() carry the overrides to a new theme while
    // dropping stale defaults, and what makes "did the app set this?" answerable.

    private readonly Dictionary<Type, object> _overrides;
    private Dictionary<Type, object>? _defaults;

    public Theme()
    {
        _overrides = [];
    }

    /// <summary>Copies everything but the materialized defaults, which are cheap to rebuild
    /// and would otherwise carry an answer computed for a different set of overrides.</summary>
    private Theme(Theme source)
    {
        _overrides = new Dictionary<Type, object>(source._overrides);

        FontFamily = source.FontFamily;
        FontSize = source.FontSize;
        FontWeight = source.FontWeight;
        TextColor = source.TextColor;
        TextDirection = source.TextDirection;
        Cursor = source.Cursor;

        Background = source.Background;
        Surface = source.Surface;
        SurfaceVariant = source.SurfaceVariant;
        Primary = source.Primary;
        _primaryText = source._primaryText;
        Secondary = source.Secondary;
        _secondaryText = source._secondaryText;
        Border = source.Border;
        Danger = source.Danger;
        _dangerText = source._dangerText;
        _controlBorder = source._controlBorder;
        _linkColor = source._linkColor;
        _errorColor = source._errorColor;
        _focusRing = source._focusRing;
    }

    /// <summary>
    /// This theme's values for <typeparamref name="T"/>: what the app set, or what
    /// <see cref="IThemeExtension{TSelf}.CreateDefault"/> produced, materialized once.
    ///
    /// <para>Called from <c>ApplyTheme</c>, so it runs for every themed element on every
    /// style pass — it is a dictionary lookup and stays one.</para>
    /// </summary>
    public T Get<T>() where T : class, IThemeExtension<T>
    {
        if (_overrides.TryGetValue(typeof(T), out var overridden))
            return (T)overridden;

        _defaults ??= [];
        if (_defaults.TryGetValue(typeof(T), out var cached))
            return (T)cached;

        // Materializing a default does not change what this theme means, so a shared
        // static (Theme.Light) can be filled in lazily without becoming observably mutable.
        var created = T.CreateDefault(this);
        _defaults[typeof(T)] = created;
        return created;
    }

    /// <summary>
    /// A copy of this theme with <typeparamref name="T"/> replaced. Used by apps at startup
    /// to impose their palette on a control they did not write:
    /// <c>app.Theme = Theme.Dark.With(new GaugeTheme { Fill = BrandRed });</c>
    ///
    /// <para>Returns a new theme rather than mutating. <see cref="Light"/> and
    /// <see cref="Dark"/> are shared process-wide, so mutating in place would leak one app's
    /// brand colour into every other consumer of that theme in the process — including a
    /// second window and the DevTools inspector.</para>
    /// </summary>
    public Theme With<T>(T extension) where T : class, IThemeExtension<T>
    {
        ArgumentNullException.ThrowIfNull(extension);
        var copy = new Theme(this);
        copy._overrides[typeof(T)] = extension;
        return copy;
    }

    /// <summary>Whether the app set this extension explicitly, rather than taking the
    /// default. Exposed for the inspector, which is more useful when it can say which.</summary>
    public bool IsOverridden<T>() where T : class, IThemeExtension<T> =>
        _overrides.ContainsKey(typeof(T));

    private void Set<T>(T value) where T : class, IThemeExtension<T> =>
        _overrides[typeof(T)] = value ?? throw new ArgumentNullException(nameof(value));

    /// <summary>
    /// Converts the theme's text properties to a ResolvedInheritedStyle
    /// for use as the root defaults in style resolution.
    /// </summary>
    public ResolvedInheritedStyle ToResolvedStyle() => new(
        FontFamily: FontFamily,
        FontSize: FontSize,
        FontWeight: FontWeight,
        TextColor: TextColor,
        TextDirection: TextDirection,
        Cursor: Cursor);

    public static Theme Light { get; } = new();

    public static Theme Dark { get; } = new()
    {
        TextColor = new Color(226, 232, 240),           // slate-200
        Background = new Color(15, 23, 42),              // slate-900
        Surface = new Color(30, 41, 59),                 // slate-800
        SurfaceVariant = new Color(51, 65, 85),          // slate-700
        Primary = new Color(94, 96, 234),                // indigo-500, as dark as white text needs
        Secondary = new Color(163, 177, 196),            // slate-400, as light as a hovered row needs
        SecondaryText = new Color(15, 23, 42),           // slate-900
        Border = new Color(51, 65, 85),                  // slate-700
        Danger = new Color(220, 38, 38),                 // red-600
        FocusRing = new Color(129, 140, 248),            // indigo-400
    };

    // ──── High contrast ────
    //
    // Every outline and divider is drawn in full, quieter text is not quieter, and text has 7 to 1 (WCAG's
    // AAA) on every ground. The accents are the ones Windows' own high-contrast themes long had, which is
    // what people who use one know.

    /// <summary><see cref="Light"/> for a user who asked for more contrast: black on white.</summary>
    public static Theme HighContrastLight { get; } = new()
    {
        SurfaceVariant = new Color(235, 235, 235),
        Surface = Color.White,
        Primary = new Color(55, 0, 110),
        Secondary = Color.Black,
        Border = Color.Black,
        ControlBorder = Color.Black,
        Danger = new Color(139, 0, 0),
        LinkColor = new Color(0, 0, 159),
        ErrorColor = new Color(139, 0, 0),
        FocusRing = new Color(0, 0, 159),
    };

    /// <summary><see cref="Dark"/> for a user who asked for more contrast: white on black.</summary>
    public static Theme HighContrastDark { get; } = new()
    {
        TextColor = Color.White,
        Background = Color.Black,
        Surface = Color.Black,
        SurfaceVariant = new Color(38, 38, 38),
        Primary = new Color(26, 235, 255),
        Secondary = Color.White,
        Border = Color.White,
        ControlBorder = Color.White,
        Danger = new Color(255, 158, 158),
        LinkColor = new Color(255, 255, 0),
        ErrorColor = new Color(255, 158, 158),
        FocusRing = new Color(255, 255, 0),
    };

    /// <summary>
    /// The built-in theme for what the desktop says, <c>Application.DesktopColorScheme</c> and
    /// <c>Application.DesktopContrast</c>: <see cref="Light"/> or <see cref="Dark"/>, or for a user who
    /// asked for more contrast <see cref="HighContrastLight"/>, <see cref="HighContrastDark"/> or, on
    /// Windows, one made from the colours of their contrast theme, whatever the scheme.
    /// </summary>
    /// <example><code>
    /// void Follow() => app.Theme = Theme.For(app.DesktopColorScheme, app.DesktopContrast);
    /// Follow();
    /// app.DesktopSettingsChanged += Follow;
    /// </code></example>
    public static Theme For(ColorScheme scheme, ContrastPreference contrast = default) =>
        !contrast.IsHigh ? scheme == ColorScheme.Dark ? Dark : Light
        : contrast.Colors is { } colors ? From(colors)
        : scheme == ColorScheme.Dark ? HighContrastDark : HighContrastLight;

    /// <summary>A theme with no colour of its own: the user's, as they are, and between two of them only
    /// the fill of what is under the pointer.</summary>
    private static Theme From(ContrastColors c) => new()
    {
        TextColor = c.Text,
        Background = c.Background,
        Surface = c.Background,
        SurfaceVariant = ColorContrast.Mix(c.Background, c.Text, Lifted),
        Primary = c.SelectedBackground,
        PrimaryText = c.SelectedText,
        Secondary = c.Text,
        SecondaryText = c.Background,
        Border = c.Text,
        ControlBorder = c.Text,
        // A contrast theme has no red. What is wrong or destroys something is said in words as well.
        Danger = c.SelectedBackground,
        DangerText = c.SelectedText,
        ErrorColor = c.Text,
        LinkColor = c.Hyperlink,
        // Not the colour of the text and the outlines, beside which it would not show.
        FocusRing = ColorContrast.Readable(c.SelectedBackground, ColorContrast.Graphic,
            c.Background, ColorContrast.Mix(c.Background, c.Text, Lifted)),
        Button = new ButtonTheme
        {
            Secondary = new ButtonStyle
            {
                Background = c.ButtonBackground,
                HoverBackground = ColorContrast.Mix(c.ButtonBackground, c.ButtonText, Lifted),
                PressedBackground = ColorContrast.Mix(c.ButtonBackground, c.ButtonText, 2 * Lifted),
                Border = c.ButtonText,
                Text = c.ButtonText,
            },
        },
    };

    private const double Lifted = 0.12;

    /// <summary>Whether the page is dark, so what is raised from it is lighter.</summary>
    internal bool IsDark => ColorContrast.TextOn(Ground(Background)) == Color.White;
}

public sealed class TooltipTheme : IThemeExtension<TooltipTheme>
{
    public Color Background { get; init; } = new(15, 23, 42);       // slate-900
    public Color TextColor { get; init; } = new(248, 250, 252);     // slate-50
    /// <summary>Outline of the bubble. Null draws none, which is what tooltips have always done.</summary>
    public Color? BorderColor { get; init; }
    public float BorderWidth { get; init; } = 1f;
    public float CornerRadius { get; init; } = 4f;
    public Thickness Padding { get; init; } = new(6, 10);
    public float FontSize { get; init; } = 13f;
    public float ShowDelay { get; init; } = 0.5f;
    public float Gap { get; init; } = 4f;

    /// <summary>A dark bubble on a light theme; on a dark one, which it would vanish on, the
    /// theme's raised fill and text.</summary>
    public static TooltipTheme CreateDefault(Theme theme) => theme.IsDark
        ? new() { Background = theme.SurfaceVariant, TextColor = theme.TextColor }
        : new();
}
