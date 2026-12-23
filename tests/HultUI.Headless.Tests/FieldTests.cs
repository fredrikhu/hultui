using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>A form's fields (plan 25, step 2.2): the label, the star, the error and the hint, what each says to
/// a reader, a click on a label, and the first error of a form.</summary>
public class FieldTests
{
    private static HeadlessSession Mount(Element root)
    {
        var session = HeadlessSession.Create(500, 400);
        session.Window.SetRoot(Flex.Column(gap: 12f).Padding(20f).Children(root));
        session.PumpFrame();
        return session;
    }

    private static AccessibilityNode NodeOf(HeadlessSession session, Element element)
    {
        static AccessibilityNode? Find(AccessibilityNode node, ElementId id)
        {
            if (node.ElementId == id) return node;
            foreach (var child in node.Children)
                if (Find(child, id) is { } found) return found;
            return null;
        }
        return Find(session.Window.AccessibilityTree, element.Id) ?? throw new InvalidOperationException("no node");
    }

    /// <summary>A form as an app builds one: everything new at each build.</summary>
    private sealed class Form : Component
    {
        public string? EmailError, AgeError, Hint = "Used only to sign in";
        public string Label = "Email address", Address = "";
        public bool Required = true;
        public readonly Ref<TextInputElement> Email = new(), Age = new();
        public readonly Ref<FieldElement> Field = new();
        public Action? Send;
        private readonly Signal<int> _changes = new(0);

        public override Element Build() => Flex.Column(gap: 12f + 0 * _changes.Value).Padding(20f).Width(300f).Children(
            Core.Builders.Field.New(Label, TextInput.New(Address).OnTextChanged(v => Address = v).WithRef(Email)).Required(Required).Hint(Hint).Error(EmailError).WithRef(Field),
            Core.Builders.Field.New("Age", TextInput.New("").WithRef(Age)).Error(AgeError),
            Button.New("Send").OnClick(_ => Send?.Invoke()));

        // By a signal, which a handler's changes wait in until it ends.
        public void Again(Action<Form> change) { change(this); _changes.Value++; }
    }

    private static HeadlessSession Mount(Form form)
    {
        var session = HeadlessSession.Create(500, 400, options: new HeadlessOptions { RecordDrawCalls = true });
        session.Window.SetRoot(form.Mount());
        session.PumpFrame();
        return session;
    }

    // ── What is drawn, and what a reader is told ─────────────────────────

    [Fact]
    public void AField_DrawsItsLabelStarErrorAndHint_InThatOrder_AndSaysTheSame()
    {
        var form = new Form { EmailError = "Enter an address with an @." };
        using var session = Mount(form);
        var email = form.Email.Current!;

        float Top(string text) => session.Window.GetByRole(AccessibilityRole.Label, text, exact: true).Resolve().Bounds.Y;
        var control = email.Layout.AbsoluteBorderBox;
        Assert.True(Top("Email address") < control.Y);
        Assert.True(Top("Enter an address with an @.") >= control.Bottom);
        Assert.True(Top("Used only to sign in") > Top("Enter an address with an @."));
        Assert.Contains("\"*\"", session.Window.RenderLog.ToString());

        var node = NodeOf(session, email);
        Assert.Equal(("Email address", true, "Enter an address with an @.", "Used only to sign in"),
            (node.Name, node.IsRequired, node.Error, node.Description));
        Assert.NotEqual(default, node.LabelledBy);
        // The star is for the eye: a reader hears "required".
        Assert.Null(session.Window.FindByText("*"));
    }

