package org.libsdl.app;

import android.content.Context;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.widget.EditText;

/**
 * SDL's keyboard view as HultUIActivity makes it (docs/design/AUTOFILL.md §6 and §8). In SDL's
 * package, for SDL's package-private constructor and input connection.
 *
 * SDL's input connection keeps the keyboard's text in an EditText of its own, never shown. An
 * EditText tells Android's autofill each change of its text, under an id of the activity's, and
 * Android filters a list of logins under a field by any field's value. So each key typed into a
 * password field hid the list at once, whatever HultUI told it, and the keys still on their way
 * to the list were lost; and the password reached the autofill session as the value of a field
 * no service is shown. Each new connection's EditText is replaced, before anything is typed into
 * it, by one with no autofill type, which tells autofill nothing. (Disabled, an EditText still
 * had the text type on Android 15.)
 */
public class HultUIKeyboardView extends SDLDummyEdit {
    public HultUIKeyboardView(Context context) {
        super(context);
    }

    @Override
    public InputConnection onCreateInputConnection(EditorInfo outAttrs) {
        InputConnection connection = super.onCreateInputConnection(outAttrs);
        if (connection instanceof SDLInputConnection) {
            ((SDLInputConnection) connection).mEditText = new TextWithoutAutofill(getContext());
        }
        return connection;
    }

    /** SDL's connection's text, which autofill does not see. */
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
