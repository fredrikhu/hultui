namespace HultUI.Core.Elements;

/// <summary>What a <see cref="ComboBoxElement.CompletionSource"/> is asked: the value and the caret,
/// a UTF-16 index into it.</summary>
public readonly record struct CompletionRequest(string Text, int Caret);
