using HultUI.Core.Platform;

namespace HultUI.Godot.Tests;

public class GodotFileFiltersTests
{
    [Fact]
    public void Filters_are_written_as_Godot_reads_them() => Assert.Equal(
        ["*.png,*.jpg;Pictures", "*;All files"],
        GodotFileFilters.ToGodot([new("Pictures", "png;jpg"), new("All files", "*")]));

    [Fact]
    public void None_is_none()
    {
        Assert.Empty(GodotFileFilters.ToGodot(null));
        Assert.Empty(GodotFileFilters.ToGodot([]));
    }

    [Fact]
    public void Odd_ones_do_no_harm() => Assert.Equal(
        ["*.png,*.jpg;Pictures, all"],
        GodotFileFilters.ToGodot([new("Pictures; all", " png ;;jpg;"), new("Nothing", "")]));

    [Fact]
    public void Paths_are_the_systems_own()
    {
        string path = GodotFileFilters.ToSystem("C:/Games/save 1.dat");
        Assert.Equal(OperatingSystem.IsWindows() ? @"C:\Games\save 1.dat" : "C:/Games/save 1.dat", path);
    }
}
