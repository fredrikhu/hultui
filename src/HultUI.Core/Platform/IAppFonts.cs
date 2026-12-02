namespace HultUI.Core.Platform;

/// <summary>
/// Implemented by a windowing platform whose windows can draw in fonts an app ships
/// (<c>Application.RegisterFont</c>). The framework discovers it with a type test, as it does
/// <see cref="IMonitorSource"/>. SDL, WinForms and the headless platform implement it.
/// </summary>
public interface IAppFonts
{
    /// <summary>
    /// Reads a font from <paramref name="font"/> (a .ttf or .otf, read whole now; the caller keeps
    /// the stream) and gives it to the text services of every window this platform has made and
    /// will make, found by its own family name ahead of the installed faces. Text services that
    /// are pinned (golden images) do not take it. On the UI thread.
    /// </summary>
    /// <exception cref="ArgumentException">The stream is not a font the platform can read.</exception>
    void RegisterFont(Stream font);
}
