package com.limelight.preferences;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.content.SharedPreferences;

import com.limelight.R;

public enum HostStreamPreset {
    GLOBAL(R.string.nnyc_quality_global, 0, 0, 0),
    OFFICE(R.string.nnyc_quality_office, 2560, 1440, 40000),
    GAME(R.string.nnyc_quality_game, 1920, 1080, 15000);

    private final int label, width, height, bitrate;

    HostStreamPreset(int label, int width, int height, int bitrate) {
        this.label = label;
        this.width = width;
        this.height = height;
        this.bitrate = bitrate;
    }

    private static SharedPreferences storage(Context context) {
        return context.getSharedPreferences("nnyc-host-quality", Context.MODE_PRIVATE);
    }

    private static HostStreamPreset read(Context context, String uuid) {
        if (uuid != null) {
            String name = storage(context).getString(uuid, "");
            for (HostStreamPreset preset : values()) {
                if (preset.name().equals(name)) {
                    return preset;
                }
            }
        }
        return GLOBAL;
    }

    public static void apply(Context context, String uuid, PreferenceConfiguration config) {
        HostStreamPreset preset = read(context, uuid);
        if (preset != GLOBAL) {
            config.width = preset.width;
            config.height = preset.height;
            config.fps = 60;
            config.bitrate = preset.bitrate;
        }
    }

    public static void showPicker(Activity activity, String uuid, boolean streaming) {
        if (uuid == null) {
            return;
        }

        HostStreamPreset[] presets = values();
        CharSequence[] labels = new CharSequence[presets.length];
        for (int i = 0; i < presets.length; i++) {
            labels[i] = activity.getText(presets[i].label);
        }
        new AlertDialog.Builder(activity)
                .setTitle(streaming ? R.string.nnyc_quality_next_connection : R.string.nnyc_quality)
                .setSingleChoiceItems(labels, read(activity, uuid).ordinal(), (dialog, item) -> {
                    storage(activity).edit().putString(uuid, presets[item].name()).apply();
                    dialog.dismiss();
                })
                .setNegativeButton(android.R.string.cancel, null)
                .show();
    }
}
