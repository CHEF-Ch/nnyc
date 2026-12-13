package com.limelight.devicetools;

import android.app.Activity;
import android.app.AlertDialog;
import android.text.InputType;
import android.view.Gravity;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import com.limelight.R;

import org.json.JSONArray;

import java.util.LinkedHashSet;

/**
 * Shared-folder dialog: an editable path plus the shortcuts the PC offered. The dialog owns only
 * presentation; the caller sends the confirmed path to the host.
 */
final class ShareFolderChooser {
    interface Listener {
        void chosen(String path);
    }

    private ShareFolderChooser() {}

    static void show(Activity activity, float density, String current, String folder, String loadedRoot,
                     JSONArray shortcuts, Listener listener) {
        int dp20 = Math.round(20 * density);
        var choices = new LinkedHashSet<String>();
        if (!current.isEmpty()) {
            choices.add(current);
            if (!folder.isEmpty() && current.equals(loadedRoot)) {
                // Offer the folder being browsed, spelled the way the host spells its root.
                choices.add(current.replaceAll("[\\\\/]+$", "") + "\\" + folder.replace('/', '\\'));
            }
        }
        for (int i = 0; shortcuts != null && i < shortcuts.length(); i++) {
            String shortcut = shortcuts.optString(i);
            if (!shortcut.isEmpty()) choices.add(shortcut);
        }

        var panel = new LinearLayout(activity);
        panel.setOrientation(LinearLayout.VERTICAL);
        panel.setPadding(dp20, Math.round(8 * density), dp20, Math.round(4 * density));
        var path = new EditText(activity);
        path.setId(android.R.id.edit);
        path.setSingleLine(true);
        path.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        path.setHint(R.string.nnyc_share_path_hint);
        path.setText(current);
        path.setSelectAllOnFocus(true);
        panel.addView(path);
        var warning = new TextView(activity);
        warning.setText(R.string.nnyc_share_folder_warning);
        panel.addView(warning);
        for (String choice : choices) {
            var shortcut = new Button(activity, null, android.R.attr.borderlessButtonStyle);
            shortcut.setAllCaps(false);
            shortcut.setGravity(Gravity.CENTER_VERTICAL | Gravity.START);
            shortcut.setText(choice);
            shortcut.setOnClickListener(view -> {
                path.setText(choice);
                path.setSelection(choice.length());
            });
            panel.addView(shortcut);
        }
        var scroll = new ScrollView(activity);
        scroll.addView(panel);
        AlertDialog dialog = new AlertDialog.Builder(activity)
                .setTitle(R.string.nnyc_share_folder_title)
                .setView(scroll)
                .setNegativeButton(android.R.string.cancel, null)
                .setPositiveButton(R.string.nnyc_share_folder_confirm, null)
                .show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(view -> {
            String target = path.getText().toString().trim();
            if (target.isEmpty()) {
                path.setError(activity.getString(R.string.nnyc_share_path_hint));
                return;
            }
            dialog.dismiss();
            listener.chosen(target);
        });
    }
}
