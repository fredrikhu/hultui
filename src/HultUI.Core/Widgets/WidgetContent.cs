namespace HultUI.Core.Widgets;

/// <summary>
/// What a home-screen widget shows, and what its background actions do with the app closed
/// (docs/design/WIDGETS.md). Lives in an app's shared core, so it builds and tests without Android; the
/// app's Android head declares a receiver for it (<c>HultUIWidget&lt;T&gt;</c>). Android only: elsewhere
/// nothing shows it.
/// </summary>
/// <remarks>
/// <para><b>Made afresh for every update</b>, with its parameterless constructor, in whichever process
/// Android starts: keep no state in it.</para>
/// <para><b>Build from what the app saved, never the network.</b> With the app closed, Android starts the
/// process for the update alone and gives it seconds.</para>
/// </remarks>
/// <example>
/// <code>
/// public sealed class TodayWidget : WidgetContent
/// {
///     public override IReadOnlyList&lt;WidgetSize&gt; Sizes => [new(110, 50), new(160, 100), new(160, 190)];
///
///     public override WidgetNode Build(WidgetSize size) =>
///         Widget.Column(
///                 Widget.Text("Today").Style(WidgetTextStyle.Title),
///                 Widget.Check("Walk", TodayFile.Walked, WidgetAction.Background("walk")))
///             .OnTap(WidgetAction.Open("today"));
///
///     public override Task OnAction(WidgetPress press) => TodayFile.SetWalked(press.Checked == true);
/// }
/// </code>
/// </example>
public abstract class WidgetContent
{
    /// <summary>The most sizes Android takes for one widget (its size map's limit).</summary>
    public const int MaxSizes = 16;

    /// <summary>
    /// The trees to make, in dp, one to <see cref="MaxSizes"/>. Android 12 and later pick the largest
    /// that fits as the widget is resized, without asking the app; HultUI picks the same way before 12.
    /// Where none fits, the smallest shows. Choose by dp, never by grid cells: a 2 × 2 is 130 to 176 dp
    /// wide, depending on the launcher.
    /// </summary>
    public abstract IReadOnlyList<WidgetSize> Sizes { get; }

    /// <summary>The widget's tree for one of <see cref="Sizes"/>. Called on Android's main thread with
    /// the app closed, and on the caller's thread for <c>Widgets.Update</c>.</summary>
    public abstract WidgetNode Build(WidgetSize size);

    /// <summary>
    /// A background action (<see cref="WidgetAction.Background"/>) with no HultUI application running in
    /// the process to take it as <c>Widgets.Pressed</c>. Runs on Android's main thread, in a receiver:
    /// HultUI ends the receiver when the task completes, or after 8 seconds, and work still running then
    /// may be lost when Android stops the process. HultUI updates the widget afterwards. An exception is
    /// logged.
    /// </summary>
    public virtual Task OnAction(WidgetPress press) => Task.CompletedTask;
}

/// <summary>A size a widget's tree is made for, in dp.</summary>
public readonly record struct WidgetSize(float Width, float Height);

/// <summary>A press on a widget's part, as <c>Widgets.Pressed</c>, <c>Widgets.Opened</c> and
/// <see cref="WidgetContent.OnAction"/> get it.</summary>
/// <param name="Widget">The <see cref="WidgetContent"/> type of the widget pressed.</param>
/// <param name="Name">The action's name.</param>
/// <param name="Argument">The action's argument, or null.</param>
/// <param name="Checked">A check box's new state, for a press on one; null for anything else.</param>
public sealed record WidgetPress(Type Widget, string Name, string? Argument, bool? Checked);

/// <summary>What a press on a widget's part does: run without opening the app, or open it.</summary>
public sealed record WidgetAction
{
    /// <summary>The longest name.</summary>
    public const int MaxNameLength = 32;

    /// <summary>The longest argument.</summary>
    public const int MaxArgumentLength = 256;

    private WidgetAction(bool opensApp, string name, string? argument)
    {
        OpensApp = opensApp;
        Name = name;
        Argument = argument;
    }

    /// <summary>True for <see cref="Open"/>, false for <see cref="Background"/>.</summary>
    public bool OpensApp { get; }

    /// <summary>What the press is called: 1 to <see cref="MaxNameLength"/> characters from A–Z, a–z,
    /// 0–9, '.', '-' and '_'.</summary>
    public string Name { get; }

    /// <summary>Free text for the app, up to <see cref="MaxArgumentLength"/> characters: an item's id.</summary>
    public string? Argument { get; }

    /// <summary>
    /// A press that runs without opening the app: <c>Widgets.Pressed</c> on the UI thread where a HultUI
    /// application runs in the process and listens, otherwise <see cref="WidgetContent.OnAction"/> in
    /// the receiver (docs/design/WIDGETS.md §5.3).
    /// </summary>
    /// <exception cref="ArgumentException">The name or the argument breaks the rules above.</exception>
    public static WidgetAction Background(string name, string? argument = null) => new(false, CheckName(name), CheckArgument(argument));

    /// <summary>A press that opens the app, starting it if it is closed, then raises
    /// <c>Widgets.Opened</c> there.</summary>
    /// <exception cref="ArgumentException">The name or the argument breaks the rules above.</exception>
    public static WidgetAction Open(string name, string? argument = null) => new(true, CheckName(name), CheckArgument(argument));

    private static string CheckName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
            throw new ArgumentException($"A widget action's name is 1 to {MaxNameLength} characters: \"{name}\".", nameof(name));
        foreach (char c in name)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
                throw new ArgumentException($"A widget action's name holds only A–Z, a–z, 0–9, '.', '-' and '_': \"{name}\".", nameof(name));
        return name;
    }

    private static string? CheckArgument(string? argument)
    {
        if (argument is { Length: > MaxArgumentLength })
            throw new ArgumentException($"A widget action's argument is at most {MaxArgumentLength} characters; this one has {argument.Length}.", nameof(argument));
        return argument;
    }
}
