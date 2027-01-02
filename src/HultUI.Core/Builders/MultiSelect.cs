using HultUI.Core.Elements;

namespace HultUI.Core.Builders;

/// <summary>A dropdown with several choices: <c>MultiSelect.New(labels, chosen).Changed(now => SetChosen(now))</c>.</summary>
public static class MultiSelect
{
    public static MultiSelectElement New(IReadOnlyList<string> items, IReadOnlyList<int>? selectedIndices = null,
        [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        MultiSelectElement.New(items, selectedIndices, file, line);
}