    [Fact]
    public void ARebuild_KeepsTheControl_AndMovesWhatIsShown()
    {
        var form = new Form();
        using var session = Mount(form);
        var email = form.Email.Current!;
        email.Focus();
        session.Window.TypeText("ada");

        form.Again(f => { f.EmailError = "Enter an address with an @."; f.Hint = null; f.Required = false; f.Label = "Email"; });
        session.PumpFrame();
        Assert.Same(email, form.Email.Current);
        Assert.Equal(("ada", true), (email.Text, email.IsFocused));
        var node = NodeOf(session, email);
        Assert.Equal(("Email", false, "Enter an address with an @.", (string?)null), (node.Name, node.IsRequired, node.Error, node.Description));
        Assert.Null(session.Window.FindByText("Used only to sign in"));

        form.Again(f => { f.EmailError = null; f.Hint = "Used only to sign in"; f.Required = true; });
        session.PumpFrame();
        node = NodeOf(session, email);
        Assert.Equal(("Email", true, (string?)null, "Used only to sign in"), (node.Name, node.IsRequired, node.Error, node.Description));
        Assert.Null(session.Window.FindByText("Enter an address with an @."));
        Assert.Same(email, form.Email.Current);
    }

    [Fact]
    public void AFieldOnScreen_IsChangedInPlace_AlsoAfterARebuild()
    {
        var form = new Form { EmailError = "Enter an address with an @." };
        using var session = Mount(form);
        var bridge = session.Window.InstallAccessibilityBridge();
        form.Again(f => { f.EmailError = null; f.Hint = null; f.Required = false; });
        session.PumpFrame();
        var (email, field) = (form.Email.Current!, form.Field.Current!);
        int Stars() => field.Children[0].Children.Count - 1;
        Assert.Equal(0, Stars());

        // Back to what the first build had.
        field.Error("Enter an address with an @.").Hint("Used only to sign in").Required();
        session.PumpFrame();
        var first = NodeOf(session, email);
        Assert.Equal((true, "Enter an address with an @.", "Used only to sign in"), (first.IsRequired, first.Error, first.Description));
        Assert.Equal((1, 4), (Stars(), field.Children.Count));

        form.Again(f => { f.EmailError = "Enter an address."; f.Hint = "Used only to sign in"; f.Required = true; });
        session.PumpFrame();
        email.Focus();
        form.Age.Current!.Focus();

        field.Error("Enter an address with a dot.").Hint("For news").Required(false);
        session.PumpFrame();
        var node = NodeOf(session, email);
        Assert.Equal((false, "Enter an address with a dot.", "For news"), (node.IsRequired, node.Error, node.Description));
        Assert.Equal((0, 4), (Stars(), field.Children.Count));
        Assert.Equal(["Email address: Enter an address with a dot."], bridge.Announcements.Select(a => a.Text));
        Assert.Null(session.Window.FindByText("Enter an address."));
        Assert.Null(session.Window.FindByText("Used only to sign in"));

        field.Error(null).Hint(null).Required();
        session.PumpFrame();
        node = NodeOf(session, email);
        Assert.Equal((true, (string?)null, (string?)null), (node.IsRequired, node.Error, node.Description));
        Assert.Equal((1, 2), (Stars(), field.Children.Count));   // the label's row and the control

        // A star that a rebuild brought.
        form.Again(f => f.Required = false);
        form.Again(f => f.Required = true);
        Assert.Equal(1, Stars());
        field.Required(false);
        Assert.Equal(0, Stars());
    }

    [Fact]
    public void AControlTheAppKeeps_IsTiedToTheFieldItIsInNow()
    {
        var kept = TextInput.New("ada");
        using var session = Mount(Field.New("Name", kept));
        for (int i = 0; i < 3; i++)
        {
            session.Window.SetRoot(Flex.Column().Padding(20f).Children(Field.New($"Name {i}", kept)));
            session.PumpFrame();
        }
        Assert.Equal("Name 2", NodeOf(session, kept).Name);
        Assert.Single(kept._refs!);
        session.Window.GetByText("Name 2").Click();
        Assert.True(kept.IsFocused);
    }

