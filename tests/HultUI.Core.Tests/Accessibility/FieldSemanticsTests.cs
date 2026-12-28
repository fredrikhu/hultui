using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Reactivity;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Core.Tests.Accessibility;

/// <summary>
/// What a field says of itself (plan 25, step 1.5b): its label (<see cref="TextElement.LabelFor{T}"/>), whose
/// words are its name, that it has to be filled in, and what is wrong with it; and what a change of each is
/// told as.
/// </summary>
public class FieldSemanticsTests
{
    private static BoxElement Root(params Element[] children) =>
        Box.New().AccessibleRole(AccessibilityRole.Application).Children(children);

    private static AccessibilityNode NodeIn(AccessibilityNode tree, Element element) =>
        Find(tree, element.Id) ?? throw new InvalidOperationException("not in the tree");

    private static AccessibilityNode? Find(AccessibilityNode node, ElementId id) =>
        node.ElementId == id ? node : node.Children.Select(c => Find(c, id)).FirstOrDefault(n => n is not null);

    private static AccessibilityNode NodeOf(Element element, params Element[] others) =>
        NodeIn(AccessibilityTreeBuilder.Build(Root([.. others, element])), element);

    private sealed class Observer : IElementPropertyObserver
    {
        public readonly List<(Element, string)> Told = [];
        public void OnElementPropertyChanged(Element element, string propertyName) => Told.Add((element, propertyName));
    }

    // ── A label ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALabelsWords_AreItsFieldsName_WhicheverIsBuiltFirst(bool fieldFirst)
    {
        var field = new Ref<TextInputElement>();
        TextInputElement Email() => (TextInputElement)new TextInputElement { Placeholder = "name@example.com" }.WithRef(field);
        TextElement label;
        TextInputElement input;
        if (fieldFirst)
        {
            input = Email();
            label = TextB.New("Email address").LabelFor(field);
        }
        else
        {
            label = TextB.New("Email address").LabelFor(field);
            input = Email();
        }
        var tree = AccessibilityTreeBuilder.Build(Root(label, input));
        var (labelNode, inputNode) = (NodeIn(tree, label), NodeIn(tree, input));

        Assert.Equal(("Email address", label.Id), (inputNode.Name, inputNode.LabelledBy));
        Assert.Null(inputNode.LabelFor);
        Assert.Equal(("Email address", input.Id), (labelNode.Name, labelNode.LabelFor));
        Assert.Null(labelNode.LabelledBy);
    }

    [Fact]
    public void TheNameTheAppGives_ComesBeforeTheLabels_AndTheLabelsBeforeAllTheRest()
    {
        var field = new Ref<CheckboxElement>();
        var label = TextB.New("Newsletter").LabelFor(field);
        var box = Checkbox.New(false, "Yes, please");
        box.WithRef(field);
        Assert.Equal("Newsletter", NodeOf(box, label).Name);

        label.AccessibleName = "Newsletter, weekly";   // the label's own name is said for its text
        Assert.Equal("Newsletter, weekly", NodeOf(box, label).Name);

        box.AccessibleName = "Send me the newsletter";
        var node = NodeOf(box, label);
        Assert.Equal(("Send me the newsletter", label.Id), (node.Name, node.LabelledBy));   // still its label

        // A label with no words names nothing.
        box.AccessibleName = null;
        label.AccessibleName = null;
        label.Content = "";
        Assert.Equal("Yes, please", NodeOf(box, label).Name);
    }

    /// <summary>What a control shows when it has no name of its own is not lost when a label gives it one:
    /// a dropdown's choice is its value then, and a button's text stays in the tree.</summary>
    [Fact]
    public void WhatALabelledControlHolds_IsStillTold()
    {
        var country = new Ref<DropdownElement>();
        var dropdown = Dropdown.New(["Norway", "Sweden"], 1);
        Assert.Equal("Sweden", NodeOf(dropdown).Name);
        dropdown.WithRef(country);
        var node = NodeOf(dropdown, TextB.New("Country").LabelFor(country));
        Assert.Equal(("Country", "Sweden"), (node.Name, node.Value));

        var file = new Ref<ButtonElement>();
        var button = Button.New("Choose…");
        button.WithRef(file);
        Assert.Empty(NodeOf(button).Children);
        node = NodeOf(button, TextB.New("Picture").LabelFor(file));
        Assert.Equal("Picture", node.Name);
        Assert.Equal("Choose…", Assert.Single(node.Children).Name);
    }

