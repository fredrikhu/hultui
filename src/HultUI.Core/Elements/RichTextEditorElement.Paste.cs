using HultUI.Core.Localization;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.RichText;

namespace HultUI.Core.Elements;

// Pictures pasted as data. A document holds where a picture is, never its pixels, so the app stores each one
// and answers with its place. Until then the picture is not in the document, which can be saved at any time:
// the editor keeps the place it goes to, follows it through what is typed meanwhile, and draws a line there.
public partial class RichTextEditorElement
{
    /// <summary>
    /// Asked to store a picture pasted as data: a screenshot, a picture copied in a browser. The
    /// <see cref="RichImage"/> it answers with goes in where the picture was pasted; null puts none in.
    /// Unset, picture data is not pasted.
    /// <para>Awaited on the UI thread. While it runs the user goes on editing, and the editor shows a
    /// line where the picture is to be. The token is cancelled when the picture is called off: by an Undo
    /// right after the paste, by another document handed in, and when the editor stops taking edits or
    /// leaves its window for good. An exception other than cancellation puts no picture in and is passed to
    /// <see cref="ImagePasteFailed"/>.</para>
    /// </summary>
    public Func<RichImageData, CancellationToken, Task<RichImage?>>? ImagePasted { get; set; }

    /// <summary>Told the exception <see cref="ImagePasted"/> threw (other than a cancellation).</summary>
    public Action<Exception>? ImagePasteFailed { get; set; }

    /// <summary>
    /// Whether a pasted picture is still being stored (<see cref="ImagePasted"/>), so that the document is
    /// without it: an app that sends or saves the document and closes waits, or says so. When it turns false
    /// the picture has come (<see cref="DocumentChanged"/>) or will not (<see cref="ImagePasteFailed"/> for a
    /// failure, and <see cref="SelectionChanged"/>).
    /// </summary>
    public bool IsAddingImages => _toCome is not null;

    /// <summary>A picture the app is storing, and where it goes.</summary>
    private sealed class ImageToCome(RichPosition at)
    {
        public RichPosition At = at;
        public readonly CancellationTokenSource Cancel = new();   // not disposed: the app may still hold its token
        /// <summary>Set when it has come and waits for one pasted before it at the same place.</summary>
        public RichImage? Image;
        /// <summary>Whether the paste is still the last thing done, and so what Undo takes back.</summary>
        public bool IsLast = true;
    }

    private List<ImageToCome>? _toCome;    // in the order they were pasted; null while there is none
    private RichDocument? _toComeIn;       // the document their places are in

    // PNG first: every platform has it for a picture of any origin, and it loses nothing.
    private static readonly string[] ImageFormats = [ClipboardFormats.Png, ClipboardFormats.Jpeg];

    /// <summary>The format picture data on the clipboard would be pasted in; null where none can be.</summary>
    private string? ImageFormatToPaste =>
        ImagePasted is not null && Clipboard is { } clipboard && _state.Features.Allows(RichTextFeatures.Images)
        && !_state.Document[_state.Selection.Start.Block].IsTableCell
            ? Array.Find(ImageFormats, clipboard.HasFormat) : null;

    private void PasteImage()
    {
        if (ImageFormatToPaste is not { } format || Clipboard!.GetData(format) is not { Length: > 0 } bytes) return;

        var coming = new ImageToCome(default);
        Task<RichImage?> stored;
        try
        {
            stored = ImagePasted!(new RichImageData(bytes, format), coming.Cancel.Token);
        }
        catch (Exception ex)
        {
            if (ex is not OperationCanceledException) ImagePasteFailed?.Invoke(ex);
            return;
        }
        if (stored.IsCompletedSuccessfully)
        {
            if (stored.Result is { } image) _state.InsertImage(image);
            return;
        }

        if (!stored.IsCompleted)
        {
            _state.DeleteSelection();   // what it is pasted over goes at once, as with text
            _state.EndUndoStep();
            coming.At = _state.Selection.Focus;
            (_toCome ??= []).Add(coming);
            _toComeIn = _state.Document;
            _needsScrollToCaret = true;
            FollowCaret();
            ImagesToComeChanged();
            Announce(HultUIStrings.Current.AddingPicture);
            SelectionChanged?.Invoke();   // a toolbar's Undo has something to take back
        }
        Await(coming, stored);
    }

