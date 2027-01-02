using System.Threading.Tasks;
using HultUI;

namespace VesperCommander;

// Windows signs out or shuts down while files are on their way.
public partial class CommanderApp
{
    /// <summary>Waits for a copy, move or pack that is running: ended in the middle it left half a file, or
    /// a move with some of its files here and some there. Windows shows what it waits for after five
    /// seconds, and the user may shut down anyway. One that waits for the user does not finish by itself.</summary>
    private void OnSessionEnding(SessionEndRequest request)
    {
        if (_op is { } op)
        {
            string what = op.IsPack ? $"{op.PackVerb} {op.PackTarget}".TrimEnd()
                : $"{(op.IsMove ? "Moving" : "Copying")} {op.Items.Count} {(op.Items.Count == 1 ? "item" : "items")}";
            if (op.Paused || op.Gate != null) request.Block($"{what}: paused.");
            else request.WaitFor(WhenFilesAreWritten(), $"{what}.");
        }
        else if (_editWriting) request.WaitFor(WhenFilesAreWritten(), "Updating an archive.");
    }

    private async Task WhenFilesAreWritten()
    {
        while (_op != null || _editWriting) await Task.Delay(100);
    }
}