    [Fact]
    public void ItsLook_FollowsTheTheme_AfterARebuildToo()
    {
        var form = new Form();
        using var session = Mount(form);
        form.Again(f => f.EmailError = "Enter an address with an @.");
        session.PumpFrame();
        var pink = new Color(250, 0, 200);
        session.Application.Theme = new Theme { Field = new FieldTheme { Error = pink, MessageFontSize = 30f, LabelFontSize = 30f, Gap = 11f } };
        session.PumpFrame();
        var message = session.Window.GetByText("Enter an address with an @.").Bounds;
        var control = form.Email.Current!.WindowBorderBox;
        Assert.True(message.Height > 30f, $"{message.Height}");
        Assert.True(message.Y >= control.Bottom + 11f, $"{message.Y} {control.Bottom}");
        Assert.True(Count(session, new Rect(control.X - 1f, control.Y + 8f, 1f, control.Height - 16f), pink) > 5);
        Assert.True(Count(session, message, pink) > 40);

        // A part that is new on a field on screen has it too.
        form.Field.Current!.Required(false).Required();
        session.PumpFrame();
        var label = session.Window.GetByRole(AccessibilityRole.Label, "Email address").Resolve().Bounds;
        Assert.True(Count(session, new Rect(label.Right, label.Y, 20f, label.Height), pink) > 10);
        form.Field.Current!.Error("Enter an address with a dot.");
        session.PumpFrame();
        message = session.Window.GetByText("Enter an address with a dot.").Bounds;
        Assert.True(message.Height > 30f, $"{message.Height}");
        Assert.True(Count(session, message, pink) > 40);
    }

    [Fact]
    public void ALongLabelAndMessage_WrapInsideTheField()
    {
        var words = string.Join(' ', Enumerable.Repeat("word", 14));
        var field = Field.New(words, TextInput.New("")).Required().Error(words).Hint(words).Width(200f);
        using var session = Mount(field);
        var box = field.WindowBorderBox;
        foreach (var node in session.Window.GetByRole(AccessibilityRole.Label, words).All())
        {
            Assert.True(node.Bounds.Right <= box.Right + 0.5f, $"{node.Bounds} in {box}");
            Assert.True(node.Bounds.Height > 28f, $"{node.Bounds}");
        }
        Assert.Equal(box.Bottom, field.Children[^1].WindowBorderBox.Bottom, 0.5f);
    }

    [Fact]
    public void AClickOnALinkInACheckBoxsLabel_OpensTheLink_AndLeavesTheBox()
    {
        const string words = "I accept the terms of use";
        List<string> opened = [];
        var box = new Ref<CheckboxElement>();
        var label = TextElement.New(words).Links([new TextLink(words.IndexOf("terms", StringComparison.Ordinal), 12, "terms")], opened.Add).LabelFor(box);
        using var session = Mount(Flex.Row(gap: 8f).Children(Checkbox.New(false).WithRef(box), label));
        var link = session.Window.GetByRole(AccessibilityRole.Link, "terms of use").Resolve().Bounds;
        session.Window.Click(link.X + 5, link.Y + 5);
        session.PumpFrame();
        Assert.Equal(["terms"], opened);
        Assert.Equal((false, true), (box.Current!.IsChecked, label.IsFocused));

        var at = label.WindowBorderBox;   // beside the link it is the box's
        session.Window.Click(at.X + 5, at.Y + 5);
        session.PumpFrame();
        Assert.Single(opened);
        Assert.Equal((true, true), (box.Current!.IsChecked, box.Current!.IsFocused));
    }

    [Fact]
    public void AFingersTapOnALabel_FocusesItsField_AndClicksItsCheckBox()
    {
        var name = TextInput.New("");
        var dark = Checkbox.New(false);
        using var session = Mount(Flex.Column(gap: 12f).Children(Field.New("Name", name), Field.New("Dark mode", dark)));
        void Tap(string label)
        {
            var at = session.Window.GetByRole(AccessibilityRole.Label, label).Resolve().Bounds;
            session.Window.TouchDown(1, at.X + 5, at.Y + 5);
            Assert.False(name.IsFocused);   // at the tap, not at the press
            session.Window.TouchUp(1);
            session.PumpFrame();
        }
        Tap("Name");
        Assert.True(name.IsFocused);
        session.Window.Window.SetFocus(null);
        Tap("Dark mode");
        Assert.Equal((true, true), (dark.IsFocused, dark.IsChecked));
    }

