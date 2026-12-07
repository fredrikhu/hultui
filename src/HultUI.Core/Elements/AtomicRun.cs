using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A stretch of a text field's value, [<see cref="Start"/>, Start + <see cref="Length"/>), drawn as
/// <see cref="Shown"/> in <see cref="Color"/> (transparent: the field's text colour) with
/// <see cref="Decoration"/>: an escape such as <c>\xE9</c> for a byte the value holds as a lone
/// surrogate, a chip for a token. The caret, the selection and deletion treat it as one character,
/// and Copy and Cut carry the shown text (<see cref="TextInputElement.AtomicRuns"/>).
/// </summary>
public readonly record struct AtomicRun(int Start, int Length, string Shown,
    Color Color = default, TextDecoration Decoration = TextDecoration.None)
{
    public int End => Start + Length;
}
