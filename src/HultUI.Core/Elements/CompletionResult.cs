namespace HultUI.Core.Elements;

/// <summary>Completions for the range [<see cref="ReplaceStart"/>, caret) of the value they were
/// asked for: each item's <see cref="CompletionItem.Text"/> replaces it.</summary>
public sealed record CompletionResult(int ReplaceStart, IReadOnlyList<CompletionItem> Items)
{
    /// <summary>No completions.</summary>
    public static CompletionResult Empty { get; } = new(0, []);
}
