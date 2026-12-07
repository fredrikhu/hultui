namespace HultUI.Core.Elements;

/// <summary>Which list a <see cref="ComboBoxElement"/> has open.</summary>
public enum ComboListKind : byte
{
    None,
    /// <summary>Its <see cref="ComboBoxElement.History"/>, filtered by what is typed.</summary>
    History,
    /// <summary>The completions its <see cref="ComboBoxElement.CompletionSource"/> found.</summary>
    Completions,
}