    // Nobody waits for it: what the app's DocumentChanged throws goes to the UI thread, as from a typed edit.
    private async void Await(ImageToCome coming, Task<RichImage?> stored)
    {
        Exception? failure = null;
        try
        {
            // With the token: one that was called off is not waited for by an app that does not watch it.
            coming.Image = await stored.WaitAsync(coming.Cancel.Token);
        }
        catch (OperationCanceledException)
        {
            if (!stored.IsCompleted) ComboBoxElement.ObserveFault(stored);
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        bool none = coming.Image is null && _toCome?.Contains(coming) == true;
        if (none) Forget(coming);
        PutInImages();
        if (failure is not null) ImagePasteFailed?.Invoke(failure);
        if (none) SelectionChanged?.Invoke();   // a toolbar's Undo has it no longer, and no edit says so
    }

    // Those that have come, each once none pasted before it at its place is still to come: two pasted one
    // after the other stand in that order, whichever is stored first.
    private void PutInImages()
    {
        while (_toCome?.Find(c => c.Image is not null && !_toCome.TakeWhile(o => o != c).Any(o => o.At == c.At)) is { } next)
        {
            var behind = _toCome.SkipWhile(c => c != next).Skip(1).Where(c => c.At == next.At).ToArray();
            // The user may have scrolled on to read: then the picture does not bring the view back.
            bool follow = CaretIsInView();
            Forget(next);
            _pageStays = !follow;
            try
            {
                if (!_state.InsertImage(next.Image!, next.At, out var after)) continue;
                foreach (var c in behind) c.At = after;
            }
            finally { _pageStays = false; }
            if (!follow) _needsScrollToCaret = false;
        }
    }

    // As it was last drawn, in the editor's own view and in the scroll views round it.
    private bool CaretIsInView()
    {
        if (!EnsureFreshLayout()) return true;
        var caret = CaretRect(_state.Selection.Focus, _upstream);
        if (caret.Bottom <= _scrollY || caret.Y >= _scrollY + Layout.AbsoluteContentBox.Height) return false;
        float top = WindowContentBox.Y + caret.Y - _scrollY;
        for (var e = Parent; e is not null; e = e.Parent)
            if (e is ScrollViewElement { WindowContentBox: var view } && (top + caret.Height <= view.Y || top >= view.Bottom))
                return false;
        return true;
    }

    /// <summary>The picture Undo would call off: the last one pasted, when nothing was edited since.</summary>
    private ImageToCome? LastImageToUndo => _toCome?.FindLast(c => c.IsLast);

    private bool CallOffLastImage()
    {
        if (LastImageToUndo is not { } last) return false;
        CallOff(last);
        PutInImages();   // one that waited for it
        SelectionChanged?.Invoke();
        return true;
    }

    private void CallOffImages()
    {
        while (_toCome is [var first, ..]) CallOff(first);
    }

    private void CallOff(ImageToCome coming)
    {
        Forget(coming);
        coming.Cancel.Cancel();
    }

    private void Forget(ImageToCome coming)
    {
        if (_toCome?.Remove(coming) != true) return;
        if (_toCome.Count == 0) (_toCome, _toComeIn) = (null, null);
        ImagesToComeChanged();
    }

    // After an edit: the places are followed into the new document. A document loaded in the place of the old
    // one, which has no edits to undo or redo, is another text, and nothing was pasted into it.
    private void MoveImagesToCome()
    {
        if (_toCome is null) return;
        if (_loading || (!_state.CanUndo && !_state.CanRedo))
        {
            CallOffImages();
            return;
        }
        foreach (var c in _toCome)
        {
            c.At = RichPositions.Follow(c.At, _toComeIn!, _state.Document, _state.Selection.Focus);
            c.IsLast = false;
        }
        _toComeIn = _state.Document;
    }

    // ── Their lines ──

    private void ImagesToComeChanged()
    {
        _laidOutDocument = null;   // placed again; every block keeps its layout
        if (_autoHeight is not null) MarkLayoutDirty();
        MarkPaintDirty();
    }

    // The block one is drawn above, where the picture will stand: the count of blocks for the document's end.
    // At a text's start it goes before the text; anywhere else, and in what it cannot split, after it.
    private int BlockBelow(ImageToCome coming) =>
        coming.At.Offset == 0 && _state.Document[coming.At.Block] is { IsVoid: false, IsTableCell: false } ? coming.At.Block
        : (_state.Document.TableAt(coming.At.Block)?.End ?? coming.At.Block + 1);

    private float ImageToComeHeight => PlaceholderHeight(ResolvedInherited);

    /// <summary>The height the lines above block <paramref name="index"/> take, or all of them for -1.</summary>
    private float SpaceForImagesToCome(int index = -1)
    {
        if (_toCome is null) return 0;
        int lines = 0;
        foreach (var c in _toCome)
            if (index < 0 || BlockBelow(c) == index) lines++;
        return lines * (ImageToComeHeight + _rt.BlockSpacing);
    }

    private void DrawImagesToCome(IRenderContext ctx, float ox, float oy, float width, float top, float bottom)
    {
        if (_toCome is null) return;
        float height = ImageToComeHeight, step = height + _rt.BlockSpacing;
        for (int i = 0; i < _toCome.Count; i++)
        {
            int below = BlockBelow(_toCome[i]), before = 0;
            for (int k = 0; k < i; k++)
                if (BlockBelow(_toCome[k]) == below) before++;
            // From the end of the block above them, a block's space from it.
            float y = below == 0 ? 0
                : _rt.BlockSpacing + (below < _blocks.Count ? _blocks[below].Top - _blocks[below].SpaceAbove
                    : _documentHeight - SpaceForImagesToCome(below));
            y += before * step;
            if (y > bottom || y + height < top) continue;
            float indent = _state.Document[_toCome[i].At.Block].Indent * _rt.IndentWidth;
            DrawPictureLine(ctx, new Rect(ox + indent, oy + y, Math.Max(1f, width - indent), height),
                HultUIStrings.Current.AddingPicture, ResolvedInherited);
        }
    }
}
