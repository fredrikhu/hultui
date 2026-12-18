using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Junction.Theme;

using HultUI.Icons;

namespace Junction;

/// <summary>
/// Small, stateless builders shared across the Junction views — chips, icon
/// glyphs, monospace text, and the Nocturne button families
/// (<c>.btn-primary</c> / <c>.btn-secondary</c> / <c>.btn-ghost</c> /
/// <c>.btn-icon</c>). Keeps the view code declarative and on-theme.
/// </summary>
public static class Ui
{
    // ── Text / glyphs ────────────────────────────────────────────────────

    /// <summary>
    /// Converts a nominal icon size — the numbers throughout this UI, which were chosen
    /// when icons were text glyphs — into the box a vector icon needs to look the same.
    ///
    /// <para>Measured rather than guessed. The Unicode stand-ins inked a mean 64% of
    /// their font size (they are drawn well inside the em box); Phosphor's paths ink
    /// about 72% of theirs. Reusing the old numbers as box sizes therefore drew every
    /// icon ~13% oversized. Applying the ratio once keeps every relative size the design
    /// chose — a 9 badge against a 15 button — and corrects only the systematic error.</para>
    /// </summary>
    public static float IconBox(float nominal) => MathF.Round(nominal * 0.88f * 2f) / 2f;

    /// <summary>
    /// Device pixels per layout unit, kept in step with the window by
    /// <see cref="JunctionApp"/>. Icons rasterize at this scale so the renderer never
    /// resamples them; at 1.0 that is layout size, at 1.5 it is half again as many
    /// pixels for the same on-screen size.
    /// </summary>
    public static float DisplayScale
    {
        get => _displayScale;
        set
        {
            if (MathF.Abs(_displayScale - value) < 0.001f) return;
            _displayScale = value;
            // Every cached raster was built for the old scale and would now be resampled.
            Phosphor.InvalidateCache();
        }
    }
    private static float _displayScale = 1f;

    /// <summary>Drop cached glyph rasters after a theme change. They are rasterized in the
    /// colour they were asked for, so a scheme change leaves every one of them tinted for the
    /// palette that has just been replaced. Both caches: the chrome and dialog glyphs, and
    /// the file-tree icons, which bake the accent and neutral ramps.</summary>
    public static void InvalidateIconCache()
    {
        Phosphor.InvalidateCache();
        HultUI.Icons.Files.FileIcons.InvalidateCache();
    }

    /// <summary>
    /// A Phosphor glyph as real vector artwork. <paramref name="name"/> is a Phosphor
    /// icon name — use the constants in <see cref="Icons"/> rather than a literal, so a
    /// typo is caught by JunctionIconNameTests instead of silently rendering an empty box.
    /// <paramref name="size"/> is nominal; see <see cref="IconBox"/>.
    /// </summary>
    public static Element Icon(string name, float size, Color color) =>
        Phosphor.Draw(name, IconBox(size), color, DisplayScale);

    public static TextElement Mono(string text, float size, Color color) =>
        Text.New(text).FontFamily(Fonts.Mono).FontSize(size).TextColor(color);

    /// <summary>A body of code in the family and size the user chose, rather than in the
    /// fixed monospace the chrome uses for SHAs and branch names.</summary>
    public static TextElement Code(string text, float size, string family, Color color) =>
        Text.New(text).FontFamily(family).FontSize(size).TextColor(color);

    // ── Tags / chips ─────────────────────────────────────────────────────
    // All three keep their label on one line, whatever the row does around them.
    // FlexShrink(0) alone is not enough: in a tight row the chip is *measured*
    // under the leftover width, the label wraps during that measurement, and a
    // no-shrink chip then faithfully keeps the two-line size. MaxLines(1) makes
    // the label ellipsize instead ("origi/n" was on screen in the Branches tab).

    private static TextElement TagLabel(string label, float fontSize, Color fg) =>
        Text.New(label).FontSize(fontSize).TextColor(fg)
            .OverflowMode(TextOverflow.Ellipsis).MaxLines(1);

    public static BoxElement Tag(string label, Color bg, Color fg, float fontSize = 11f) =>
        Box.New()
            .Padding(new Thickness(3, 9, 3, 9))
            .CornerRadius(Nocturne.RadiusMd * 0.75f)
            .Background(bg)
            .AlignItems(AlignItems.Center)
            .FlexShrink(0)
            .Children(TagLabel(label, fontSize, fg));

