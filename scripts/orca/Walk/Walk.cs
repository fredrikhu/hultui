// One of each control that a reader can say something about, for scripts/orca/orca.sh and the reader VM
// (checks/controls-walk.json). The Fluent sample has the tables, the links and the headings. Also in a Godot game:
// ../GodotWalk.
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Reactivity;
using HultUI.Core.RichText;
using Text = HultUI.Core.Builders.Text;

internal sealed class Walk : Component
{
    private readonly Ref<TextInputElement> _quantity = new();
    private static readonly string[] s_lines = [.. Enumerable.Range(1, 3_000).Select(i => $"Line {i}")];
    private bool _remember, _wireless;
    private int _radio = 1, _size = 1, _tab, _line, _copied;
    private string _code = "";
    private string? _codeError;

    public override Element Build()
    {
        var code = TextInput.New(_code).OnTextChanged(v => _code = v);
        code.On<BlurEvent>(_ => Set(() => _codeError = _code.Length is > 0 and < 5 ? "Enter five digits." : null));

        var fields = Flex.Column(gap: 8).Width(480).Children(
            Text.New("Settings").Heading(1),
            Text.New("Quantity").LabelFor(_quantity),
            TextInput.New("12").WithRef(_quantity),
            Field.New("Code", code).Required().Error(_codeError),
            TextInput.New("abc").ReadOnly().AccessibleName("Fixed"),
            TextInput.New("secret").Password().AccessibleName("Password"),
            TextArea.New("one\ntwo").AccessibleName("Notes").Height(48),
            Dropdown.New(["Small", "Medium", "Large"], _size).Changed(i => Set(() => _size = i)).AccessibleName("Size"),
            ComboBox.New("Oslo").History(["Bergen", "Oslo"]).AccessibleName("City"),
            NumericUpDown.New(5).AccessibleName("Copies"),
            Slider.New(30).AccessibleName("Volume"),
            DatePicker.New(new DateOnly(2026, 12, 22)).AccessibleName("From"),
            TimePicker.New(new TimeOnly(9, 30)).AccessibleName("At"),
            Checkbox.New(_remember, "Remember me").OnCheckedChanged(v => Set(() => _remember = v)),
            ToggleSwitch.New(_wireless).OnToggled(v => Set(() => _wireless = v)).AccessibleName("Wireless"),
            RadioButton.New("often", _radio == 0, "Hourly").OnRadioChanged(_ => Set(() => _radio = 0)),
            RadioButton.New("often", _radio == 1, "Daily").OnRadioChanged(_ => Set(() => _radio = 1)),
            // Checked by the machine's own checker, against English.
            TextInput.New("Fix teh typo").SpellCheck().Language("en").AccessibleName("Subject"),
            TextArea.New("The first line.\nA wrod here.").SpellCheck().Language("en").AccessibleName("Message").Height(48),
            RichTextEditor.New(new RichDocument([RichBlock.Heading(2, "Teh title"), RichBlock.Paragraph("I recieved it.")]))
                .SpellCheck().Language("en").AccessibleName("Description").Height(80));

        var rest = Flex.Column(gap: 8).Width(480).Children(
            Button.New("Delete").Enabled(false),
            Button.New("Copy").OnClick(e => ((Element)e.CurrentTarget).Announce($"{++_copied} files copied")),
            Button.New("Explain").Tooltip("What this is for"),
            Expander.New("Details", Text.New("Inside")),
            Tabs.New().Tab("First", () => Text.New("one")).Tab("Second", () => Text.New("two"))
                .Selected(_tab).OnTabChanged(i => Set(() => _tab = i)).AccessibleName("Views"),
            ProgressBar.New(0.4f).AccessibleName("Copying"),
            Box.New().Pressable(() => { }).Padding(6).AccessibleName("Card").Children(Text.New("Card")),
            Field.New("Answer in French", TextInput.New("Bonne nuit").Language("fr")),
            // Over 2,000 items: they have no nodes, and the bridge makes one when Orca asks for it.
            Lines().Height(120));

        return Flex.Row(gap: 24).Padding(16).AlignItems(AlignItems.FlexStart).Children(fields, rest);
    }

    private VirtualListElement<string> Lines()
    {
        var list = VirtualListElement<string>.New().ItemHeight(24).Items(s_lines).SelectedIndex(_line)
            .RenderWith(line => Text.New(line)).AccessibleName("Lines")
            .OnKeyDown(e =>
            {
                int to = e.Key switch { KeyCode.Up => _line - 1, KeyCode.Down => _line + 1, KeyCode.End => s_lines.Length - 1, _ => -1 };
                if (to < 0 || to >= s_lines.Length) return;
                e.Handled = true;
                Set(() => _line = to);
            });
        list.IsFocusable = true;
        return list;
    }

    private void Set(Action change)
    {
        change();
        MarkDirty();
    }
}
