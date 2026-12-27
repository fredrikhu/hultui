using System.Runtime.InteropServices;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// The functions of SkiaSharp's C API that <see cref="NativeTextBlob"/> and <see cref="NativePath"/>
/// call, as plain imports, for a browser build. Skia is linked into the program there, and only
/// functions some assembly imports can be called: there is no library to look the others up in.
/// Everywhere else the two look them up in the library SkiaSharp loaded, and nothing here is used.
/// </summary>
internal static unsafe partial class LinkedSkia
{
    [LibraryImport(NativeTextBlob.Library, EntryPoint = NativeTextBlob.MakeExport)]
    internal static partial nint MakeTextBlob(nint builder);

    [LibraryImport(NativeTextBlob.Library, EntryPoint = NativeTextBlob.DrawExport)]
    internal static partial void DrawTextBlob(nint canvas, nint blob, float x, float y, nint paint);

    [LibraryImport(NativeTextBlob.Library, EntryPoint = NativeTextBlob.UnrefExport)]
    internal static partial void UnrefTextBlob(nint blob);

    [LibraryImport(NativeTextBlob.Library, EntryPoint = NativeTextBlob.BoundsExport)]
    internal static partial void TextBlobBounds(nint blob, SKRect* bounds);

    [LibraryImport(NativeTextBlob.Library, EntryPoint = NativePath.DetachExport)]
    internal static partial nint DetachPath(nint builder);

    [LibraryImport(NativeTextBlob.Library, EntryPoint = NativePath.DrawExport)]
    internal static partial void DrawPath(nint canvas, nint path, nint paint);

    [LibraryImport(NativeTextBlob.Library, EntryPoint = NativePath.ClipExport)]
    internal static partial void ClipPath(nint canvas, nint path, int operation, [MarshalAs(UnmanagedType.I1)] bool antialias);

    [LibraryImport(NativeTextBlob.Library, EntryPoint = NativePath.DeleteExport)]
    internal static partial void DeletePath(nint path);
}
