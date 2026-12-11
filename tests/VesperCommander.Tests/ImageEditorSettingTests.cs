using Xunit;

namespace VesperCommander.Tests;

/// <summary>The Image editor setting off Windows. Its old default was Paint on every platform, and
/// off Windows that only ever fell through to the default viewer, which can't edit. Empty now means
/// the first paint program installed, and the default app when there is none.</summary>
public class ImageEditorSettingTests
{
    [NotWindowsFact("the old default only needs undoing where Paint doesn't exist")]
    public void TheOldPaintDefaultReadsBackAsAutomatic_ACustomOneIsKept()
    {
        var saved = Environment.GetEnvironmentVariable("VESPER_CONFIG_DIR");
        var dir = Directory.CreateTempSubdirectory("vesper-image-editor-").FullName;
        Environment.SetEnvironmentVariable("VESPER_CONFIG_DIR", dir);
        try
        {
            Assert.Equal("", new Settings().ImageEditor);

            var s = new Settings { ImageEditor = "mspaint.exe {file}" };
            SettingsStore.Save(s);
            Assert.Equal("", SettingsStore.Load().ImageEditor);

            s.ImageEditor = "gimp {file}";
            SettingsStore.Save(s);
            Assert.Equal("gimp {file}", SettingsStore.Load().ImageEditor);
        }
        finally
        {
            Environment.SetEnvironmentVariable("VESPER_CONFIG_DIR", saved);
            Directory.Delete(dir, recursive: true);
        }
    }

    [NotWindowsFact("automatic picks a paint program only off Windows")]
    public void AutomaticPicksTheFirstInstalled_LightweightBeforeFullEditors()
    {
        Assert.Equal("kolourpaint", FileOps.AutomaticImageEditor(Which("gimp", "kolourpaint"), "KDE"));
        Assert.Equal("gimp", FileOps.AutomaticImageEditor(Which("krita", "gimp"), "KDE"));
        Assert.Null(FileOps.AutomaticImageEditor(Which(), "KDE"));
    }

    [NotWindowsFact("automatic picks a paint program only off Windows")]
    public void OnGnomeItsOwnPaintProgramsComeFirst()
    {
        var which = Which("kolourpaint", "drawing");

        Assert.Equal("drawing", FileOps.AutomaticImageEditor(which, "ubuntu:GNOME"));
        Assert.Equal("kolourpaint", FileOps.AutomaticImageEditor(which, "KDE"));
    }

    [Fact]
    public void ASetEditorIsUsedAsItIs()
    {
        Assert.Equal("gimp {file}", FileOps.ImageEditorTemplate("gimp {file}"));
    }

    private static Func<string, string?> Which(params string[] installed) =>
        name => installed.Contains(name) ? "/usr/bin/" + name : null;
}
