using HultUI.Core.Threading;

namespace HultUI.Core.Localization;

/// <summary>
/// The language of the text HultUI shows and says by itself: a menu's "Copy", a date field's "Select a
/// date…", what a screen reader hears when a tab moves. English, until the app gives other tables.
/// See docs/LOCALIZATION.md.
/// </summary>
/// <remarks>
/// Process-wide, as the system's language is: a screen reader's bridge asks from its own thread, with
/// no application or window at hand.
/// </remarks>
public static class Strings
{
    /// <summary>
    /// Uses <paramref name="tables"/> from now on, each in place of the one of its kind:
    /// <c>Strings.Use(new Svenska())</c>. A kind that is not given keeps the table it has. Call it before the
    /// first window, or later on the UI thread: then every window's components build again, and the
    /// controls on screen show the new words. <c>Strings.Use(new HultUIStrings())</c> is English again.
    /// </summary>
    public static void Use(params ReadOnlySpan<StringTable> tables)
    {
        UIThread.VerifyAccess("Strings.Use");
        foreach (var table in tables) ArgumentNullException.ThrowIfNull(table, nameof(tables));
        foreach (var table in tables) table.Install();
        if (tables.Length > 0) Changed?.Invoke();
    }

    /// <summary>Raised by <see cref="Use"/>, on its thread, once the new tables are in place. The
    /// application listens; an app needs it only for text it keeps outside its components, such as a
    /// window's title.</summary>
    public static event Action? Changed;
}

/// <summary>
/// A table of text, one member per string, that <see cref="Strings.Use"/> takes: <see cref="HultUIStrings"/>
/// is the framework's. A package has its own, and so can an app: a class that derives from this, holds
/// the table in use, and replaces it in <see cref="Install"/>.
/// </summary>
/// <remarks>
/// Virtual members rather than resource files: a missing or misspelt string is a compile error or stays
/// English, a sentence with a number in it is a method (and its plural rule is code), and NativeAOT and
/// trimming need nothing.
/// </remarks>
public abstract class StringTable
{
    /// <summary>Makes this the table of its kind that is in use. Called by <see cref="Strings.Use"/>.</summary>
    protected internal abstract void Install();
}
