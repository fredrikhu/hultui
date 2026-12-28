using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using Xunit;

namespace HultUI.Core.Tests.Components;

/// <summary>
/// A build that throws leaves the screen as it was. The child components it had already moved
/// into the tree it was making went with that tree, and stayed off the screen until a build
/// succeeded.
/// </summary>
[Collection("Reactive")]
public class FailedBuildTests
{
    private sealed class Part(string name) : Component
    {
        public int Mounts, Unmounts;
        private string _text = name;

        public void Set(string text)
        {
            _text = text;
            MarkDirty();
        }

        protected internal override void OnMount() => Mounts++;
        protected internal override void OnUnmount() => Unmounts++;
        public override Element Build() => Text.New(_text);
    }

    private sealed class Shell(params Part[] parts) : Component
    {
        /// <summary>Called after the parts are in the new tree; what it does ends the build.</summary>
        public Action? AfterParts;
        public bool Reversed;

        public void Rebuild() => MarkDirty();

        public override Element Build()
        {
            var row = Flex.Row().Children(Text.New("before"));
            foreach (var part in Reversed ? parts.Reverse() : parts) row.AddChild(part.Mount());
            row.AddChild(Text.New("after"));
            AfterParts?.Invoke();
            return Box.New().Children(row);
        }
    }

    private static string Shown(Element e) =>
        e is TextElement t ? t.Content : string.Join(" ", e.Children.Select(Shown));

    private static void Fail() => throw new InvalidOperationException("build");

    [Fact]
    public void TheChildComponents_StayWhereTheyWere()
    {
        Part a = new("a"), b = new("b");
        var shell = new Shell(a, b);
        var top = Box.New().Children(shell.Mount());
        Assert.Equal("before a b after", Shown(top));

        shell.AfterParts = Fail;
        Assert.Throws<InvalidOperationException>(shell.Rebuild);

        Assert.Equal("before a b after", Shown(top));
        Assert.Equal((1, 0, 1, 0), (a.Mounts, a.Unmounts, b.Mounts, b.Unmounts));
    }

    [Fact]
    public void AChildComponent_GoesOnUpdating_AndTheNextGoodBuildIsShown()
    {
        Part a = new("a"), b = new("b");
        var shell = new Shell(a, b);
        var top = Box.New().Children(shell.Mount());

        shell.AfterParts = Fail;
        shell.Reversed = true;
        Assert.Throws<InvalidOperationException>(shell.Rebuild);
        a.Set("A");
        Assert.Equal("before A b after", Shown(top));

        shell.AfterParts = null;
        shell.Rebuild();
        Assert.Equal("before b A after", Shown(top));
        Assert.Equal((1, 0), (a.Mounts, a.Unmounts));
    }

    /// <summary>A part put in a container that already sits in the new tree.</summary>
    [Fact]
    public void APartAddedToAContainerAlreadyInTheTree_ComesBackToo()
    {
        Part a = new("a"), b = new("b");
        var shell = new TopDown(a, b);
        var top = Box.New().Children(shell.Mount());
        Assert.Equal("a b", Shown(top));

        shell.Broken = true;
        Assert.Throws<InvalidOperationException>(shell.Rebuild);

        Assert.Equal("a b", Shown(top));
        Assert.Equal((1, 0, 1, 0), (a.Mounts, a.Unmounts, b.Mounts, b.Unmounts));
    }

    private sealed class TopDown(Part a, Part b) : Component
    {
        public bool Broken;

        public void Rebuild() => MarkDirty();

        public override Element Build()
        {
            var row = Flex.Row();
            var root = Box.New().Children(row);
            row.AddChild(a.Mount());
            row.AddChild(b.Mount());
            if (Broken) Fail();
            return root;
        }
    }

    [Fact]
    public void AMarkMadeInTheLostTree_ReachesTheLiveOne()
    {
        Part a = new("a");
        var shell = new Shell(a);
        var top = Box.New().Children(shell.Mount());
        Clear(top);

        shell.AfterParts = () => { a.Set("longer"); Fail(); };
        Assert.Throws<InvalidOperationException>(shell.Rebuild);

        Assert.Equal("before longer after", Shown(top));
        Assert.True((top.DirtyFlags & DirtyFlags.Layout) != 0);
    }

    /// <summary>A component made by the failing build, which had taken a part of its own: the part
    /// goes back too, and a build that failed after a good one gives back only its own.</summary>
    [Fact]
    public void ABuildNestedInTheOneThatThrew_GivesItsChildrenBackToo()
    {
        Part a = new("a"), b = new("b");
        var shell = new Shell(a, b);
        var top = Box.New().Children(shell.Mount());

        shell.AfterParts = () =>
        {
            _ = new ComponentHost(new Shell(a));
            Fail();
        };
        Assert.Throws<InvalidOperationException>(shell.Rebuild);

        Assert.Equal("before a b after", Shown(top));
    }

    [Fact]
    public void ANestedBuildThatThrew_AndWasCaught_LeavesTheOuterBuildItsChildren()
    {
        Part a = new("a"), b = new("b");
        var shell = new Shell(a, b);
        var top = Box.New().Children(shell.Mount());

        shell.AfterParts = () =>
            Assert.Throws<InvalidOperationException>(() => new ComponentHost(new Shell { AfterParts = Fail }));
        shell.Rebuild();

        Assert.Equal("before a b after", Shown(top));
        Assert.Equal((1, 0, 1, 0), (a.Mounts, a.Unmounts, b.Mounts, b.Unmounts));
    }

    private static void Clear(Element e)
    {
        e.DirtyFlags = DirtyFlags.None;
        foreach (var child in e.Children) Clear(child);
    }
}
