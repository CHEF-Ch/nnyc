package com.limelight.preferences;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.content.SharedPreferences;
import android.media.MediaCodecInfo;
import android.util.DisplayMetrics;
import android.widget.Toast;

import com.limelight.R;
import com.limelight.binding.video.MediaCodecHelper;

public enum HostStreamPreset {
    GLOBAL(R.string.nnyc_quality_global, 0, 0, 0, 0),
    SAVER(R.string.nnyc_quality_saver, 1280, 720, 30, 8000),
    STANDARD(R.string.nnyc_quality_standard, 1920, 1080, 60, 15000),
    CLEAR(R.string.nnyc_quality_clear, 2560, 1440, 60, 40000),
    ULTRA(R.string.nnyc_quality_ultra, 3840, 2160, 60, 80000);

    private static final HostStreamPreset[] PRESETS = values();
    private final int label, width, height, fps, bitrate;

    HostStreamPreset(int label, int width, int height, int fps, int bitrate) {
        this.label = label;
        this.width = width;
        this.height = height;
        this.fps = fps;
        this.bitrate = bitrate;
    }

    private static SharedPreferences storage(Context context) {
        return context.getSharedPreferences("nnyc-host-quality", Context.MODE_PRIVATE);
    }

    private static HostStreamPreset read(Context context, String uuid) {
        if (uuid == null) return GLOBAL;
        String name = storage(context).getString(uuid, "");
        if ("OFFICE".equals(name)) return CLEAR;
        if ("GAME".equals(name)) return STANDARD;
        for (HostStreamPreset preset : PRESETS) {
            if (preset.name().equals(name)) return preset;
        }
        return GLOBAL;
    }

    public static String selectedName(Context context, String uuid) {
        return context.getString(read(context, uuid).label);
    }

    public static void forget(Context context, String uuid) {
        storage(context).edit().remove(uuid).apply();
    }

    private CharSequence describe(Context context) {
        return this == GLOBAL ? context.getText(label)
                : context.getString(R.string.nnyc_quality_description, context.getText(label), height, fps, bitrate / 1000);
    }

    private static MediaCodecInfo.VideoCapabilities capabilities(String mimeType) {
        try {
            MediaCodecInfo decoder = MediaCodecHelper.findProbableSafeDecoder(mimeType, -1);
            return decoder == null ? null : decoder.getCapabilitiesForType(mimeType).getVideoCapabilities();
        } catch (RuntimeException e) {
            // Some devices ship incomplete MediaCodec capability records.
            return null;
        }
    }

    private boolean supports(MediaCodecInfo.VideoCapabilities capabilities) {
        try {
            return capabilities != null && capabilities.areSizeAndRateSupported(width, height, fps);
        } catch (IllegalArgumentException e) {
            return false;
        }
    }

    /** The caller has initialized MediaCodecHelper for this device. */
    public static void apply(Activity activity, String uuid, PreferenceConfiguration config) {
        HostStreamPreset requested = read(activity, uuid);
        if (requested == GLOBAL) return;

        DisplayMetrics metrics = new DisplayMetrics();
        activity.getWindowManager().getDefaultDisplay().getRealMetrics(metrics);
        int longEdge = Math.max(metrics.widthPixels, metrics.heightPixels);
        int shortEdge = Math.min(metrics.widthPixels, metrics.heightPixels);
        MediaCodecInfo.VideoCapabilities avc = capabilities("video/avc");
        MediaCodecInfo.VideoCapabilities hevc = config.videoFormat == PreferenceConfiguration.FormatOption.AUTO
                || config.videoFormat == PreferenceConfiguration.FormatOption.FORCE_HEVC
                ? capabilities("video/hevc") : null;
        MediaCodecInfo.VideoCapabilities av1 = config.videoFormat == PreferenceConfiguration.FormatOption.FORCE_AV1
                ? capabilities("video/av01") : null;

        HostStreamPreset effective = GLOBAL;
        for (int index = requested.ordinal(); index > GLOBAL.ordinal(); index--) {
            HostStreamPreset candidate = PRESETS[index];
            if (candidate != SAVER && (candidate.width > longEdge || candidate.height > shortEdge)) continue;
            boolean supported = switch (config.videoFormat) {
                case FORCE_HEVC -> candidate.supports(hevc != null ? hevc : avc);
                case FORCE_AV1 -> candidate.supports(av1 != null ? av1 : avc);
                case FORCE_H264 -> candidate.supports(avc);
                case AUTO -> candidate.supports(avc) || candidate.supports(hevc);
            };
            if (supported) {
                effective = candidate;
                break;
            }
        }

        if (effective != GLOBAL) {
            config.width = effective.width;
            config.height = effective.height;
            config.fps = effective.fps;
            config.bitrate = effective.bitrate;
        }
        if (effective != requested) {
            Toast.makeText(activity, activity.getString(R.string.nnyc_quality_fallback, effective.describe(activity)),
                    Toast.LENGTH_LONG).show();
        }
    }

    public static void showPicker(Activity activity, String uuid, Runnable onSaved, Runnable reconnect) {
        if (uuid == null) return;

        CharSequence[] labels = new CharSequence[PRESETS.length];
        for (int i = 0; i < PRESETS.length; i++) {
            labels[i] = PRESETS[i].describe(activity);
        }
        int[] selection = {read(activity, uuid).ordinal()};
        Runnable save = () -> {
            storage(activity).edit().putString(uuid, PRESETS[selection[0]].name()).apply();
            if (onSaved != null) onSaved.run();
        };
        AlertDialog.Builder dialog = new AlertDialog.Builder(activity, R.style.NnycPickerTheme)
                .setTitle(reconnect == null ? R.string.nnyc_quality : R.string.nnyc_quality_next_connection)
                .setSingleChoiceItems(labels, selection[0], (ignored, item) -> selection[0] = item)
                .setNegativeButton(android.R.string.cancel, null)
                .setPositiveButton(R.string.nnyc_quality_save, (ignored, item) -> {
                    save.run();
                    Toast.makeText(activity, R.string.nnyc_quality_saved, Toast.LENGTH_SHORT).show();
                });
        if (reconnect != null) {
            dialog.setNeutralButton(R.string.nnyc_quality_reconnect, (ignored, item) -> {
                save.run();
                reconnect.run();
            });
        }
        dialog.show();
    }
}
