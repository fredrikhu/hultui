package org.libsdl.app;

import android.content.Context;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.view.KeyEvent;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.view.inputmethod.InputMethodManager;
import android.widget.EditText;

/**
 * SDL's keyboard view as HultUIActivity makes it (docs/design/SOFT-KEYBOARD.md §11,
 * docs/design/AUTOFILL.md §6 and §8). In SDL's package, for SDL's package-private constructor
 * and input connection.
 *
 * The keyboard's copy of the field. SDL's input connection keeps the keyboard's text in an EditText of
 * its own, never shown, which started empty and held only what the keyboard typed: the keyboard never
 * knew a field's text, so a held Backspace deleted letter by letter, and words were suggested as if
 * each field were empty. HultUI tells this view the field's text and selection ({@link #sync}), and
 * each new connection ({@link HultUIInputConnection}) starts from them; the connection sends the
 * keyboard's changes back as edits ({@link EditListener}).
 *
 * Autofill. An EditText tells Android's autofill each change of its text, under an id of the
 * activity's, and Android filters a list of logins under a field by any field's value. So each key
 * typed into a password field hid the list at once, whatever HultUI told it, and the keys still on
 * their way to the list were lost; and the password reached the autofill session as the value of a
 * field no service is shown. Each connection's EditText has no autofill type, which tells autofill
 * nothing. (Disabled, an EditText still had the text type on Android 15.)
 */
public class HultUIKeyboardView extends SDLDummyEdit {
    /** Where the keyboard's edits go. Called on Android's UI thread, in the order made. */
    public interface EditListener {
        /**
         * The keyboard replaced [{@code start}, {@code end}) of the text it was told, {@code baseLength}
         * long with Java's hash {@code baseHash}, by {@code text}, and left the selection from
         * {@code selectionStart} (the anchor) to {@code selectionEnd} (the caret). UTF-16 offsets.
         * {@code seq} counts the edits, from 1.
         */
        void onEdit(int seq, int baseLength, int baseHash, int start, int end, String text,
                    int selectionStart, int selectionEnd);
    }

    private final Handler mHandler = new Handler(Looper.getMainLooper());
    private final Runnable mApplySync = new Runnable() {
        @Override
        public void run() {
            applySync();
        }
    };
    private EditListener mListener;
    private HultUIInputConnection mConnection;
    // The field as HultUI last told it, with the keyboard's edits since: what a new connection
    // starts from. Null for a field not handed over. UI thread.
    private String mText;
    private int mStart;
    private int mEnd;
    // The edits sent. UI thread.
    private int mSentSeq;
    // HultUI's latest word, not yet taken. Written on HultUI's thread.
    private final Object mLock = new Object();
    private boolean mPending;
    private String mPendingText;
    private int mPendingStart;
    private int mPendingEnd;
    private int mPendingSeen;

    public HultUIKeyboardView(Context context) {
        super(context);
    }

    public void setEditListener(EditListener listener) {
        mListener = listener;
    }

    /**
     * The field's text and selection, from the anchor {@code start} to the caret {@code end}; null text
     * for a field the keyboard is not to know (a password, the rich text editor). {@code seenSeq} is the
     * last edit HultUI had when it said so: a word older than an edit still on its way is let go, as that
     * edit, once applied, makes the field what the copy holds, or HultUI tells again. Any thread.
     */
    public void sync(String text, int start, int end, int seenSeq) {
        synchronized (mLock) {
            mPending = true;
            mPendingText = text;
            mPendingStart = start;
            mPendingEnd = end;
            mPendingSeen = seenSeq;
        }
        mHandler.post(mApplySync);
    }

    /** Takes HultUI's latest word, when there is one and it saw every edit sent. */
    private boolean takeSync() {
        synchronized (mLock) {
            if (!mPending) return false;
            mPending = false;
            if (mPendingSeen != mSentSeq) return false;
            mText = mPendingText;
            int length = mText == null ? 0 : mText.length();
            mStart = Math.max(0, Math.min(mPendingStart, length));
            mEnd = Math.max(0, Math.min(mPendingEnd, length));
            return true;
        }
    }

