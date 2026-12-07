namespace HultUI.Core.Elements;

/// <summary>A completion: <see cref="Text"/> goes into the field; <see cref="Label"/> (default: Text,
/// drawn through the field's <see cref="TextInputElement.AtomicRuns"/>) and <see cref="Detail"/>
/// (muted, at the row's end) are what the list shows.</summary>
public readonly record struct CompletionItem(string Text, string? Label = null, string? Detail = null);