    [Fact]
    public void ALabelMakesANodeOfItsField_AsANameDoes()
    {
        var group = new Ref<BoxElement>();
        var box = Box.New();
        box.WithRef(group);
        Assert.Equal("Delivery", NodeOf(box, TextB.New("Delivery").LabelFor(group)).Name);
    }

    [Fact]
    public void ALabelThatIsNotInATree_LabelsNothing_AndOneHiddenFromReadersStillNamesItsField()
    {
        var field = new Ref<TextInputElement>();
        var input = TextInput.New("");
        input.WithRef(field);
        var label = TextB.New("Email address").LabelFor(field);
        var node = NodeOf(input);
        Assert.Null(node.Name);
        Assert.Null(node.LabelledBy);

        label.AccessibilityHidden = true;
        var tree = AccessibilityTreeBuilder.Build(Root(label, input));
        Assert.Equal("Email address", NodeIn(tree, input).Name);
        Assert.Null(Find(tree, label.Id));
    }

    [Fact]
    public void TheLastTextBuiltForAField_IsItsLabel()
    {
        var field = new Ref<TextInputElement>();
        var input = TextInput.New("");
        input.WithRef(field);
        var first = TextB.New("Email").LabelFor(field);
        var last = TextB.New("Email address").LabelFor(field);
        var tree = AccessibilityTreeBuilder.Build(Root(first, last, input));
        Assert.Equal(("Email address", last.Id), (NodeIn(tree, input).Name, NodeIn(tree, input).LabelledBy));
        Assert.Equal((null, input.Id), (NodeIn(tree, first).LabelFor, NodeIn(tree, last).LabelFor));
    }

    /// <summary>A form as an app builds it: rebuilt whole on a change, and patched into the live one.</summary>
    private sealed class Form : Component
    {
        public string Words = "Email";
        public bool Labelled = true, LabelsTheSecond, WithRefs = true;
        public readonly Ref<TextInputElement> First = new(), Second = new();
        public readonly Ref<TextElement> Label = new();

        public override Element Build()
        {
            var label = TextB.New(Words);
            label.WithRef(Label);
            if (Labelled) label.LabelFor(LabelsTheSecond ? Second : First);
            var first = TextInput.New("");
            var second = TextInput.New("");
            if (WithRefs)
            {
                first.WithRef(First);
                second.WithRef(Second);
            }
            return Root(label, first, second);
        }

        public Element Live = null!;
        public void Rebuild() => TreeDiffer.Reconcile(s_parent, Live, Build());
        private static readonly BoxElement s_parent = Box.New();
    }

    [Fact]
    public void ARebuild_KeepsTheLiveLabelAndField_AndTellsWhatChanged()
    {
        var form = new Form();
        form.Live = form.Build();
        var observer = new Observer();
        form.Live.AccessibilityObserver = observer;
        // The elements in the window, which a rebuild keeps.
        var (label, first, second) = ((TextElement)form.Live.Children[0], (TextInputElement)form.Live.Children[1], (TextInputElement)form.Live.Children[2]);
        (string? First, string? Second) Names()
        {
            var tree = AccessibilityTreeBuilder.Build(form.Live);
            Assert.Equal(label.Id, (NodeIn(tree, first).LabelledBy ?? NodeIn(tree, second).LabelledBy) ?? label.Id);
            return (NodeIn(tree, first).Name, NodeIn(tree, second).Name);
        }
        Assert.Equal(("Email", null), Names());

        form.Rebuild();
        Assert.Same(label, form.Label.Current);
        Assert.Empty(observer.Told);
        Assert.Equal(("Email", null), Names());

        form.Words = "Email address";
        form.Rebuild();
        Assert.Equal([(label, AccessibilityProperties.Name)], observer.Told);
        Assert.Equal(("Email address", null), Names());

        // The same text for the other field.
        observer.Told.Clear();
        form.LabelsTheSecond = true;
        form.Rebuild();
        Assert.Equal([(label, AccessibilityProperties.Label)], observer.Told);
        Assert.Equal((null, "Email address"), Names());

        observer.Told.Clear();
        form.Labelled = false;
        form.Rebuild();
        Assert.Equal([(label, AccessibilityProperties.Label)], observer.Told);
        Assert.Equal((null, null), Names());
        Assert.Null(label.Semantics);
    }

