using HultUI.Core.Events;

namespace Lattice;

/// <summary>Lattice's keys: one table the handler matches and the hints read.</summary>
internal static class Shortcuts
{
    public static readonly ShortcutMap Map = Build();

    public static Shortcut? Find(KeyDownEvent e) => Map.Find(e);

    public static string Keys(string id) => Map.Keys(id);

    private static ShortcutMap Build()
    {
        static KeyChord K(KeyCode key, KeyModifiers modifiers = KeyModifiers.None) => new(key, modifiers);
        var map = new ShortcutMap();
        const string group = "Lattice";
        map.Add("open", group, "Open a solution, project or assembly", K(KeyCode.O, KeyModifiers.Ctrl));
        map.Add("openFolder", group, "Open a folder of assemblies", K(KeyCode.O, KeyModifiers.Ctrl | KeyModifiers.Shift));
        map.Add("reload", group, "Read the assemblies again", K(KeyCode.F5));
        map.Add("find", group, "Filter the tree", K(KeyCode.F, KeyModifiers.Ctrl));
        map.Add("external", group, "Show or hide external assemblies", K(KeyCode.E, KeyModifiers.Ctrl));
        map.Add("back", group, "Back out a level of drilling down", K(KeyCode.Left, KeyModifiers.Alt));
        return map;
    }
}
