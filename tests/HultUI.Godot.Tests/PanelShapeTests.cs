using G = global::Godot;

namespace HultUI.Godot.Tests;

public class PanelShapeTests
{
    // As Godot's QuadMesh: 2 by 1, facing +Z, each triangle clockwise from there.
    private static readonly PanelShape Flat = new(
        [new(-1, 0.5f, 0), new(1, 0.5f, 0), new(1, -0.5f, 0), new(-1, 0.5f, 0), new(1, -0.5f, 0), new(-1, -0.5f, 0)],
        [new(0, 0), new(1, 0), new(1, 1), new(0, 0), new(1, 1), new(0, 1)]);

    private static readonly G.Vector3 Ahead = new(0, 0, -1);

    private static void Near(G.Vector2 expected, G.Vector2? actual)
    {
        Assert.NotNull(actual);
        Assert.True(expected.DistanceTo(actual.Value) < 0.001f, $"{actual} is not {expected}");
    }

    [Fact]
    public void ARayMeetsThePictureWhereItIsShown()
    {
        for (int i = 0; i <= 20; i++)
        for (int j = 0; j <= 20; j++)
        {
            // Along the edge the triangles share too, and those of the picture.
            var on = new G.Vector2(i / 20f, j / 20f);
            var here = Flat.Meet(new G.Vector3(on.X * 2 - 1, 0.5f - on.Y, 3), Ahead);
            Near(on, here?.On);
            Assert.Equal(3, here!.Value.Far, 4);
        }
    }

    [Fact]
    public void NotBesideItOrFromBehindOrAway()
    {
        Assert.Null(Flat.Meet(new G.Vector3(1.01f, 0, 3), Ahead));
        Assert.Null(Flat.Meet(new G.Vector3(0, -0.51f, 3), Ahead));
        Assert.Null(Flat.Meet(new G.Vector3(0, 0, -3), -Ahead));
        Assert.Null(Flat.Meet(new G.Vector3(0, 0, 3), -Ahead));
        Assert.Null(Flat.Meet(new G.Vector3(0, 0, 3), G.Vector3.Right));
        Assert.Null(Flat.Meet(default, default));
    }

    [Fact]
    public void PastTheEdgeATriangleGoesOn()
    {
        for (int triangle = 0; triangle < 2; triangle++)
        {
            Near(new G.Vector2(2, 0.5f), Flat.MeetBeyond(triangle, new G.Vector3(3, 0, 3), Ahead)?.On);
            Near(new G.Vector2(0.5f, -1), Flat.MeetBeyond(triangle, new G.Vector3(0, 1.5f, 3), Ahead)?.On);
        }
        Assert.Null(Flat.MeetBeyond(2, new G.Vector3(0, 0, 3), Ahead));
        Assert.Null(Flat.MeetBeyond(-1, new G.Vector3(0, 0, 3), Ahead));
        // Looking away from the wall it is on.
        Assert.Null(Flat.MeetBeyond(0, new G.Vector3(0, 0, 3), -Ahead));
    }

    [Fact]
    public void TheNearestFrontCounts()
    {
        // Two screens one behind the other, the far one first in the mesh.
        G.Vector3[] one = [new(-1, 1, 0), new(1, 1, 0), new(1, -1, 0)];
        G.Vector2[] on = [new(0, 0), new(1, 0), new(1, 1)];
        var both = new PanelShape([.. one, .. one.Select(c => c + new G.Vector3(0, 0, 1))], [.. on, .. on]);
        var here = both.Meet(new G.Vector3(0.5f, 0.5f, 3), Ahead);
        Assert.Equal((1, 2f), (here!.Value.Triangle, here.Value.Far));
    }

    [Fact]
    public void EachPointOfThePictureIsSomewhereInSpace()
    {
        foreach (var on in new G.Vector2[] { new(0, 0), new(1, 0), new(0, 1), new(1, 1), new(0.5f, 0.5f), new(0.3f, 0.8f) })
        {
            var at = Flat.At(on);
            Assert.NotNull(at);
            Assert.True(at.Value.DistanceTo(new G.Vector3(on.X * 2 - 1, 0.5f - on.Y, 0)) < 0.001f, $"{on} is at {at}");
        }
        Assert.Null(Flat.At(new G.Vector2(1.1f, 0.5f)));
    }

    [Fact]
    public void AMeshWithNoPlaceForAPictureHasNone()
    {
        var none = new PanelShape([.. new G.Vector3[] { new(-1, 1, 0), new(1, 1, 0), new(1, -1, 0) }], new G.Vector2[3]);
        Assert.Null(none.At(new G.Vector2(0.5f, 0.5f)));
        Assert.Null(new PanelShape([], []).Meet(new G.Vector3(0, 0, 3), Ahead));
        Assert.Throws<ArgumentException>(() => new PanelShape(new G.Vector3[4], new G.Vector2[4]));
    }
}
