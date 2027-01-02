using HultUI;

namespace Meridian;

// Windows signs out or shuts down while requests or environments have unsaved edits.
public sealed partial class MeridianApp
{
    /// <summary>The user decides: Windows shows what is not saved, and "Cancel" brings them back to the tabs
    /// with the dots.</summary>
    private void OnSessionEnding(SessionEndRequest request)
    {
        int requests = _tabs.Count(t => t.Dirty);
        int environments = _envFiles.Count(e => _envDocs.GetValueOrDefault(e.Name)?.Edited == true);
        if (requests + environments == 0) return;
        string what = string.Join(" and ", new[] { Count(requests, "request"), Count(environments, "environment") }.Where(s => s.Length > 0));
        request.Block($"{what} {(requests + environments == 1 ? "is" : "are")} not saved.");

        static string Count(int n, string name) => n == 0 ? "" : n == 1 ? $"1 {name}" : $"{n} {name}s";
    }
}
