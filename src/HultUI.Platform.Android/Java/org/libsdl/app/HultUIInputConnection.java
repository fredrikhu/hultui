package org.libsdl.app;

import android.text.Editable;
import android.text.Selection;
import android.view.inputmethod.BaseInputConnection;
import android.view.inputmethod.ExtractedText;
import android.view.inputmethod.ExtractedTextRequest;
import android.view.inputmethod.InputConnection;
import android.widget.EditText;

/**
 * SDL's input connection as HultUIKeyboardView makes it (docs/design/SOFT-KEYBOARD.md §11). In SDL's
 * package, for SDL's package-private constructor and its copy of the text.
 *
 * The keyboard reads the words before the caret, the caret and the start of a sentence from the
 * connection's copy of the field, and edits the copy. SDL's copy started empty and held only what the
 * keyboard typed, and SDL sent each change to the app as backspaces and text at the app's caret,
 * reckoned from the copy's start: right only while the copy's caret sat at its end. A connection for a
 * field HultUI hands over ({@code text} not null) starts from the field's text and selection instead,
 * and sends each change as the edit it is, a range replaced and the selection after it
 * (HultUIKeyboardView.sendEdit), which HultUI applies to the field as it stands only. A word deleted
 * by a held Backspace edits the copy too, where SDL's sent backspaces and left the copy behind. After
 * each change the keyboard is told the selection and the composing span, as an EditText tells it.
 *
 * A connection for anything else (a password, the rich text editor, a terminal) is SDL's own.
 */
final class HultUIInputConnection extends SDLInputConnection {
    private final HultUIKeyboardView mView;
    private final boolean mSynced;
    // What HultUI holds, once the edits sent are applied.
    private String mAppText;
    private int mAppStart;
    private int mAppEnd;
    // What the keyboard was last told of the selection and the composing span.
    private int mToldStart;
    private int mToldEnd;
    private int mToldComposeStart = -1;
    private int mToldComposeEnd = -1;
    // beginBatchEdit's depth: the change is sent once, at the end of the outermost.
    private int mBatch;
    // The request of a keyboard that asked to follow the text (GET_EXTRACTED_TEXT_MONITOR), -1 for none,
    // and the text and selection it was last given.
    private int mExtractToken = -1;
    private String mExtractedText;
    private int mExtractedStart;
    private int mExtractedEnd;

    HultUIInputConnection(HultUIKeyboardView view, EditText copy, String text, int start, int end) {
        super(view, true);
        mView = view;
        // The copy autofill does not see (docs/design/AUTOFILL.md §8).
        mEditText = copy;
        mSynced = text != null;
        if (mSynced) {
            copy.setText(text);
            Selection.setSelection(copy.getEditableText(), start, end);
            mCommittedText = text;
            mAppText = text;
            mAppStart = mToldStart = start;
            mAppEnd = mToldEnd = end;
        }
    }

    /** Whether this connection's field was handed over. */
    boolean isSynced() {
        return mSynced;
    }

    /** Whether the copy holds {@code text} and the selection; for {@code text} null, whether it is SDL's own. */
    boolean holds(String text, int start, int end) {
        if (!mSynced) return text == null;
        Editable content = getEditable();
        return text != null && content != null && text.contentEquals(content)
                && Selection.getSelectionStart(content) == start && Selection.getSelectionEnd(content) == end;
    }

    /** Whether the copy holds {@code text}, whatever the selection. */
    boolean holdsText(String text) {
        Editable content = getEditable();
        return mSynced && text != null && content != null && text.contentEquals(content);
    }

    /** HultUI moved the selection (a tap, its arrow keys): the copy's follows, any composition ends, and
     * the keyboard is told, as an EditText tells it of a caret placed by a tap. */
    void moveSelection(int start, int end) {
        Editable content = getEditable();
        if (content == null) return;
        BaseInputConnection.removeComposingSpans(content);
        Selection.setSelection(content, start, end);
        mAppStart = start;
        mAppEnd = end;
        tellKeyboard(content);
    }

