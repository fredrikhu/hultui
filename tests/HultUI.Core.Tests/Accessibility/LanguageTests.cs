using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Localization;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Core.Tests.Accessibility;

/// <summary>
/// The language of an element's words (plan 25, step 3.4): what is a tag, who has whose, and what a node
/// says of it.
/// </summary>
public sealed class LanguageTests : IDisposable
{
    public void Dispose() => Strings.Language = null;

    [Theory]
    [InlineData("sv")]
    [InlineData("pt-BR")]
    [InlineData("zh-Hant-TW")]
    [InlineData("es-419")]
    [InlineData("en-x-us")]
    public void ATag_IsTakenAsItIs(string tag)
    {
        Assert.Equal(tag, TextB.New("x").Language(tag).Language);
        Strings.Language = tag;
        Assert.Equal(tag, Strings.Language);
    }

    [Theory]
    [InlineData("sv_SE")]
    [InlineData("sv_SE.UTF-8")]
    [InlineData("s")]
    [InlineData("sv-")]
    [InlineData("-sv")]
    [InlineData("sv--SE")]
    [InlineData("sv SE")]
    [InlineData("svenska språket")]
    [InlineData("undetermined")]
    [InlineData("419")]
    public void WhatIsNoTag_IsRefused_AndChangesNothing(string tag)
    {
        var text = TextB.New("x").Language("fr");
        Assert.Throws<ArgumentException>(() => text.Language(tag));
        Assert.Equal("fr", text.Language);
        Assert.Throws<ArgumentException>(() => Strings.Language = tag);
        Assert.Null(Strings.Language);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void None_IsNone(string? none)
    {
        Assert.Null(TextB.New("x").Language("fr").Language(none).Language);
        Strings.Language = "sv";
        Strings.Language = none;
        Assert.Null(Strings.Language);
    }

    /// <summary>A layout box has no node, and what is in it has its language all the same; the nearest one
    /// counts, and a sibling has none of it.</summary>
    [Fact]
    public void WhatIsInsideAnElement_IsInItsLanguage()
    {
        TextElement inFrench = TextB.New("Bonjour"), inGerman = TextB.New("Guten Tag").Language("de"), beside = TextB.New("Hello");
        var box = Flex.Column().Language("fr").Children(Flex.Row().Children(inFrench, Button.New("Fermer")), inGerman);
        var root = Box.New().AccessibleRole(AccessibilityRole.Application).Children(box, beside);

        var nodes = AccessibilityTreeBuilder.Build(root).Children;
        Assert.Equal([("Bonjour", "fr"), ("Fermer", "fr"), ("Guten Tag", "de"), ("Hello", null)],
            nodes.Select(n => (n.Name, n.Language)));
        Assert.Same(nodes[0].Semantics, nodes[1].Semantics);   // one object for the whole part

        box.Language = "it";
        Assert.Equal(["it", "it", "de", null], AccessibilityTreeBuilder.Build(root).Children.Select(n => n.Language));
    }

    /// <summary>What else an element says of itself stays, and a label keeps its field.</summary>
    [Fact]
    public void ItGoesWithWhatElseAnElementSays()
    {
        var field = new HultUI.Core.Reactivity.Ref<TextInputElement>();
        var box = Flex.Column().Language("fr").Children(
            TextB.New("Titre").Heading(2), TextB.New("Nom").LabelFor(field), TextInput.New("").AccessibleRequired().WithRef(field));
        var root = Box.New().AccessibleRole(AccessibilityRole.Application).Children(box);

        var nodes = AccessibilityTreeBuilder.Build(root).Children;
        Assert.Equal((2, "fr"), (nodes[0].HeadingLevel, nodes[0].Language));
        Assert.Equal((nodes[2].ElementId, "fr"), (nodes[1].LabelFor!.Value, nodes[1].Language));
        Assert.Equal((true, "Nom", "fr"), (nodes[2].IsRequired, nodes[2].Name, nodes[2].Language));
    }
}