    /// <summary>A field built without its ref, and given it by a later build: the live field takes the
    /// build's refs, which it finds its label through.</summary>
    [Fact]
    public void AFieldGivenItsRefByALaterBuild_IsLabelledFromThenOn()
    {
        var form = new Form { WithRefs = false };
        form.Live = form.Build();
        var first = form.Live.Children[1];
        Assert.Null(NodeIn(AccessibilityTreeBuilder.Build(form.Live), first).Name);

        var observer = new Observer();
        form.Live.AccessibilityObserver = observer;
        form.WithRefs = true;
        form.Rebuild();
        Assert.Equal([(first, AccessibilityProperties.Label)], observer.Told);
        Assert.Same(first, form.First.Current);
        Assert.Equal("Email", NodeIn(AccessibilityTreeBuilder.Build(form.Live), first).Name);
    }

    /// <summary>A build that gives the first field's ref to the second: the first keeps the ref it was built
    /// with, which is not its own any more.</summary>
    [Fact]
    public void ARefThatIsAnotherFieldsNow_LabelsThatOne()
    {
        var age = new Ref<TextInputElement>();
        var label = TextB.New("Age").LabelFor(age);
        var (first, second) = (TextInput.New(""), TextInput.New(""));
        first.WithRef(age);
        second.WithRef(age);
        var tree = AccessibilityTreeBuilder.Build(Root(label, first, second));
        Assert.Null(NodeIn(tree, first).Name);
        Assert.Null(NodeIn(tree, first).LabelledBy);
        Assert.Equal(("Age", label.Id), (NodeIn(tree, second).Name, NodeIn(tree, second).LabelledBy));
        Assert.Equal(second.Id, NodeIn(tree, label).LabelFor);
    }

    // ── Required, and what is wrong ──

    [Fact]
    public void AFieldSaysThatItIsRequired_AndWhatIsWrongWithIt()
    {
        var input = TextInput.New("12").AccessibleName("Postcode");
        var node = NodeOf(input);
        Assert.Equal((false, null), (node.IsRequired, node.Error));
        Assert.Null(node.Semantics);

        input.AccessibleRequired().AccessibleError("Enter five digits.");
        node = NodeOf(input);
        Assert.Equal((true, "Enter five digits."), (node.IsRequired, node.Error));
        Assert.Same(input.Semantics, node.Semantics);   // the element's own: no copy for a field with no label
        Assert.Null(node.Description);

        input.AccessibleError("");   // nothing is wrong: a check that gives an empty text, as many do
        Assert.Null(input.AccessibleError);
        Assert.Null(NodeOf(input).Error);
    }

    [Theory]
    [InlineData("Enter five digits.", null, "Enter five digits.")]
    [InlineData(null, "For delivery.", "For delivery.")]
    [InlineData("Enter five digits.", "For delivery.", "Enter five digits. For delivery.")]
    [InlineData("Enter five digits", "For delivery.", "Enter five digits. For delivery.")]
    [InlineData("Enter five digits.", "Enter five digits.", "Enter five digits.")]
    [InlineData("Enter five digits.", "", "Enter five digits.")]
    public void WhereAPlatformHasOneTextForBoth_TheErrorComesFirst(string? error, string? description, string? said)
    {
        var input = TextInput.New("").AccessibleError(error);
        input.AccessibleDescription = description;
        Assert.Equal(said, NodeOf(input).ErrorAndDescription);
    }

    [Fact]
    public void AGroupWithSomethingWrong_IsANode()
    {
        var group = Box.New().AccessibleError("Choose one.");
        Assert.Equal("Choose one.", NodeOf(group).Error);
    }