    public static BoxElement TagOutline(string label, Color color, float fontSize = 11f)
    {
        var box = Box.New()
            .Padding(new Thickness(2, 8, 2, 8))
            .CornerRadius(Nocturne.RadiusMd * 0.75f)
            .BorderColor(color).BorderWidth(1f)
            .AlignItems(AlignItems.Center)
            .FlexShrink(0)
            .Children(TagLabel(label, fontSize, color));
        return box;
    }

    /// <summary>
    /// A name and the tags after it, in a column that can get too narrow for all of them: the
    /// name truncates first, then each tag that no longer fits whole is left out — rather than
    /// drawn past the column over the next one, truncated to an empty outline, or cut
    /// mid-outline at the column's edge.
    /// <para>The row wraps, one line high, and clips the rest. The name starts from nothing,
    /// so the first line takes the tags while they fit; a tag that does not drops to the
    /// hidden second line (a tag is measured at most as wide as the row, and the row's gap
    /// before it then cannot fit, so it never sits on the first line truncated); and the
    /// name grows into what is left — up to its own width, so the tags still sit right after
    /// it. (A shrink order cannot do this: the flex algorithm shares a shortfall between
    /// every item that may shrink, so a tag allowed to give way at all gives a little at
    /// once, and a tag a hair narrower than its label wraps.)</para>
    /// <para>Returns false, having added nothing, when text cannot be measured yet; the
    /// caller then builds its plain row.</para>
    /// </summary>
    /// <param name="row">An empty <c>Flex.Row</c> with a gap between its items.</param>
    public static bool NameThenWholeTags(BoxElement row, TextElement name, string nameText, float nameSize,
        string nameFamily, IReadOnlyList<BoxElement> tags)
    {
        float nameWidth = TextMeasure.MeasureWidth(nameText, nameSize, nameFamily);
        if (nameWidth <= 0f) return false;
        row.FlexWrap(FlexWrap.Wrap).Height(TagRowHeight).Overflow(Overflow.Hidden);
        row.AddChild(name.FlexBasis(Dimension.Px(0)).FlexGrow(1).FlexShrink(1)
            .MaxWidth(Dimension.Px(nameWidth + 0.5f)));
        foreach (var tag in tags) row.AddChild(tag.FlexShrink(0));
        return true;
    }

    /// <summary>The height of a line holding a 9–9.5px tag or chip, as <see cref="NameThenWholeTags"/> lays one out.</summary>
    private const float TagRowHeight = 18f;

