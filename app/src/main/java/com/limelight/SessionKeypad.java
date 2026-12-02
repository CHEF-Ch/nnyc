package com.limelight;

import android.view.KeyEvent;
import android.view.LayoutInflater;
import android.widget.Button;
import android.widget.LinearLayout;

import java.util.function.IntConsumer;

final class SessionKeypad {
    private SessionKeypad() { }

    // Only create the extended keyboard when this page is opened.
    static void populate(LinearLayout container, IntConsumer sendKey) {
        if (container.getChildCount() != 0) {
            return;
        }
        addRow(container, sendKey,
                new String[] { "←", "↑", "↓", "→" },
                new int[] { KeyEvent.KEYCODE_DPAD_LEFT, KeyEvent.KEYCODE_DPAD_UP,
                        KeyEvent.KEYCODE_DPAD_DOWN, KeyEvent.KEYCODE_DPAD_RIGHT },
                new int[] { R.string.nnyc_key_left, R.string.nnyc_key_up,
                        R.string.nnyc_key_down, R.string.nnyc_key_right });
        addRow(container, sendKey, new String[] { "Home", "End", "PgUp", "PgDn" },
                new int[] { KeyEvent.KEYCODE_MOVE_HOME, KeyEvent.KEYCODE_MOVE_END,
                        KeyEvent.KEYCODE_PAGE_UP, KeyEvent.KEYCODE_PAGE_DOWN }, null);
        for (int start = 0; start < 12; start += 4) {
            String[] labels = new String[4];
            int[] codes = new int[4];
            for (int i = 0; i < codes.length; i++) {
                labels[i] = "F" + (start + i + 1);
                codes[i] = KeyEvent.KEYCODE_F1 + start + i;
            }
            addRow(container, sendKey, labels, codes, null);
        }
    }

    private static void addRow(LinearLayout container, IntConsumer sendKey,
                               String[] labels, int[] codes, int[] descriptions) {
        LinearLayout row = new LinearLayout(container.getContext());
        row.setBaselineAligned(false);
        int gap = Math.round(4 * container.getResources().getDisplayMetrics().density);
        LinearLayout.LayoutParams rowParams = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        rowParams.topMargin = gap;
        container.addView(row, rowParams);
        LayoutInflater inflater = LayoutInflater.from(row.getContext());
        for (int i = 0; i < codes.length; i++) {
            int code = codes[i];
            Button button = (Button) inflater.inflate(R.layout.nnyc_remote_key, row, false);
            button.setText(labels[i]);
            if (descriptions != null) {
                button.setContentDescription(row.getResources().getString(descriptions[i]));
            }
            button.setOnClickListener(v -> sendKey.accept(code));
            LinearLayout.LayoutParams params = (LinearLayout.LayoutParams) button.getLayoutParams();
            if (i != 0) {
                params.setMarginStart(gap);
            }
            row.addView(button, params);
        }
    }
}
