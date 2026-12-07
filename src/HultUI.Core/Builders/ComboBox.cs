using HultUI.Core.Elements;

namespace HultUI.Core.Builders;

public static class ComboBox
{
    public static ComboBoxElement New(string text = "", [OriginFile] string? file = null, [OriginLine] int line = 0) => ComboBoxElement.New(text, file, line);
}