    /// <summary>A label chip with an optional leading icon (feature / wip / remote /
    /// tag / HEAD). Pass a null/empty glyph for a text-only chip (local branches).</summary>
    public static BoxElement Chip(string? glyph, string label, Color bg, Color fg, bool outline = false)
    {
        var box = Flex.Row(gap: 3)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(2, 7, 2, 7))
            .CornerRadius(Nocturne.RadiusMd * 0.75f)
            .FlexShrink(0);
        // An outline rather than a border, so an outlined chip and a filled one with the same
        // label measure the same — a border would make every outlined chip 2px wider.
        if (outline) box.Outline(1f, fg);
        else box.Background(bg);
        if (!string.IsNullOrEmpty(glyph)) box.AddChild(Icon(glyph, 9f, fg));
        box.AddChild(TagLabel(label, 9.5f, fg));
        return box;
    }

    // ── Hover ────────────────────────────────────────────────────────────

    // Declarative hover tint (Interaction system): re-applied after any rebuild, so
    // it survives mid-hover reconciliation; un-hover restores the element's base
    // snapshot. `normal` documents the resting color; the restore itself comes from
    // the base snapshot.
    public static T HoverBg<T>(this T el, Color hover, Color normal) where T : BoxElement =>
        el.OnHover(b => b.BackgroundColor = hover);

    // ── Buttons ──────────────────────────────────────────────────────────
    //
    // The framework's ButtonElement, in the families Nocturne.ToHultTheme() gives its
    // ButtonTheme: the outlined accent primary, the hairline secondary, the bare ghost.
    // Chrome, hover, focus, keyboard activation and the accessibility role are the
    // element's; what these helpers add is Junction's content — a glyph beside a label at
    // the caller's size — and the tooltip. A caller's OnClick still runs after the
    // element's own, so `e.StopPropagation = true` to keep a row from also selecting works
    // as it always did.

    /// <summary>The glyph colour of each family: what the label is drawn in, which the icon
    /// cannot inherit the way text does.</summary>
    private static Color ButtonForeground(ButtonVariant variant) => variant switch
    {
        ButtonVariant.Secondary => Nocturne.Text,
        ButtonVariant.Danger => Nocturne.DangerText,
        _ => Nocturne.Accent,
    };

    private static ButtonElement Btn(ButtonVariant variant, string? glyph, string? label, float fontSize, Action onClick)
    {
        var b = Button.New(variant).Gap(6);
        if (glyph != null) b.AddChild(Icon(glyph, fontSize + 1f, ButtonForeground(variant)));
        if (label != null) b.AddChild(Text.New(label).FontSize(fontSize));
        b.OnClick(_ => onClick());
        return b;
    }

    public static ButtonElement PrimaryButton(string label, string? glyph, Action onClick, float fontSize = 13f) =>
        Btn(ButtonVariant.Primary, glyph, label, fontSize, onClick);

    public static ButtonElement SecondaryButton(string label, string? glyph, Action onClick, float fontSize = 13f) =>
        Btn(ButtonVariant.Secondary, glyph, label, fontSize, onClick);

    public static ButtonElement GhostButton(string label, string? glyph, Action onClick, float fontSize = 12f) =>
        Btn(ButtonVariant.Ghost, glyph, label, fontSize, onClick);

    /// <summary>
    /// The square icon-button shape at one size: a fixed box, no padding, the secondary
    /// family's hairline. One instance per size, because <see cref="ButtonElement.Style"/>
    /// compares by reference and a fresh object every build would be a style pass every build.
    /// </summary>
    private static readonly Dictionary<float, ButtonStyle> IconStyles = new();

    private static ButtonStyle IconStyle(float size)
    {
        if (!IconStyles.TryGetValue(size, out var style))
            IconStyles[size] = style = new ButtonStyle { Size = size, Padding = new Thickness(0) };
        return style;
    }

    /// <summary>A square button showing an icon alone, named for a reader by its tooltip less the key
    /// hint ("Fullscreen diff (F11)" is named "Fullscreen diff"): a tooltip is no name, so each was
    /// read as "button" and nothing more (plan 17 round 22). A caller's own name, set after, wins.</summary>
    public static ButtonElement IconButton(string glyph, Action onClick, string? tooltip = null, float size = 34f)
    {
        var b = Button.New(ButtonVariant.Secondary).Style(IconStyle(size));
        b.AddChild(Icon(glyph, 15f, Nocturne.Text));
        if (tooltip != null)
        {
            b.Tooltip(tooltip);
            b.AccessibleName = IconButtonName(tooltip);
        }
        b.OnClick(_ => onClick());
        return b;
    }

    /// <summary>A tooltip less a trailing key hint in parentheses, made once for each tooltip: the
    /// buttons are made on every build.</summary>
    private static string IconButtonName(string tooltip)
    {
        if (IconButtonNames.TryGetValue(tooltip, out var name)) return name;
        name = tooltip;
        int open = tooltip.LastIndexOf(" (", StringComparison.Ordinal);
        if (open > 0 && tooltip.EndsWith(')')) name = tooltip[..open];
        IconButtonNames[tooltip] = name;
        return name;
    }

    private static readonly Dictionary<string, string> IconButtonNames = new(StringComparer.Ordinal);

    /// <summary>
    /// An icon button that cannot be pressed: the same footprint, dimmed, its click swallowed
    /// by the element. <paramref name="reason"/> becomes the tooltip, because a control that
    /// does nothing has to say why rather than just look inert.
    /// </summary>
    public static ButtonElement DisabledIconButton(string glyph, string reason, float size = 34f) =>
        IconButton(glyph, static () => { }, reason, size).Enabled(false);

    // ── Fields ───────────────────────────────────────────────────────────

    /// <summary>
    /// The bordered form field: a fill, the hairline Divider, RadiusMd, and side padding —
    /// what a wrapper box used to supply around the theme's flush input. The element centres
    /// its line in whatever <c>.Height()</c> the caller gives it. One instance per shape, and
    /// rebuilt when the scheme changes: the colours are the scheme's, and a style is compared
    /// by reference, so a fresh object every build would be a style pass every build.
    /// </summary>
    public static TextInputStyle Field(float sidePadding = 10f, Color? background = null, float verticalPadding = 0f)
    {
        var scheme = (Nocturne.Theme, Nocturne.Accent, Nocturne.Bg);
        if (_fieldScheme != scheme) { _fields.Clear(); _fieldScheme = scheme; }
        var key = (sidePadding, background, verticalPadding);
        if (!_fields.TryGetValue(key, out var style))
            _fields[key] = style = new TextInputStyle
            {
                Background = background ?? Nocturne.Bg,
                Border = Nocturne.Divider, FocusBorder = Nocturne.Divider,
                BorderWidth = new Thickness(1f),
                CornerRadius = new CornerRadius(Nocturne.RadiusMd),
                Padding = new Thickness(verticalPadding, sidePadding, verticalPadding, sidePadding),
            };
        return style;
    }

    private static readonly Dictionary<(float, Color?, float), TextInputStyle> _fields = new();
    private static (object?, Color, Color) _fieldScheme;

    // ── Pipeline status ──────────────────────────────────────────────────

    /// <summary>The one glyph vocabulary for a pipeline's status, shape-coded so it survives
    /// a light scheme: success · failed · running · pending · canceled · skipped · manual.
    /// Null for a status nothing is drawn for.</summary>
    public static (string Glyph, Color Color)? PipelineMark(string? status) => status switch
    {
        "success" => (Icons.CheckCircle, Nocturne.DiffAddSign),
        "failed" => (Icons.XCircle, Nocturne.DiffDelSign),
        "running" => (Icons.CircleNotch, Nocturne.Accent300),
        "pending" or "created" or "waiting_for_resource" or "preparing" or "scheduled" or "waiting_for_callback"
            => (Icons.Clock, Nocturne.On(0.55)),
        "canceled" or "canceling" => (Icons.Prohibit, Nocturne.On(0.45)),
        "skipped" => (Icons.SkipForwardCircle, Nocturne.On(0.45)),
        "manual" => (Icons.PlayCircle, Nocturne.On(0.62)),
        _ => null,
    };

    /// <summary>The glyph for a status, or null when nothing should be drawn.</summary>
    public static Element? PipelineGlyph(string? status, float size = 14f)
    {
        if (PipelineMark(status) is not { } mark) return null;
        var el = Icon(mark.Glyph, size, mark.Color);
        el.AutomationId = "pipeline:" + status;
        return el;
    }

    /// <summary>The word beside a pipeline glyph: "passed", "failed", "running"…</summary>
    public static string PipelineWord(string? status) => status switch
    {
        "success" => "passed",
        "failed" => "failed",
        "running" => "running",
        "pending" or "created" or "waiting_for_resource" or "preparing" or "scheduled" => "pending",
        "canceled" or "canceling" => "canceled",
        "skipped" => "skipped",
        "manual" => "waiting for manual step",
        _ => status ?? "",
    };

    /// <summary>A square repository "logo" tile (coloured initial).</summary>
    public static BoxElement InitialTile(string name, Color bg, Color fg, float size, float fontSize)
    {
        var initial = string.IsNullOrEmpty(name) ? "?" : char.ToUpperInvariant(name[0]).ToString();
        return Box.New()
            .Width(size).Height(size).FlexShrink(0)
            .CornerRadius(size >= 30 ? Nocturne.RadiusMd : Nocturne.RadiusRow)
            .Background(bg)
            .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
            .Children(Text.New(initial).FontSize(fontSize).FontWeight(FontWeight.SemiBold).TextColor(fg));
    }

    /// <summary>Deterministic per-repo tile colours, mirroring the design's palette.</summary>
    public static (Color Bg, Color Fg) RepoTileColors(string path)
    {
        (Color, Color)[] palette =
        [
            (Nocturne.Accent800, Nocturne.Accent100),
            (Nocturne.Accent2_800, Nocturne.Accent2_100),
            (Nocturne.Neutral800, Nocturne.Neutral100),
            (Nocturne.Neutral800, Nocturne.Neutral200),
            (Nocturne.Accent900, Nocturne.Accent200),
            (Nocturne.Accent2_900, Nocturne.Accent2_200),
        ];
        var key = System.IO.Path.GetFileName(path.TrimEnd('/', '\\'));
        uint h = 2166136261u;
        foreach (var c in key) { h ^= c; h *= 16777619u; }
        return palette[(int)(h % (uint)palette.Length)];
    }
}