    [Fact]
    public void ARebuildThatChangesNothing_TellsAReaderNothing()
    {
        var form = new Form { EmailError = "Enter an address with an @." };
        using var session = Mount(form);
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();
        for (int i = 0; i < 3; i++)
        {
            form.Again(_ => { });
            session.PumpFrame();
        }
        Assert.DoesNotContain(bridge.Diffs, d => !d.IsEmpty);
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
    }

    [Fact]
    public void TheErrorsOutline_IsRoundTheControl_InTheErrorColour()
    {
        var form = new Form();
        using var session = Mount(form);
        var ring = session.Application.Theme.ErrorColor;
        int Ringed() { session.PumpFrame(); var box = form.Email.Current!.WindowBorderBox; return Count(session, new Rect(box.X - 1f, box.Y + 8f, 1f, box.Height - 16f), ring); }
        Assert.Equal(0, Ringed());
        form.Again(f => f.EmailError = "Enter an address with an @.");
        Assert.True(Ringed() > 5, $"{Ringed()} pixels");
    }

    private static int Count(HeadlessSession session, Rect box, Color color)
    {
        using var image = session.Window.CapturePixels();
        using var pixels = image.PeekPixels();
        int count = 0;
        for (int y = (int)box.Y; y < box.Bottom; y++)
            for (int x = (int)box.X; x < box.Right; x++)
                if (pixels.GetPixelColor(x, y) is var p && Math.Abs(p.Red - color.R) + Math.Abs(p.Green - color.G) + Math.Abs(p.Blue - color.B) < 24) count++;
        return count;
    }

    // ── What a control under the label is ────────────────────────────────

    [Fact]
    public void AControlWithSomethingBesideIt_IsTheOneTheLabelIsFor()
    {
        var folder = new Ref<TextInputElement>();
        var field = Field.New("Folder", Flex.Row(gap: 8f).Children(TextInput.New("C:/").FlexGrow(1).WithRef(folder), Button.New("Browse")), folder)
            .Required().Error("Choose a folder that exists.");
        using var session = Mount(field);
        var node = NodeOf(session, folder.Current!);
        Assert.Equal(("Folder", true, "Choose a folder that exists."), (node.Name, node.IsRequired, node.Error));
        Assert.Equal("Browse", session.Window.GetByRole(AccessibilityRole.Button).Resolve().Name);
        Assert.Throws<ArgumentException>(() => Field.New("Folder", Box.New(), new Ref<TextInputElement>()));
    }

    [Fact]
    public void RadioButtonsUnderALabel_AreAGroupWithItsName()
    {
        var sizes = Flex.Column(gap: 4f).Children(RadioButton.New("size", false, "Small"), RadioButton.New("size", false, "Large"));
        using var session = Mount(Field.New("Size", sizes).Required().Error("Choose a size."));
        var node = NodeOf(session, sizes);
        Assert.Equal((AccessibilityRole.Group, "Size", true, "Choose a size."), (node.Role, node.Name, node.IsRequired, node.Error));
        Assert.Equal(["Small", "Large"], node.Children.Select(c => c.Name));
    }

    [Fact]
    public void ACheckBox_KeepsItsOwnText_WithoutALabelAboveIt()
    {
        var terms = Checkbox.New(false, "I accept the terms");
        using var session = Mount(Field.New(terms).Required().Error("Accept the terms."));
        var node = NodeOf(session, terms);
        Assert.Equal((AccessibilityRole.Checkbox, "I accept the terms", true, "Accept the terms."), (node.Role, node.Name, node.IsRequired, node.Error));
    }

    [Fact]
    public void AControlsOwnDescription_StaysOverTheHint()
    {
        var name = TextInput.New("").AccessibleDescription("As in your passport.");
        using var session = Mount(Field.New("Name", name).Hint("First and last name"));
        Assert.Equal("As in your passport.", NodeOf(session, name).Description);
    }

    // ── A click on a label ───────────────────────────────────────────────

