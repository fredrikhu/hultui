using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace Aperture.Theme;

/// <summary>
/// The <b>Halide</b> design system — Aperture's look. Sibling to Nocturne (Vesper), the
/// Junction register and Azimuth (Meridian): same skeleton, its own personality. Where
/// those three are workbenches — cool, dense, mono-first — this one is a room with the
/// lights down: near-black ground, warm off-white text, a single projector-amber accent,
/// and artwork given room to be the brightest thing on screen.
///
/// <para>Two rules every view honours. <b>The artwork is the interface</b>: chrome stays
/// dark and low-contrast so a poster is never the second-brightest thing in its own tile.
/// <b>The accent is a mark, not a surface</b>: a 2dip edge, a tint, a glyph or a progress
/// bar — never a filled region, which at this brightness would glow.</para>
/// </summary>
public static class Halide
{
    // ── Surfaces & text (elevation: Bg → Surface → Raised → Float) ───────
    public static readonly Color Bg = Hex("#0A0A0C");            // app ground, and the player's letterbox
    public static readonly Color Surface = Hex("#131316");       // rail, title bar, cards
    public static readonly Color Raised = Hex("#1C1C21");        // hover, selection, poster backing
    public static readonly Color Float = Hex("#24242B");         // menus, dialogs
    public static readonly Color Border = Hex("#26262D");        // region separators
    public static readonly Color BorderStrong = Hex("#3A3A45");  // dialog edges, focus rings

    public static readonly Color Text = Hex("#F2EFE9");          // warm white: paper, not screen
    public static readonly Color TextDim = Hex("#C6C1B8");
    public static readonly Color TextMuted = Hex("#8C8880");
    public static readonly Color TextFaint = Hex("#5A5751");

    // ── Accent ramp: projector amber ─────────────────────────────────────
    public static readonly Color Accent100 = Hex("#FDF1DC");     // text on a 700/900 fill
    public static readonly Color Accent300 = Hex("#F4C87E");     // links, active rail glyph
    public static readonly Color Accent = Hex("#E8A33D");        // the accent
    public static readonly Color Accent700 = Hex("#96631B");     // pressed, progress track fill
    public static readonly Color Accent900 = Hex("#3A270C");     // tint fills

    // ── Status ───────────────────────────────────────────────────────────
    public static readonly Color StatusOk = Hex("#6FBF73");      // watched, direct play
    public static readonly Color StatusWarn = Hex("#E8C14A");    // transcoding, slow server
    public static readonly Color StatusFail = Hex("#E5636B");    // unreachable, sign-in refused

    // ── Geometry ─────────────────────────────────────────────────────────
    public const float Radius1 = 4f;      // chips, buttons, inputs
    public const float Radius2 = 8f;      // cards, panes
    public const float Radius3 = 12f;     // posters, the detail hero

    public const float S1 = 4f;
    public const float S2 = 8f;
    public const float S3 = 12f;
    public const float S4 = 16f;
    public const float S5 = 24f;
    public const float S6 = 32f;

    public const float TitleBarHeight = 40f;
    /// <summary>The rail beside every page; thinner in a narrow window (<see cref="Narrow"/>).</summary>
    public static float RailWidth { get; private set; } = 64f;
    /// <summary>The space at either side of a page; less in a narrow window (<see cref="Narrow"/>).</summary>
    public static float PageSide { get; private set; } = S5;

    /// <summary>The space to the right of a page's scroller. In a narrow window its scrollbar lies in the
    /// page's side, not on the edge of the last poster, which goes as far as the page does.</summary>
    public static float ScrollerSide => Narrow ? S1 : PageSide;

    /// <summary>The space at the sides of what sits closer to a phone's edges: a title's page, the
    /// library, Settings.</summary>
    public static float CloseSide => Narrow ? PageSide : Phone ? S4 : S5;

    /// <summary>Poster tile: 2:3 artwork, the shape every film and series library uses. Smaller on a
    /// phone (<see cref="UsePhoneSizes"/>).</summary>
    public static float PosterWidth { get; private set; } = 168f;
    public static float PosterHeight { get; private set; } = 252f;
    /// <summary>The caption under a poster — title line plus a subline.</summary>
    public const float PosterCaption = 46f;
    public const float PosterGap = S4;

