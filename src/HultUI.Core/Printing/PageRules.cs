namespace HultUI.Core.Printing;

/// <summary>What an app says about an element where content is split over pages. None of it changes anything on screen.</summary>
[Flags]
internal enum PageRules : byte
{
    None = 0,
    StartsPage = 1,
    KeptTogether = 2,
    MayBeSplit = 4,
    KeptWithNext = 8,
    OnEveryPage = 16,
}