    [Fact]
    public void APressOnALabel_FocusesItsField_WithoutLeavingItFirst()
    {
        var form = new Form();
        using var session = Mount(form);
        int left = 0;
        form.Email.Current!.On<BlurEvent>(_ => left++);
        session.Window.GetByText("Email address").Click();
        Assert.True(form.Email.Current!.IsFocused);
        session.Window.GetByText("Email address").Click();
        Assert.True(form.Email.Current!.IsFocused);
        Assert.Equal(0, left);
        session.Window.GetByText("Age").Click();
        Assert.True(form.Age.Current!.IsFocused);

        form.Email.Current!.Enabled(false);
        session.Window.GetByText("Email address").Click();
        Assert.False(form.Email.Current!.IsFocused);
    }

    [Theory]
    [InlineData("check box")]
    [InlineData("switch")]
    [InlineData("radio button")]
    public void AClickOnTheLabelOfAnOnOffControl_ClicksIt(string kind)
    {
        var told = new List<bool>();
        Element control = kind switch
        {
            "check box" => Checkbox.New(false).OnCheckedChanged(told.Add),
            "switch" => ToggleSwitch.New(false).OnToggled(told.Add),
            _ => RadioButton.New("g", false),
        };
        using var session = Mount(Field.New("Dark mode", control));
        session.Window.GetByText("Dark mode").Click();
        session.PumpFrame();
        Assert.True(control.IsFocused);
        if (control is RadioButtonElement radio) Assert.True(radio.IsChecked);
        else Assert.Equal([true], told);

        control.Enabled(false);
        session.Window.GetByText("Dark mode").Click();
        Assert.True(told.Count <= 1);
    }

    /// <summary>A check box takes the pointer on 24 px, but not on the words of the next field's label.</summary>
    [Fact]
    public void AClickOnALabel_IsItsOwnFields_AlsoCloseUnderACheckBox()
    {
        var box = Checkbox.New(false);
        var name = TextInput.New("");
        using var session = Mount(Flex.Column(gap: 1f).AlignItems(AlignItems.FlexStart).Children(box, Field.New("Name", name)));
        var small = box.WindowBorderBox;
        var label = session.Window.GetByText("Name").Bounds;
        float y = label.Y + 1;
        Assert.True(y < small.Bottom + (24 - small.Height) / 2, "not in the check box's area: nothing to test");

        session.Window.Click(label.X + 3, y);
        session.PumpFrame();
        Assert.Equal((false, true), (box.IsChecked, name.IsFocused));
    }

    // ── New errors ───────────────────────────────────────────────────────

    [Fact]
    public void ANewError_IsAnnounced_OnAFieldThatWasLeft_AndNoOther()
    {
        var form = new Form();
        using var session = Mount(form);
        var bridge = session.Window.InstallAccessibilityBridge();
        List<string> Said() => [.. bridge.Announcements.Select(a => a.Text)];

        // Not one the user has not been in.
        form.Again(f => f.EmailError = "Enter an address.");
        session.PumpFrame();
        Assert.Empty(Said());
        // Not the focused one: the reader says that itself.
        form.Email.Current!.Focus();
        form.Again(f => f.EmailError = "Enter an address with an @.");
        session.PumpFrame();
        Assert.Empty(Said());

        form.Age.Current!.Focus();
        form.Again(f => f.EmailError = "Enter an address with a dot.");
        session.PumpFrame();
        Assert.Equal(["Email address: Enter an address with a dot."], Said());
        // Once, and not as it goes.
        form.Again(_ => { });
        form.Again(f => f.EmailError = null);
        session.PumpFrame();
        Assert.Single(Said());
        // Nor when the user is back in it.
        form.Email.Current!.Focus();
        form.Again(f => f.EmailError = "Enter an address.");
        session.PumpFrame();
        Assert.Single(Said());
    }

    [Fact]
    public void FocusFirstError_GoesToTheFirstOne_OnceTheFormIsBuiltAgain()
    {
        var form = new Form();
        using var session = Mount(form);
        // From a handler, which ends before the form is built with its errors.
        void Send(string? email, string? age)
        {
            form.Send = () =>
            {
                form.Again(f => { f.EmailError = email; f.AgeError = age; });
                Field.FocusFirstError(form.Field.Current!.Parent);
                Assert.Null(form.Email.Current!.AccessibleError);
            };
            session.Window.GetByText("Send").Click();
            session.PumpFrame();
        }
        Send(null, null);
        Assert.False(form.Email.Current!.IsFocused || form.Age.Current!.IsFocused);
        Send(null, "Enter your age.");
        Assert.True(form.Age.Current!.IsFocused);
        Send("Enter an address.", "Enter your age.");
        Assert.True(form.Email.Current!.IsFocused);
        Field.FocusFirstError(null);
    }

