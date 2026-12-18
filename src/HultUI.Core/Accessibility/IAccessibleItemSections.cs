namespace HultUI.Core.Accessibility;

/// <summary>
/// A container whose items are in sections, each after a header of its own: a virtual list's sticky rows
/// (<see cref="Elements.VirtualListElement{T}.StickyRowFor"/>), a section's header among its rows. A reader
/// counts a row of a list whose rows are read as they are (composite rows) among its section's items, as a
/// native list with groups counts its items within their group, and a header in no set: Junction's Changes
/// rows were counted among all the list's items, its headers too ("f01.txt … 3 of 66" with 64 changed
/// files, under the Staged and Changes headers).
/// <para>Internal: <see cref="IAccessibleItemSource"/> is public, and this adds no API.</para>
/// </summary>
internal interface IAccessibleItemSections
{
    /// <summary>
    /// Where item <paramref name="index"/> is among its section's items, from 1, and how many the section has:
    /// the items between the header before it (or the list's start) and the next header (or the list's end),
    /// the headers not counted. (0, 0) for a header, which is in no set, and for an index past the items.
    /// The UI thread: a list's tree is built and refreshed there.
    /// </summary>
    (int At, int Of) PlaceOfItem(int index);
}
