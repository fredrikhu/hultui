using Family = HultUI.Godot.VulkanLoader.QueueFamily;

namespace HultUI.Godot.Tests;

/// <summary>Which of a card's queues Godot 4.8 loads on, by its own rule (<c>command_queue_family_get</c>): HultUI must
/// not draw on that one.</summary>
public class VulkanLoaderTests
{
    private const uint Graphics = 1, Compute = 2, Transfer = 4, Sparse = 8, Decode = 32, Encode = 64;

    private static int Picked(params uint[] flags) => VulkanLoader.LoadingFamily([.. flags.Select(f => new Family { Flags = f, Count = 1 })]);

    [Fact]
    public void ACardWithAQueueForCopies_LoadsOnThat()
    {
        // GeForce RTX 4080
        Assert.Equal(1, Picked(Graphics | Compute | Transfer | Sparse, Transfer | Sparse, Compute | Transfer | Sparse,
            Transfer | Sparse | Decode, Transfer | Sparse | Encode));
        // The same without: beside the drawing all the same.
        Assert.Equal(1, Picked(Graphics | Compute | Transfer | Sparse, Compute | Transfer | Sparse));
        Assert.Equal(2, Picked(Graphics | Compute | Transfer, Decode, Transfer));
    }

    [Fact]
    public void ACardWithOneKindOfQueue_LoadsWhereItDraws()
    {
        Assert.Equal(0, Picked(Graphics | Compute | Transfer));
        Assert.Equal(0, Picked(Graphics | Compute | Transfer, Decode));
        // The first of two alike, as Godot takes it.
        Assert.Equal(0, Picked(Graphics | Compute | Transfer, Graphics | Compute | Transfer));
    }

    [Fact]
    public void AFamilyWithoutQueues_IsNotTaken() =>
        Assert.Equal(0, VulkanLoader.LoadingFamily([new Family { Flags = Graphics | Compute | Transfer, Count = 16 }, new Family { Flags = Transfer }]));
}
