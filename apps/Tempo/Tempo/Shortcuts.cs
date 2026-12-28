using HultUI.Core.Events;

namespace Tempo;

/// <summary>Tempo's keys: one table the handler matches and the hints read.</summary>
internal static class Shortcuts
{
    public static readonly ShortcutMap Map = Build();

    public static Shortcut? Find(KeyDownEvent e) => Map.Find(e);

    public static string Keys(string id) => Map.Keys(id);

    private static ShortcutMap Build()
    {
        static KeyChord K(KeyCode key, KeyModifiers modifiers = KeyModifiers.None) => new(key, modifiers);
        var map = new ShortcutMap();
        const string group = "Tempo";
        map.Add("open", group, "Open results files", K(KeyCode.O, KeyModifiers.Ctrl));
        map.Add("openFolder", group, "Open a folder of results", K(KeyCode.O, KeyModifiers.Ctrl | KeyModifiers.Shift));
        map.Add("overview", group, "Overview", K(KeyCode.Digit1, KeyModifiers.Ctrl));
        map.Add("compare", group, "Compare two runs", K(KeyCode.Digit2, KeyModifiers.Ctrl));
        map.Add("hotPaths", group, "Hot paths", K(KeyCode.Digit3, KeyModifiers.Ctrl));
        map.Add("frameTimes", group, "Frame times", K(KeyCode.Digit4, KeyModifiers.Ctrl));
        map.Add("find", group, "Filter the benchmarks", K(KeyCode.F, KeyModifiers.Ctrl));
        map.Add("close", group, "Close what the view shows", K(KeyCode.W, KeyModifiers.Ctrl));
        return map;
    }
}