    [Fact]
    public void ARebuiltField_TellsWhatChanged()
    {
        var observer = new Observer();
        var live = TextInput.New("").AccessibleRequired().AccessibleError("Enter your age.");
        live.AccessibilityObserver = observer;
        IEnumerable<string> Told() => observer.Told.Select(t => t.Item2);

        live.PatchFrom(TextInput.New("").AccessibleRequired().AccessibleError("Enter your age."));
        Assert.Empty(Told());

        live.PatchFrom(TextInput.New("").AccessibleError("Enter your age."));
        Assert.Equal([AccessibilityProperties.IsRequired], Told());

        observer.Told.Clear();
        live.PatchFrom(TextInput.New("").AccessibleError("Enter your age in years."));
        Assert.Equal([AccessibilityProperties.Error], Told());

        observer.Told.Clear();
        live.PatchFrom(TextInput.New(""));
        Assert.Equal([AccessibilityProperties.Error], Told());
        Assert.Null(live.Semantics);
    }

    // ── What a change is told as, by a diff and by the walk that writes into the applied tree ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachChange_IsToldOnce(bool inPlace)
    {
        var field = new Ref<TextInputElement>();
        var input = TextInput.New("").AutomationId("input");
        input.WithRef(field);
        var label = TextB.New("Age").LabelFor(field);
        var root = Root(label, input);
        var tree = AccessibilityTreeBuilder.Build(root);
        List<string> Changes()
        {
            if (!inPlace)
            {
                var next = AccessibilityTreeBuilder.Build(root);
                var diff = AccessibilityTreeDiffer.Diff(tree, next);
                tree = next;
                return diff.PropertyChanged.Select(c => $"{c.Node.Role} {c.PropertyName}").ToList();
            }
            var refresh = new AccessibilityTreeBuilder.LayoutRefresh();
            Assert.True(AccessibilityTreeBuilder.TryRefreshInPlace(tree, root, [], null, refresh), refresh.Mismatch);
            var told = refresh.Changes.Select(c => $"{c.Node.Role} {c.PropertyName}").ToList();
            refresh.Apply();
            return told;
        }
        Assert.Empty(Changes());

        input.AccessibleRequired = true;
        Assert.Equal(["TextInput IsRequired"], Changes());

        input.AccessibleError = "Enter your age.";
        Assert.Equal(["TextInput Error"], Changes());
        input.AccessibleError = "Enter your age in years.";
        Assert.Equal(["TextInput Error"], Changes());
        input.AccessibleError = null;
        Assert.Equal(["TextInput Error"], Changes());

        label.Content = "Your age";
        Assert.Equal(["Label Name", "TextInput Name"], Changes());

        label.LabelFor(new Ref<TextInputElement>());
        Assert.Equal(["Label Label", "TextInput Name", "TextInput Label"], Changes());
    }

    [Fact]
    public void AChangeOfWhatIsWrong_CarriesTheNodeAsItWas()
    {
        var input = TextInput.New("").AccessibleError("Enter your age.");
        var root = Root(input);
        var before = AccessibilityTreeBuilder.Build(root);
        input.AccessibleError = null;
        var change = Assert.Single(AccessibilityTreeDiffer.Diff(before, AccessibilityTreeBuilder.Build(root)).PropertyChanged);
        Assert.Equal(("Enter your age.", null), (change.Previous!.Error, change.Node.Error));
    }

    /// <summary>A reader may hold a node after its window is gone: a label's holds no ref to the field, which
    /// holds the whole page.</summary>
    [Fact]
    public void ALabelsNode_HoldsNoElement()
    {
        var field = new Ref<TextInputElement>();
        var input = TextInput.New("");
        input.WithRef(field);
        var label = TextB.New("Age").LabelFor(field);
        Assert.NotNull(label.Semantics!.LabelFor);
        Assert.Null(NodeOf(label, input).Semantics!.LabelFor);
        Assert.Null(NodeOf(TextB.New("Age").LabelFor(new Ref<TextInputElement>())).Semantics!.LabelFor);
    }
}
