using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

using var app = new Application("HultUI - Dropdown", 560, 860);

var heading = Color.FromHex("#1E293B");
var muted = Color.FromHex("#64748B");

string[] fruits = ["Apple", "Banana", "Cherry", "Dragonfruit", "Elderberry"];
string[] themes = ["System", "Light", "Dark"];

var picked = Text.New("Nothing picked yet.").FontSize(12f).TextColor(muted);

// The combo box's history, and the folders its completion finds: a fixed tree, so the sample
// behaves the same everywhere. Each request waits 600 ms, longer than the busy delay.
string[] recent =
[
    "/home/ada/projects", "/home/ada/Downloads", "/usr/local/bin", "/usr/share/fonts",
    "/var/log", "/etc/xdg", "/opt/tools", "/srv/www", "/tmp", "/mnt/backup",
    "/home/ada/Pictures/2026", "/usr/lib/systemd",
];
string[] folders =
[
    "/", "/bin/", "/boot/", "/dev/", "/etc/", "/home/", "/lib/", "/mnt/", "/opt/", "/proc/",
    "/root/", "/run/", "/srv/", "/sys/", "/tmp/", "/usr/", "/var/",
    "/home/ada/", "/home/ada/Documents/", "/home/ada/Downloads/", "/home/ada/Music/",
    "/home/ada/Pictures/", "/home/ada/projects/", "/home/ada/Videos/",
    "/usr/bin/", "/usr/include/", "/usr/lib/", "/usr/lib64/", "/usr/local/", "/usr/sbin/",
    "/usr/share/", "/usr/src/", "/var/cache/", "/var/lib/", "/var/log/", "/var/spool/",
    "/var/tmp/", "/etc/xdg/", "/opt/tools/", "/srv/www/",
];
var typed = Text.New("Nothing typed yet.").FontSize(12f).TextColor(muted);
var folder = ComboBox.New("/home/ada/").History(recent)
    .OnTextChanged(v => typed.Content = $"TextChanged: {v}")
    .CompleteWith(async (request, ct) =>
    {
        await Task.Delay(600, ct);
        int start = request.Caret == 0 ? 0 : request.Text.LastIndexOf('/', request.Caret - 1) + 1;
        string parent = request.Text[..start];
        string typedPart = request.Text[start..request.Caret];
        var items = folders
            .Where(f => f.Length > parent.Length && f.StartsWith(parent, StringComparison.Ordinal)
                && f.IndexOf('/', parent.Length) == f.Length - 1
                && f.AsSpan(parent.Length).StartsWith(typedPart, StringComparison.Ordinal))
            .Select(f => new CompletionItem(f[start..]))
            .ToList();
        return new CompletionResult(start, items);
    })
    .Width(Dimension.Px(420));

// A name holding an undecodable byte (U+DCE9) and a right-to-left override: both are atomic runs,
// shown as escapes in red with a dotted underline, so the name neither hides a byte nor reverses.
var escapeColor = Color.FromHex("#DC2626");
IReadOnlyList<AtomicRun>? Escapes(string value)
{
    List<AtomicRun>? runs = null;
    for (int i = 0; i < value.Length; i++)
    {
        string? shown = value[i] switch
        {
            >= '\uDC80' and <= '\uDCFF' => $"\\x{value[i] - 0xDC00:X2}",
            '\u202E' => "\\u202E",
            _ => null,
        };
        if (shown is not null)
            (runs ??= []).Add(new AtomicRun(i, 1, shown, escapeColor, TextDecoration.DottedUnderline));
    }
    return runs;
}
var name = TextInput.New("caf\uDCE9 \u202Eexe.pdf").FindAtomicRuns(Escapes).Width(Dimension.Px(300));
int part = 0;
void CycleSelection()
{
    // As Shift+F6 does in a file manager's rename: the name, the whole, the extension.
    string value = name.Text;
    int dot = value.LastIndexOf('.');
    if (dot <= 0) dot = value.Length;
    switch (part++ % 3)
    {
        case 0: name.Select(0, dot); break;
        case 1: name.Select(0, value.Length); break;
        default: name.Select(Math.Min(dot + 1, value.Length), value.Length); break;
    }
    name.Focus();
}

var root = Flex.Column(gap: 24).Padding(32).Background(Color.FromHex("#EEF2F7")).Children(

    Text.New("Dropdown").FontSize(28f).FontWeight(FontWeight.Bold).TextColor(heading).FlexShrink(0),

    Section("BASIC",
        Flex.Column(gap: 10).Children(
            Dropdown.New(fruits).Changed(i => Console.WriteLine($"fruit: {fruits[i]}")),
            Text.New("Opens on click, Enter, Space or Down. Escape closes without changing.")
                .FontSize(12f).TextColor(muted))),

    Section("PRESELECTED",
        Flex.Row(gap: 12).Children(
            Dropdown.New(themes, selectedIndex: 0).Changed(i =>
                picked.Content = $"Theme choice: {themes[i]}"),
            picked)),

    Section("KEYBOARD",
        Flex.Column(gap: 10).Children(
            Flex.Row(gap: 12).Children(
                Dropdown.New(fruits, selectedIndex: 2),
                Dropdown.New(themes, selectedIndex: 1)),
            Text.New("Tab moves between them; the list opens with the current value highlighted.")
                .FontSize(12f).TextColor(muted))),

    Section("COMBO BOX",
        Flex.Column(gap: 10).Children(
            folder,
            Text.New("Alt+Down or F4 lists recent folders, filtered by what is typed. Tab completes a " +
                "folder name; a second Tab lists the choices. Escape closes the list, then reaches the app.")
                .FontSize(12f).TextColor(muted),
            typed)),

    Section("ATOMIC RUNS",
        Flex.Column(gap: 10).Children(
            Flex.Row(gap: 12).AlignItems(AlignItems.Center).Children(
                name,
                Button.New("Cycle selection", ButtonVariant.Secondary).OnClick(_ => CycleSelection())),
            Text.New("The escapes are one character each: the caret steps over them, Backspace removes " +
                "one whole, and Copy carries the escape's text.")
                .FontSize(12f).TextColor(muted)))
);

app.SetRoot(root);
app.Run();
return;

Element Section(string title, Element body) =>
    Flex.Column(gap: 8).FlexShrink(0).Children(
        Text.New(title).FontSize(12f).FontWeight(FontWeight.SemiBold)
            .TextColor(Color.FromHex("#4F46E5")).LetterSpacing(1.5f),
        body);
