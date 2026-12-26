using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;

namespace HultUI.Godot.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>Any page: controls, lists and text in boxes of any role, some with a key, made anew by each change.</summary>
internal sealed class RandomPage(Random random) : Component
{
    private int _version;
    private readonly List<string> _long = Enumerable.Range(0, 400).Select(i => $"long {i}").ToList();

    public void Change() { _version = random.Next(); MarkDirty(); }

    public void Settle() => MarkDirty();

    public override Element Build()
    {
        var random = new Random(_version);
        var root = Flex.Column();
        for (int i = 0, n = random.Next(8); i < n; i++) root.AddChild(Any(random, 0, i));
        return root;
    }

    private Element Any(Random random, int depth, int key)
    {
        Element made = random.Next(depth > 2 ? 8 : 12) switch
        {
            0 => Text.New(random.Next(2) == 0 ? "" : $"words {random.Next(3)}"),
            1 => Button.New($"button {random.Next(3)}"),
            2 => Checkbox.New(random.Next(2) == 0, "check"),
            3 => TextInput.New(new string('x', random.Next(3))),
            4 => TextArea.New(string.Join('\n', Enumerable.Range(0, random.Next(5)).Select(_ => $"line {random.Next(2)}"))),
            5 => Dropdown.New(["one", "two"], random.Next(2)),
            6 => Slider.New(random.Next(100)),
            7 => VirtualListElement<string>.New().ItemHeight(20).Height(60).FlexShrink(0)
                .RenderWith(t => Flex.Row().Children(Text.New(t))).Items(_long.Take(random.Next(3) * 199).ToList()),
            8 or 9 => Within(ScrollView.New().Height(50)),
            _ => Within(Named(random.Next(2) == 0 ? null : "named", (AccessibilityRole)random.Next(Enum.GetValues<AccessibilityRole>().Length))),
        };
        return Keyed(made, random.Next(2) == 0 ? key.ToString() : null);

        Element Within(Element box)
        {
            for (int i = 0, n = random.Next(4); i < n; i++) box.AddChild(Any(random, depth + 1, i));
            return box;
        }
    }

    public static BoxElement Named(string? name, AccessibilityRole role)
    {
        var box = Box.New();
        (box.IsFocusable, box.AccessibleName) = (true, name);
        return box.AccessibleRole(role);
    }

    private static Element Keyed(Element element, string? key)
    {
        element.Key = key;
        return element;
    }
}
