package com.limelight.ui;

import android.text.Editable;
import android.view.KeyEvent;
import android.view.View;
import android.view.inputmethod.BaseInputConnection;

final class StreamTextInputConnection extends BaseInputConnection {
    interface Sink {
        void text(String text);
        void key(int keyCode);
    }

    private final Sink sink;

    StreamTextInputConnection(View target, Sink sink) {
        super(target, true);
        this.sink = sink;
    }

    @Override
    public boolean commitText(CharSequence text, int newCursorPosition) {
        getEditable().clear();
        if (text != null && text.length() != 0) sink.text(text.toString());
        return true;
    }

    @Override
    public boolean finishComposingText() {
        Editable editable = getEditable();
        // Some IMEs finish words without a separate commitText call.
        if (editable.length() != 0) return commitText(editable.toString(), 1);
        return super.finishComposingText();
    }

    @Override
    public boolean deleteSurroundingText(int beforeLength, int afterLength) {
        if (getEditable().length() != 0) return super.deleteSurroundingText(beforeLength, afterLength);
        for (int i = 0; i < Math.min(beforeLength, 32); i++) sink.key(KeyEvent.KEYCODE_DEL);
        for (int i = 0; i < Math.min(afterLength, 32); i++) sink.key(KeyEvent.KEYCODE_FORWARD_DEL);
        return true;
    }

    @Override
    @androidx.annotation.RequiresApi(24)
    public boolean deleteSurroundingTextInCodePoints(int beforeLength, int afterLength) {
        if (getEditable().length() != 0) return super.deleteSurroundingTextInCodePoints(beforeLength, afterLength);
        return deleteSurroundingText(beforeLength, afterLength);
    }

    @Override
    public boolean performEditorAction(int actionCode) {
        sink.key(KeyEvent.KEYCODE_ENTER);
        return true;
    }

    @Override
    @androidx.annotation.RequiresApi(24)
    public void closeConnection() {
        // Dropping an unfinished composition on dismiss prevents unexpected remote text.
        getEditable().clear();
        super.closeConnection();
    }
}