    /** A delete key SDL sent HultUI's field, which deletes the selection, or the character before the
     * caret ({@code forward}: after it): the copy deletes the same, and HultUI is sent nothing. */
    void followKeyDelete(boolean forward) {
        Editable content = getEditable();
        if (content == null) return;
        int a = Selection.getSelectionStart(content);
        int b = Selection.getSelectionEnd(content);
        if (a > b) {
            int t = a;
            a = b;
            b = t;
        }
        if (a < 0) return;
        if (a == b) {
            if (forward) {
                if (b >= content.length()) return;
                b += Character.charCount(Character.codePointAt(content, b));
            } else {
                if (a == 0) return;
                a -= Character.charCount(Character.codePointBefore(content, a));
            }
        }
        BaseInputConnection.removeComposingSpans(content);
        content.delete(a, b);
        String text = content.toString();
        mAppText = text;
        mAppStart = a;
        mAppEnd = a;
        mCommittedText = text;
        mView.noteText(text, a, a);
        tellKeyboard(content);
    }

    // ──── The keyboard's edits ────

    @Override
    protected void updateText() {
        if (!mSynced) {
            super.updateText();
            return;
        }
        if (mBatch == 0) report();
    }

    @Override
    public boolean beginBatchEdit() {
        if (!mSynced) return super.beginBatchEdit();
        mBatch++;
        return true;
    }

    @Override
    public boolean endBatchEdit() {
        if (!mSynced) return super.endBatchEdit();
        if (mBatch > 0 && --mBatch == 0) report();
        return mBatch > 0;
    }

    /** The keyboard's word delete, made in the copy as an EditText makes it: SDL's sent that many
     * backspaces and left its copy as it was. Kept off the middle of a surrogate pair. */
    @Override
    public boolean deleteSurroundingText(int beforeLength, int afterLength) {
        if (!mSynced) return super.deleteSurroundingText(beforeLength, afterLength);
        Editable content = getEditable();
        if (content == null) return false;
        beginBatchEdit();
        int a = Selection.getSelectionStart(content);
        int b = Selection.getSelectionEnd(content);
        if (a > b) {
            int t = a;
            a = b;
            b = t;
        }
        // Around the composition, as BaseInputConnection does.
        int ca = getComposingSpanStart(content);
        int cb = getComposingSpanEnd(content);
        if (cb < ca) {
            int t = ca;
            ca = cb;
            cb = t;
        }
        if (ca != -1 && cb != -1) {
            a = Math.min(a, ca);
            b = Math.max(b, cb);
        }
        if (a >= 0 && b >= 0) {
            if (afterLength > 0) {
                int end = (int) Math.min((long) b + afterLength, content.length());
                if (end > 0 && end < content.length()
                        && Character.isHighSurrogate(content.charAt(end - 1)) && Character.isLowSurrogate(content.charAt(end)))
                    end++;
                if (end > b) content.delete(b, end);
            }
            if (beforeLength > 0) {
                int start = Math.max(0, a - beforeLength);
                if (start > 0 && Character.isHighSurrogate(content.charAt(start - 1)) && Character.isLowSurrogate(content.charAt(start)))
                    start--;
                if (start < a) content.delete(start, a);
            }
        }
        endBatchEdit();
        return true;
    }

    /**
     * The field's text, as an EditText gives it: BaseInputConnection gives none, and a keyboard that reads
     * the field this way (Gboard does, as a swipe from Backspace starts) then knows nothing of it. A keyboard
     * that asks to follow it is told it again after each change (tellKeyboard), as TextView tells it.
     * docs/design/SOFT-KEYBOARD.md §12.
     */
    @Override
    public ExtractedText getExtractedText(ExtractedTextRequest request, int flags) {
        if (!mSynced) return super.getExtractedText(request, flags);
        Editable content = getEditable();
        if (content == null || request == null) return null;
        ExtractedText text = extract(content);
        if ((flags & InputConnection.GET_EXTRACTED_TEXT_MONITOR) != 0) {
            mExtractToken = request.token;
            mExtractedText = text.text.toString();
            mExtractedStart = text.selectionStart;
            mExtractedEnd = text.selectionEnd;
        }
        return text;
    }

