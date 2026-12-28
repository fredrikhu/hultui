using System.Reflection;
using System.Text.RegularExpressions;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using Xunit;

namespace HultUI.Testing;

/// <summary>
/// A scene on screen: what it drew and told a reader from its first frame on. The tests of
/// HultUI's texts show one in the made-up language of <see cref="MarkedStrings"/>, where all that
/// did not come from a string table is left without marks.
/// </summary>
public sealed partial class MarkedScene : IDisposable
{
    public readonly HeadlessSession Session;
    public readonly HeadlessAccessibilityBridge Bridge;
    public readonly HashSet<string> Seen = [];
    public HeadlessWindow Window => Session.Window;
    private Element? _root;

    public MarkedScene()
    {
        Session = HeadlessSession.Create(1200, 900, options: HeadlessOptions.DeterministicRecording());
        Bridge = Window.InstallAccessibilityBridge();
        AccessibilityClients.Force = true;
    }

    /// <summary>The app's own text carries the marks too, so that only the framework's can lack them.</summary>
    public static string App(string text) => $"«{text}»";

    public T Show<T>(T root) where T : Element
    {
        Window.SetRoot(_root = root);
        Look();
        return root;
    }

    /// <summary>Two frames, and what is on screen after them.</summary>
    public void Look()
    {
        _root?.MarkPaintDirty();
        Next();
    }

    /// <summary>The same with only what changed drawn again.</summary>
    public void Next()
    {
        Window.RenderLog.Clear();
        Session.PumpFrames(2);
        Seen.UnionWith(OnScreen());
    }

    /// <summary>The lines of text the last frames drew, each with its place and its look.</summary>
    public SortedSet<string> Lines() => new(Window.RenderLog.Ops.Where(op => Quoted().IsMatch(op.Args)).Select(op => op.Name + " " + op.Args),
        StringComparer.Ordinal);

    /// <summary>The text on screen now, drawn or told to the reader's bridge.</summary>
    public SortedSet<string> OnScreen()
    {
        var texts = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var op in Window.RenderLog.Ops)
            if (Quoted().Match(op.Args) is { Success: true } quoted) texts.Add("drawn: " + quoted.Groups[1].Value);
        foreach (var node in Walk(Bridge.CurrentTree!))
            foreach (var text in NodeTexts)
                if (text.GetValue(node) is string { Length: > 0 } said) texts.Add($"{text.Name}: {said}");
        return texts;
    }

    public void Menu(Element target)
    {
        Window.RightClick(target);
        Look();
        Assert.NotEmpty(Window.OverlayContents.Where(overlay => overlay.GetType().Name == "ContextMenuElement"));
    }

    public void Key(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
    {
        Window.PressKey(key, modifiers);
        Look();
    }

    /// <summary>Clicks what has this automation id.</summary>
    public void Click(string automationId)
    {
        (Window.FindByAutomationId(automationId) ?? throw new InvalidOperationException($"no {automationId}:\n{Window.DumpAccessibilityTree()}")).Click();
        Look();
    }

    public void Dispose()
    {
        foreach (var said in Bridge.Announcements) Seen.Add("announced: " + said.Text);
        AccessibilityClients.Force = null;
        Session.Dispose();
    }

    private static readonly PropertyInfo[] NodeTexts = [.. typeof(AccessibilityNode).GetProperties()
        .Where(p => p.PropertyType == typeof(string) && p.Name is not nameof(AccessibilityNode.AutomationId))];

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode n) => n.Children.SelectMany(Walk).Prepend(n);

    [GeneratedRegex("""^"((?:\\.|[^"\\])*)" """)]
    private static partial Regex Quoted();

    // ── What must hold ──

    /// <summary>All that <paramref name="play"/> has on screen and says, from its first frame to its last.</summary>
    public static HashSet<string> Play(Action<MarkedScene> play)
    {
        var scene = new MarkedScene();
        using (scene) play(scene);
        return scene.Seen;
    }

    /// <summary>What of <paramref name="seen"/> did not come from a table, or from the app.</summary>
    public static IEnumerable<string> Foreign(IEnumerable<string> seen) =>
        seen.Where(text => MarkedStrings.Unmarked(text[(text.IndexOf(": ", StringComparison.Ordinal) + 2)..]) is not null);

    /// <summary>
    /// The language changed while what <paramref name="show"/> shows was on screen, and back: it then shows
    /// and says what one made in that language does, in the same places. <paramref name="use"/> is
    /// <see cref="MarkedStrings.Use()"/> or the one with a package's table.
    /// </summary>
    public static void ChangesLanguage(Action<MarkedScene> show, Func<IDisposable> use)
    {
        var english = Made();
        (SortedSet<string> Texts, SortedSet<string> Lines) marked;
        using (use()) marked = Made();
        Assert.NotEqual(english.Texts, marked.Texts);

        using var scene = new MarkedScene();
        show(scene);
        using (use())
        {
            scene.Next();
            Assert.Equal(marked.Texts, scene.OnScreen());
            Assert.Equal(marked.Lines, scene.Lines());
        }
        scene.Next();
        Assert.Equal(english.Texts, scene.OnScreen());
        Assert.Equal(english.Lines, scene.Lines());

        (SortedSet<string> Texts, SortedSet<string> Lines) Made()
        {
            using var made = new MarkedScene();
            show(made);
            made.Look();
            return (made.OnScreen(), made.Lines());
        }
    }
}
