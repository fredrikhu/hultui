using Xunit;

namespace VesperCommander.Tests;

/// <summary>The Terminal setting off Windows. Its old default named Windows Terminal on every
/// platform and was saved with the rest of the settings; on Linux it now means "the desktop's own
/// terminal", which is what an empty value says.</summary>
public class TerminalSettingTests
{
    [NotWindowsFact("the old default only needs undoing where Windows Terminal doesn't exist")]
    public void TheOldWindowsDefaultReadsBackAsAutomatic_ACustomOneIsKept()
    {
        var saved = Environment.GetEnvironmentVariable("VESPER_CONFIG_DIR");
        var dir = Directory.CreateTempSubdirectory("vesper-terminal-").FullName;
        Environment.SetEnvironmentVariable("VESPER_CONFIG_DIR", dir);
        try
        {
            Assert.Equal("", new Settings().Terminal);

            var s = new Settings { Terminal = "wt.exe -d {dir}" };
            SettingsStore.Save(s);
            Assert.Equal("", SettingsStore.Load().Terminal);

            s.Terminal = "kitty --single-instance";
            SettingsStore.Save(s);
            Assert.Equal("kitty --single-instance", SettingsStore.Load().Terminal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("VESPER_CONFIG_DIR", saved);
            Directory.Delete(dir, recursive: true);
        }
    }
}