    /// <summary>Continue-watching cards are 16:9 stills, not posters: the frame you stopped
    /// on says more about where you were than the cover art does.</summary>
    public static float StillWidth { get; private set; } = 300f;
    public static float StillHeight { get; private set; } = 169f;

    /// <summary>Whether the sizes are a phone's (<see cref="UsePhoneSizes"/>).</summary>
    public static bool Phone { get; private set; }

    /// <summary>
    /// A phone's sizes, set once before the app is built, on a screen whose shorter side is under
    /// 600 DIP (plan 20 phase 5): a poster 120 wide, so two go across where one 168 did at 360 to
    /// 412 DIP, and a still 240, which fits beside the rail. A tablet keeps the desktop's.
    /// </summary>
    public static void UsePhoneSizes()
    {
        Phone = true;
        PosterWidth = 120f;
        PosterHeight = 180f;
        StillWidth = 240f;
        StillHeight = 135f;
        ForgetFit();
    }

    /// <summary>Back to the desktop's sizes: for tests, which share the process.</summary>
    internal static void UseDesktopSizes()
    {
        Phone = false;
        PosterWidth = 168f;
        PosterHeight = 252f;
        StillWidth = 300f;
        StillHeight = 169f;
        ForgetFit();
    }

    // ── A phone at a large font size ─────────────────────────────────────

    /// <summary>
    /// The window is a phone's and narrower than <see cref="NarrowBelow"/>. A window is as many units
    /// wide as the font size leaves it: a phone 411 wide has 274 at a font size of 1.5 and 206 at 2.0.
    /// The rail and the space beside the pages are thinner then, the cards as wide as fits, and what
    /// stands side by side in a wider window stands one above the other.
    /// </summary>
    public static bool Narrow { get; private set; }

    /// <summary>No phone is this narrow at the font size it came with: the small ones are 320.</summary>
    public const float NarrowBelow = 320f;

    /// <summary>
    /// The window is a phone's and under 400 wide: a small phone (a Galaxy S25 is 360), or one a step up
    /// in font size. An episode's name had no width at all there between its still and its runtime, nor a
    /// season's beside its state; they go under each other. At 400 and over they stay in one row.
    /// </summary>
    public static bool Slim { get; private set; }

    /// <summary>How wide a page is between the spaces at its sides, on a phone; no limit elsewhere.</summary>
    public static float ContentWidth { get; private set; } = float.PositiveInfinity;

    /// <summary>The window's width that the sizes were last fitted to.</summary>
    private static float _fittedTo = float.NaN;

    /// <summary>A card's or a panel's width, or the page's where the page has less.</summary>
    public static float Fit(float width) => MathF.Min(width, ContentWidth);

    /// <summary>The width of a poster on a page that draws them <paramref name="width"/> wide: a narrow
    /// window's own, which goes a whole number of times across it.</summary>
    public static float Poster(float width) => Narrow ? PosterWidth : width;

    /// <summary>Fits a phone's sizes to a window <paramref name="windowWidth"/> wide: true when it is
    /// another width than before, so whatever was made for that one is to be made again. A font size
    /// changed in Android's settings, a phone turned and a split screen all do it while the app runs.
    /// Nothing outside a phone.</summary>
    internal static bool FitTo(float windowWidth)
    {
        if (!Phone || windowWidth == _fittedTo) return false;
        ForgetFit();
        _fittedTo = windowWidth;
        Narrow = windowWidth < NarrowBelow;
        Slim = windowWidth < 400f;
        if (Narrow)
        {
            RailWidth = 44f;
            PageSide = S3;
        }
        ContentWidth = MathF.Max(1f, windowWidth - RailWidth - PageSide * 2);

        // As many posters across as come nearest to a phone's size, sharing the width between them.
        float poster = 120f;
        if (Narrow)
        {
            float across = MathF.Max(1f, MathF.Round((ContentWidth + PosterGap) / (poster + PosterGap)));
            poster = MathF.Min(poster, MathF.Floor((ContentWidth + PosterGap) / across - PosterGap));
        }
        PosterWidth = poster;
        PosterHeight = MathF.Round(poster * 1.5f);
        StillWidth = MathF.Floor(Fit(240f));
        StillHeight = MathF.Round(StillWidth * 9f / 16f);
        return true;
    }

    private static void ForgetFit()
    {
        _fittedTo = float.NaN;
        Narrow = false;
        Slim = false;
        RailWidth = 64f;
        PageSide = S5;
        ContentWidth = float.PositiveInfinity;
    }