    [Fact]
    public void AFormThatWasSent_AnnouncesNoErrors_TheReaderSaysTheFocusedOne()
    {
        var form = new Form();
        using var session = Mount(form);
        var bridge = session.Window.InstallAccessibilityBridge();
        form.Email.Current!.Focus();
        form.Age.Current!.Focus();
        session.Window.GetByText("Send").Element.Focus();
        session.PumpFrame();

        form.Again(f => { f.EmailError = "Enter an address."; f.AgeError = "Enter your age."; });
        form.Age.Current!.Announce("Not sent");   // the app's own words stay
        Field.FocusFirstError(form.Field.Current!.Parent);
        session.PumpFrames(2);
        Assert.True(form.Email.Current!.IsFocused);
        Assert.Equal(["Not sent"], bridge.Announcements.Select(a => a.Text));

        // Without the move of the focus it is told.
        form.Again(f => { f.EmailError = null; f.AgeError = "Enter a number."; });
        session.PumpFrame();
        Assert.Equal(["Not sent", "Age: Enter a number."], bridge.Announcements.Select(a => a.Text));
    }

    [Fact]
    public void FocusFirstError_PassesALongTextInAGroup_WhichIsAStopForItsKeysAlone()
    {
        var terms = ScrollView.Vertical().Height(60f).Children(TextB.New(string.Join('\n', Enumerable.Range(1, 40))));
        var agree = Checkbox.New(false, "I agree");
        var form = Flex.Column(gap: 12f).Children(Field.New("Terms", Flex.Column(gap: 8f).Children(terms, agree)).Error("Agree to the terms."));
        using var session = Mount(form);
        Field.FocusFirstError(form);
        session.PumpFrame();
        Assert.True(agree.IsFocused);
        session.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        Assert.True(terms.IsFocused);
    }

    [Fact]
    public void FocusFirstError_GoesIntoAGroup_PastADisabledField_AndScrollsToIt()
    {
        var small = RadioButton.New("size", false, "Small");
        var off = TextInput.New("");
        var page = ScrollView.New().Height(120f).Children(Flex.Column(gap: 12f).Children(
            Field.New("Name", off).Error("Enter a name."),
            Box.New().Height(600f).FlexShrink(0),
            Field.New("Size", Flex.Column().Children(small, RadioButton.New("size", false, "Large"))).Error("Choose a size.")));
        off.Enabled(false);
        using var session = Mount(page);
        Field.FocusFirstError(page);
        session.PumpFrames(2);
        Assert.True(small.IsFocused);
        Assert.True(page.ScrollOffsetY > 300f, $"{page.ScrollOffsetY}");
    }

    // ── Tests that find a field by its label ─────────────────────────────

    [Fact]
    public void GetByLabel_FollowsTheLabel_AlsoToAFieldWithANameOfItsOwn()
    {
        var named = TextInput.New("").AccessibleName("Quantity, in boxes");
        var other = TextInput.New("");
        using var session = Mount(Flex.Column().Children(Field.New("Amount", named), other));
        Assert.Same(named, session.Window.GetByLabel("Amount", exact: true).Resolve().Element);
    }

    [Fact]
    public void GetByLabel_FollowsTheLabel_WhereverItStands()
    {
        var at = new Ref<TextInputElement>();
        var tied = TextInput.New("").AccessibleName("Quantity, in boxes").WithRef(at);
        var after = TextInput.New("");
        using var session = Mount(Flex.Column().Children(TextB.New("Price"), tied, TextB.New("Amount").LabelFor(at), after));
        Assert.Same(tied, session.Window.GetByLabel("Amount", exact: true).First.Resolve().Element);
        Assert.Empty(session.Window.GetByLabel("Price", exact: true).All());
    }
}