    /**
     * Brings the keyboard to HultUI's word: the same text with another selection moves the copy's,
     * as an EditText tells the keyboard of a caret placed by a tap; other text, or a field handed
     * over where the connection's was not or the other way round, makes a new connection, as an
     * EditText's setText does.
     */
    private void applySync() {
        if (!takeSync()) return;
        HultUIInputConnection connection = mConnection;
        if (connection == null || connection.holds(mText, mStart, mEnd)) return;
        if (connection.holdsText(mText)) {
            connection.moveSelection(mStart, mEnd);
            return;
        }
        InputMethodManager imm = inputMethods();
        if (imm != null) imm.restartInput(this);
    }

    @Override
    public InputConnection onCreateInputConnection(EditorInfo outAttrs) {
        // SDL's input type and options; its connection is replaced.
        super.onCreateInputConnection(outAttrs);
        takeSync();
        HultUIInputConnection connection =
                new HultUIInputConnection(this, new TextWithoutAutofill(getContext()), mText, mStart, mEnd);
        ic = connection;
        mConnection = connection;
        if (mText != null) {
            outAttrs.initialSelStart = mStart;
            outAttrs.initialSelEnd = mEnd;
            outAttrs.initialCapsMode = connection.getCursorCapsMode(outAttrs.inputType);
            if (Build.VERSION.SDK_INT >= 30) outAttrs.setInitialSurroundingText(mText);
        }
        return connection;
    }

    /**
     * A key HultUI's field deletes with, from a keyboard that sends keys (a hardware one, or one that
     * does not trust the copy): SDL sends HultUI the key, and the copy deletes as the field does, so
     * the copy stays the field's without a new connection each key.
     */
    @Override
    public boolean onKey(View v, int keyCode, KeyEvent event) {
        boolean handled = super.onKey(v, keyCode, event);
        HultUIInputConnection connection = mConnection;
        if (connection != null && connection.isSynced() && event.getAction() == KeyEvent.ACTION_DOWN
                && event.hasNoModifiers()
                && (keyCode == KeyEvent.KEYCODE_DEL || keyCode == KeyEvent.KEYCODE_FORWARD_DEL))
            connection.followKeyDelete(keyCode == KeyEvent.KEYCODE_FORWARD_DEL);
        return handled;
    }

    /** Whether {@code connection} is the one the keyboard has now: an older one's edits are not sent. */
    boolean isLive(HultUIInputConnection connection) {
        return connection == mConnection;
    }

    /** Sends HultUI the keyboard's edit of {@code base}. UI thread. */
    void sendEdit(String base, int start, int end, String text, int selectionStart, int selectionEnd) {
        EditListener listener = mListener;
        noteText(base.substring(0, start) + text + base.substring(end), selectionStart, selectionEnd);
        if (listener == null) return;
        mSentSeq++;
        listener.onEdit(mSentSeq, base.length(), base.hashCode(), start, end, text, selectionStart, selectionEnd);
    }

    /** What the field holds once HultUI has what was sent, for the next connection. UI thread. */
    void noteText(String text, int start, int end) {
        mText = text;
        mStart = start;
        mEnd = end;
    }

    /** Tells the keyboard the copy's selection and composing span (-1 for none). UI thread. */
    void tellSelection(int start, int end, int composeStart, int composeEnd) {
        InputMethodManager imm = inputMethods();
        if (imm != null) imm.updateSelection(this, start, end, composeStart, composeEnd);
    }

    /** Tells a keyboard that asked to follow the text (HultUIInputConnection.getExtractedText) the text now. */
    void tellExtractedText(int token, android.view.inputmethod.ExtractedText text) {
        InputMethodManager imm = inputMethods();
        if (imm != null) imm.updateExtractedText(this, token, text);
    }

    /** Whether the field takes one line: SDL's input type has no multi-line flag. */
    boolean isSingleLine() {
        return (input_type & android.text.InputType.TYPE_TEXT_FLAG_MULTI_LINE) == 0;
    }

    private InputMethodManager inputMethods() {
        return (InputMethodManager) getContext().getSystemService(Context.INPUT_METHOD_SERVICE);
    }

    /** The connection's text, which autofill does not see. */
    private static final class TextWithoutAutofill extends EditText {
        TextWithoutAutofill(Context context) {
            super(context);
        }

        @Override
        public int getAutofillType() {
            return AUTOFILL_TYPE_NONE;
        }
    }
}