    /// <summary>The wordmark's letter tracking: 0.32em.</summary>
    public static float WordmarkTracking(float fontSize) => fontSize * 0.32f;

    // ── Helpers ──────────────────────────────────────────────────────────

    public static Color Alpha(Color c, double pct) =>
        new(c.R, c.G, c.B, (byte)Math.Clamp(pct * 255.0, 0, 255));

    /// <summary>The standard chip/selection tint: the colour at 16%.</summary>
    public static Color Tint(Color c) => Alpha(c, 0.16);

    /// <summary>Hover where a surface step won't do: 10% accent.</summary>
    public static readonly Color HoverAccent = Alpha(Hex("#E8A33D"), 0.10);

    /// <summary>The scrim under text laid over artwork — a hero backdrop, a card's caption.
    /// Two stops of black so a bright still never eats its own title. The horizontal one
    /// covers only part of the hero, so it fades out to nothing where it ends: at 15 % it
    /// left a seam down the picture.</summary>
    public static Gradient BackdropScrim(bool vertical = true) => vertical
        ? Gradient.Vertical(Alpha(Bg, 0.10), Alpha(Bg, 0.97))
        : Gradient.Horizontal(Alpha(Bg, 0.96), Alpha(Bg, 0));

    /// <summary>Maps Halide onto the framework theme: buttons, menus, inputs, toasts.</summary>
    public static HultUI.Core.Styling.Theme ToHultTheme() => new()
    {
        Background = Bg,
        TextColor = Text,
        Surface = Surface,
        Primary = Accent,
        Secondary = TextMuted,
        Border = BorderStrong,
        SurfaceVariant = Raised,
        Danger = StatusFail,
        Button = new ButtonTheme
        {
            CornerRadius = new(Radius1),
            Padding = new(8, S4, 8, S4),
            FontSize = 13f,
            FontWeight = FontWeight.Medium,
            DisabledOpacity = 0.45f,
            // Primary is the one place a fill is allowed: Play is the app's verb, and it
            // has to win against a backdrop behind it.
            Primary = new ButtonStyle
            {
                Background = Accent, Border = Color.Transparent, Text = Hex("#231704"),
                HoverBackground = Accent300, PressedBackground = Accent700,
            },
            Secondary = new ButtonStyle
            {
                Background = Alpha(Text, 0.10), Border = Color.Transparent, Text = Text,
                HoverBackground = Alpha(Text, 0.18), PressedBackground = Alpha(Text, 0.24),
            },
            Ghost = new ButtonStyle
            {
                Text = TextDim,
                HoverBackground = Raised, PressedBackground = Raised,
            },
            Danger = new ButtonStyle
            {
                Background = Color.Transparent, Border = StatusFail, Text = StatusFail,
                HoverBackground = Tint(StatusFail), PressedBackground = Alpha(StatusFail, 0.24),
            },
        },
        Toast = new ToastTheme { Background = Float },
        TextInput = new TextInputTheme
        {
            BorderWidth = new(1f),
            BorderColor = Border,
            FocusBorderColor = Accent,
            Background = Surface,
            PlaceholderColor = TextFaint,
            CursorColor = Accent,
            FontSize = 14f,
            Padding = new(8, S3),
            CornerRadius = new(Radius1),
        },
        ContextMenu = new ContextMenuTheme
        {
            Background = Float,
            BorderColor = BorderStrong,
            TextColor = Text,
            DisabledTextColor = Alpha(Text, 0.45),
            DangerTextColor = StatusFail,
            HoverBackground = Raised,
            SeparatorColor = Border,
            ShortcutTextColor = TextMuted,
        },
        Checkbox = new CheckboxTheme
        {
            Size = 16f,
            CornerRadius = new(Radius1),
            BorderColor = TextFaint,
            CheckedBackground = Accent,
            CheckMarkColor = Hex("#231704"),
        },
    };

    /// <summary>The video overlay in Halide's colours: the transport bar belongs to the
    /// app, not to a default.</summary>
    public static HultUI.Media.VideoPlayerTheme PlayerTheme() => new()
    {
        Scrim = Alpha(Bg, 0.82),
        Foreground = Text,
        Accent = Accent,
    };

    private static Color Hex(string hex) => Color.FromHex(hex);
}
