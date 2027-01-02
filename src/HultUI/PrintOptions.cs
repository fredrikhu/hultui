using HultUI.Core.Primitives;
using HultUI.Core.Printing;
using HultUI.Core.Styling;

namespace HultUI;

/// <summary>What <see cref="Window.Print"/> can be told about the printout.</summary>
public sealed record PrintOptions
{
    /// <summary>What the printout is called in the print dialog and in the printer's queue. Null is the window's title.</summary>
    public string? Title { get; init; }

    /// <summary>The margins, and what is at the top and bottom of each page. <see cref="PageSetup.Paper"/> and
    /// <see cref="PageSetup.Landscape"/> are what the print dialog starts with; the user has the last word. No margin is
    /// smaller than what the printer cannot print on.</summary>
    public PageSetup Pages { get; init; } = new();

    /// <summary>The width in layout units that content made for the pages is laid out at, and then made smaller or larger to
    /// fit between the margins. Null is the width between them. An element the window shows takes none: it
    /// keeps its own, and is made smaller where that is too wide.</summary>
    public float? Width { get; init; }

    /// <summary>The theme content made for the pages is drawn in. Null is the app's, or <see cref="Theme.Light"/> where
    /// that is dark. An element the window shows keeps the window's, and takes none.</summary>
    public Theme? Theme { get; init; }

    /// <summary>What the whole sheet is filled with. Null is nothing, the paper itself: it costs no ink. An element shown in
    /// a dark window then has the window's <see cref="Theme.Background"/> behind it, inside the margins, as its text is
    /// light.</summary>
    public Color? Background { get; init; }
}
