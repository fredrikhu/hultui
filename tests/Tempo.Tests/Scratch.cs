namespace Tempo.Tests;

/// <summary>Folders a test class makes for its files, deleted when the class is done with them.</summary>
internal sealed class Scratch : IDisposable
{
    private readonly List<string> _folders = [];

    public string Folder()
    {
        string dir = Path.Combine(Path.GetTempPath(), "tempo-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        return dir;
    }

    public void Dispose()
    {
        foreach (var dir in _folders)
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
