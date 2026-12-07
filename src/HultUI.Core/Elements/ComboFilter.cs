namespace HultUI.Core.Elements;

/// <summary>How a <see cref="ComboBoxElement"/>'s history list matches what is typed, ignoring case.</summary>
public enum ComboFilter : byte
{
    /// <summary>Every entry, whatever is typed.</summary>
    None,
    /// <summary>Entries that start with the value.</summary>
    StartsWith,
    /// <summary>Entries that hold the value anywhere.</summary>
    Contains,
}