    private ExtractedText extract(Editable content) {
        ExtractedText text = new ExtractedText();
        text.text = content.toString();
        text.startOffset = 0;
        text.partialStartOffset = -1;
        text.partialEndOffset = -1;
        text.selectionStart = Selection.getSelectionStart(content);
        text.selectionEnd = Selection.getSelectionEnd(content);
        text.flags = mView.isSingleLine() ? ExtractedText.FLAG_SINGLE_LINE : 0;
        return text;
    }

    // BaseInputConnection's own edits, which SDL's connection never told the app of: the keyboard's
    // caret keys (setSelection), the word it picks up to compose again, a deletion counted in code points.

    @Override
    public boolean setSelection(int start, int end) {
        boolean done = super.setSelection(start, end);
        if (mSynced) updateText();
        return done;
    }

    @Override
    public boolean setComposingRegion(int start, int end) {
        boolean done = super.setComposingRegion(start, end);
        if (mSynced) updateText();
        return done;
    }

    @Override
    public boolean finishComposingText() {
        boolean done = super.finishComposingText();
        if (mSynced) updateText();
        return done;
    }

    @Override
    public boolean deleteSurroundingTextInCodePoints(int beforeLength, int afterLength) {
        boolean done = super.deleteSurroundingTextInCodePoints(beforeLength, afterLength);
        if (mSynced) updateText();
        return done;
    }

    /**
     * Sends HultUI what the copy changed since the last report, as one edit, and tells the keyboard the
     * selection and composing span. The typed characters reach the app as SDL's updateText sends them,
     * as keys (each ASCII character's, unless a key event is being dispatched, whose key went already),
     * and a new line SDL's soft return takes is not sent; the text itself goes in the edit.
     */
    private void report() {
        if (!mView.isLive(this)) return;
        Editable content = getEditable();
        if (content == null) return;
        String text = content.toString();
        int start = Selection.getSelectionStart(content);
        int end = Selection.getSelectionEnd(content);
        if (!text.equals(mAppText) || start != mAppStart || end != mAppEnd) {
            // The range that changed: what the old and the new text do not share at either end.
            int max = Math.min(text.length(), mAppText.length());
            int p = 0;
            while (p < max && text.charAt(p) == mAppText.charAt(p)) p++;
            if (p > 0 && Character.isHighSurrogate(text.charAt(p - 1))) p--;
            int q = 0;
            while (q < max - p && text.charAt(text.length() - 1 - q) == mAppText.charAt(mAppText.length() - 1 - q)) q++;
            if (q > 0 && Character.isLowSurrogate(text.charAt(text.length() - q))) q--;
            String inserted = text.substring(p, text.length() - q);
            if (!SDLActivity.dispatchingKeyEvent()) {
                for (int i = 0; i < inserted.length(); ) {
                    int c = inserted.codePointAt(i);
                    if (c == '\n' && SDLActivity.onNativeSoftReturnKey()) return;
                    if (c > 0 && c < 128) nativeGenerateScancodeForUnichar((char) c);
                    i += Character.charCount(c);
                }
            }
            mView.sendEdit(mAppText, p, mAppText.length() - q, inserted, start, end);
            mAppText = text;
            mAppStart = start;
            mAppEnd = end;
            mCommittedText = text;
        }
        tellKeyboard(content);
    }

    private void tellKeyboard(Editable content) {
        int start = Selection.getSelectionStart(content);
        int end = Selection.getSelectionEnd(content);
        if (mExtractToken >= 0 && (start != mExtractedStart || end != mExtractedEnd || !mExtractedText.contentEquals(content))) {
            ExtractedText text = extract(content);
            mExtractedText = text.text.toString();
            mExtractedStart = start;
            mExtractedEnd = end;
            mView.tellExtractedText(mExtractToken, text);
        }
        int composeStart = getComposingSpanStart(content);
        int composeEnd = getComposingSpanEnd(content);
        if (start == mToldStart && end == mToldEnd && composeStart == mToldComposeStart && composeEnd == mToldComposeEnd)
            return;
        mToldStart = start;
        mToldEnd = end;
        mToldComposeStart = composeStart;
        mToldComposeEnd = composeEnd;
        mView.tellSelection(start, end, composeStart, composeEnd);
    }
}
