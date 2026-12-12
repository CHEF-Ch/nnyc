package com.limelight.preferences;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.content.SharedPreferences;
import android.media.MediaCodecInfo;
import android.view.ContextThemeWrapper;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import com.limelight.R;
import com.limelight.binding.video.MediaCodecHelper;

import java.util.ArrayList;
import java.util.List;

public final class HostStreamPreset {
    private static final int[] WIDTHS = {0, 640, 854, 1280, 1920, 2560, 3840};
    private static final int[] HEIGHTS = {0, 360, 480, 720, 1080, 1440, 2160};
    private static final int[] FRAME_RATES = {0, 24, 30, 45, 60, 90, 120};
    private static final int[] BITRATES = {0, 3000, 5000, 8000, 10000, 15000, 20000, 30000, 40000,
            60000, 80000, 100000, 120000, 150000};
    private static final int AUDIO_GLOBAL = 0;
    private static final int AUDIO_MUTED = 1;
    private static final int AUDIO_BOTH = 2;

    private record Selection(int width, int fps, int bitrate, int audio) {}
    private record Field(int title, String[] options, int selected) {}

    private static final Selection GLOBAL = new Selection(0, 0, 0, AUDIO_GLOBAL);

    private HostStreamPreset() {}

    private static SharedPreferences storage(Context context) {
        return context.getSharedPreferences("nnyc-host-quality", Context.MODE_PRIVATE);
    }

    private static Selection read(Context context, String uuid) {
        if (uuid == null) return GLOBAL;
        SharedPreferences prefs = storage(context);
        Selection legacy = switch (prefs.getString(uuid, "")) {
            case "SAVER" -> new Selection(1280, 30, 8000, AUDIO_GLOBAL);
            case "GAME", "STANDARD" -> new Selection(1920, 60, 15000, AUDIO_GLOBAL);
            case "OFFICE", "CLEAR" -> new Selection(2560, 60, 40000, AUDIO_GLOBAL);
            case "ULTRA" -> new Selection(3840, 60, 80000, AUDIO_GLOBAL);
            default -> GLOBAL;
        };
        return new Selection(prefs.getInt(uuid + ".width", legacy.width()),
                prefs.getInt(uuid + ".fps", legacy.fps()), prefs.getInt(uuid + ".bitrate", legacy.bitrate()),
                prefs.getInt(uuid + ".audio", AUDIO_GLOBAL));
    }

    public static String selectedName(Context context, String uuid) {
        Selection saved = read(context, uuid);
        PreferenceConfiguration defaults = PreferenceConfiguration.readPreferences(context);
        int resolution = indexOf(WIDTHS, saved.width());
        return context.getString(R.string.nnyc_quality_summary,
                resolution == 0 ? defaults.width : WIDTHS[resolution],
                resolution == 0 ? defaults.height : HEIGHTS[resolution],
                saved.fps() == 0 ? defaults.fps : saved.fps(),
                (saved.bitrate() == 0 ? defaults.bitrate : saved.bitrate()) / 1000);
    }

    public static void forget(Context context, String uuid) {
        storage(context).edit().remove(uuid).remove(uuid + ".width").remove(uuid + ".fps")
                .remove(uuid + ".bitrate").remove(uuid + ".audio").apply();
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

    private static boolean supports(MediaCodecInfo.VideoCapabilities capabilities, VideoQualityFallback.Mode mode) {
        try {
            return capabilities != null && capabilities.areSizeAndRateSupported(mode.width(), mode.height(), mode.fps());
        } catch (IllegalArgumentException e) {
            return false;
        }
    }

    /**
     * Called after MediaCodecHelper initialization. Returns the index for a decoder-init retry.
     * {@code tunnel} caps the saved selection before decoder candidates are computed, so an
     * embedded tunnel never offers a candidate above 720p30/3 Mbps. Direct hosts are untouched.
     */
    public static int apply(Activity activity, String uuid, PreferenceConfiguration config, int startIndex,
                            boolean tunnel) {
        Selection overrides = read(activity, uuid);
        int resolution = indexOf(WIDTHS, overrides.width());
        if (resolution != 0) {
            config.width = WIDTHS[resolution];
            config.height = HEIGHTS[resolution];
        }
        if (overrides.fps() > 0) config.fps = overrides.fps();
        if (overrides.bitrate() > 0) config.bitrate = overrides.bitrate();
        if (overrides.audio() == AUDIO_MUTED) config.playHostAudio = false;
        else if (overrides.audio() == AUDIO_BOTH) config.playHostAudio = true;

        if (tunnel) {
            VideoQualityFallback.Mode capped = VideoQualityFallback.limitForTunnel(
                    new VideoQualityFallback.Mode(config.width, config.height, config.fps));
            config.width = capped.width();
            config.height = capped.height();
            config.fps = capped.fps();
            config.bitrate = Math.min(config.bitrate, VideoQualityFallback.TUNNEL_BITRATE_CAP);
        }

        List<MediaCodecInfo.VideoCapabilities> decoders = playbackCapabilities(config.videoFormat);
        var modes = VideoQualityFallback.candidates(new VideoQualityFallback.Mode(config.width, config.height, config.fps));
        int selected = VideoQualityFallback.select(modes, startIndex, mode -> {
            if (mode.fps() > getDisplayFps(activity, config.unlockFps, mode.width(), mode.height())) return false;
            return decoders.stream().anyMatch(decoder -> supports(decoder, mode));
        });
        if (selected != 0) {
            VideoQualityFallback.Mode effective = modes.get(selected);
            config.width = effective.width();
            config.height = effective.height();
            config.fps = effective.fps();
            config.bitrate = Math.min(config.bitrate, PreferenceConfiguration.getDefaultBitrate(
                    config.width + "x" + config.height, Integer.toString(config.fps)));
            Toast.makeText(activity, activity.getString(R.string.nnyc_quality_adjusted,
                    config.width, config.height, config.fps), Toast.LENGTH_LONG).show();
        }
        return VideoQualityFallback.nextAfterDecoderFailure(modes, selected);
    }

    private static List<MediaCodecInfo.VideoCapabilities> playbackCapabilities(PreferenceConfiguration.FormatOption format) {
        MediaCodecInfo.VideoCapabilities decoder = switch (format) {
            case AUTO, FORCE_HEVC -> capabilities("video/hevc");
            case FORCE_AV1 -> capabilities("video/av01");
            case FORCE_H264 -> null;
        };
        var selected = new ArrayList<MediaCodecInfo.VideoCapabilities>(2);
        if (decoder != null) selected.add(decoder);
        if (decoder == null || format == PreferenceConfiguration.FormatOption.AUTO) {
            var avc = capabilities("video/avc");
            if (avc != null) selected.add(avc);
        }
        return selected;
    }

    private static int getDisplayFps(Activity activity, boolean unlocked, int width, int height) {
        if (unlocked) return Integer.MAX_VALUE;
        var display = activity.getWindowManager().getDefaultDisplay();
        float maximum = display.getRefreshRate();
        if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.M) {
            var current = display.getMode();
            for (var mode : display.getSupportedModes()) {
                boolean sameSize = mode.getPhysicalWidth() == current.getPhysicalWidth()
                        && mode.getPhysicalHeight() == current.getPhysicalHeight();
                boolean fitsVideo = mode.getPhysicalWidth() >= width && mode.getPhysicalHeight() >= height
                        && (width > 4096 || mode.getPhysicalWidth() <= 4096);
                if (sameSize || fitsVideo) maximum = Math.max(maximum, mode.getRefreshRate());
            }
        }
        int fps = Math.round(maximum);
        return fps > 0 ? fps : Integer.MAX_VALUE;
    }

    public static void showPicker(Activity activity, String uuid, Runnable onSaved) {
        if (uuid == null) return;

        int pickerTheme = R.style.NnycPickerTheme;
        Context theme = new ContextThemeWrapper(activity, pickerTheme);
        var content = new LinearLayout(theme);
        content.setOrientation(LinearLayout.VERTICAL);
        int padding = Math.round(24 * theme.getResources().getDisplayMetrics().density);
        content.setPadding(padding, padding / 2, padding, padding / 2);
        var scroll = new ScrollView(theme);
        scroll.addView(content);

        Runnable save = editFields(activity, content, uuid, false, () -> {});

        new AlertDialog.Builder(activity, pickerTheme)
                .setTitle(R.string.nnyc_quality)
                .setView(scroll)
                .setNegativeButton(android.R.string.cancel, null)
                .setPositiveButton(R.string.nnyc_quality_save, (ignored, item) -> {
                    save.run();
                    if (onSaved != null) onSaved.run();
                    Toast.makeText(activity, R.string.nnyc_quality_saved, Toast.LENGTH_SHORT).show();
                }).show();
    }

    public static void populateInline(Activity activity, LinearLayout content, String uuid, Runnable resized,
                                      Runnable saved, Runnable reconnect) {
        Context context = content.getContext();
        content.addView(caption(context, R.string.nnyc_quality_next_connection));
        Runnable save = editFields(activity, content, uuid, true, resized);
        var actions = new LinearLayout(context);
        content.addView(actions);
        var saveOnly = button(context, context.getText(R.string.nnyc_quality_save), true);
        var saveAndReconnect = button(context, context.getText(R.string.nnyc_quality_reconnect), true);
        actions.addView(saveOnly, new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1));
        actions.addView(saveAndReconnect, new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1));
        saveOnly.setOnClickListener(view -> {
            save.run();
            Toast.makeText(context, R.string.nnyc_quality_saved, Toast.LENGTH_SHORT).show();
            saved.run();
        });
        saveAndReconnect.setOnClickListener(view -> {
            save.run();
            reconnect.run();
        });
    }

    private static Runnable editFields(Activity activity, LinearLayout content, String uuid, boolean inline, Runnable resized) {
        Context context = content.getContext();
        if (!inline) MediaCodecHelper.initialize(activity, GlPreferences.forDecoder(activity).glRenderer);
        PreferenceConfiguration defaults = PreferenceConfiguration.readPreferences(context);
        var decoders = playbackCapabilities(defaults.videoFormat);
        Field[] fields = fields(context, read(context, uuid));
        int[] chosen = new int[fields.length];
        LinearLayout[] groups = new LinearLayout[fields.length];
        Button[] triggers = new Button[fields.length];
        for (int i = 0; i < fields.length; i++) {
            int index = i;
            Field field = fields[i];
            chosen[i] = field.selected();
            content.addView(inline ? caption(context, field.title()) : label(context, field.title()));
            var trigger = button(context, field.options()[chosen[i]], inline);
            triggers[i] = trigger;
            trigger.setContentDescription(context.getString(field.title()) + ": " + trigger.getText());
            content.addView(trigger);
            var group = new LinearLayout(context);
            group.setOrientation(LinearLayout.VERTICAL);
            group.setVisibility(View.GONE);
            groups[i] = group;
            content.addView(group);
            trigger.setOnClickListener(view -> {
                boolean opening = group.getVisibility() != View.VISIBLE;
                for (int j = 0; j < groups.length; j++) {
                    groups[j].setVisibility(View.GONE);
                    triggers[j].setSelected(false);
                }
                if (opening) {
                    group.removeAllViews();
                    LinearLayout row = null;
                    int shown = 0;
                    for (int j = 0; j < field.options().length; j++) {
                        int option = j;
                        boolean available = isAvailable(activity, defaults, decoders, chosen, index, option);
                        if (!available && option != chosen[index]) continue;
                        if (shown++ % 2 == 0) {
                            row = new LinearLayout(context);
                            group.addView(row);
                        }
                        String value = field.options()[option];
                        Button choice = button(context, available ? value
                                : context.getString(R.string.nnyc_quality_unavailable_value, value), inline);
                        choice.setSelected(option == chosen[index]);
                        row.addView(choice, new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1));
                        choice.setOnClickListener(item -> {
                            chosen[index] = option;
                            trigger.setText(value);
                            trigger.setContentDescription(context.getString(field.title()) + ": " + value);
                            group.setVisibility(View.GONE);
                            trigger.setSelected(false);
                            resized.run();
                        });
                    }
                }
                group.setVisibility(opening ? View.VISIBLE : View.GONE);
                trigger.setSelected(opening);
                resized.run();
            });
        }
        content.addView(inline ? caption(context, R.string.nnyc_host_audio_hint) : label(context, R.string.nnyc_host_audio_hint));
        return () -> save(context, uuid, chosen);
    }

    private static boolean isAvailable(Activity activity, PreferenceConfiguration defaults,
                                       List<MediaCodecInfo.VideoCapabilities> decoders, int[] chosen, int field, int option) {
        if (option == 0 || field == 3) return true;
        int resolution = field == 0 ? option : chosen[0];
        int width = resolution == 0 ? defaults.width : WIDTHS[resolution];
        int height = resolution == 0 ? defaults.height : HEIGHTS[resolution];
        int displayLimit = getDisplayFps(activity, defaults.unlockFps, width, height);
        if (field == 0) {
            return decoders.isEmpty() || decoders.stream().anyMatch(decoder -> supports(decoder,
                    new VideoQualityFallback.Mode(width, height, Math.min(24, displayLimit))));
        }
        if (field == 1) {
            int fps = FRAME_RATES[option];
            return fps <= displayLimit && (decoders.isEmpty() || decoders.stream().anyMatch(decoder -> supports(decoder,
                    new VideoQualityFallback.Mode(width, height, fps))));
        }
        return decoders.isEmpty() || decoders.stream()
                .anyMatch(decoder -> decoder.getBitrateRange().contains(BITRATES[option] * 1000));
    }

    private static TextView label(Context context, int text) {
        var label = new TextView(context);
        label.setText(text);
        return label;
    }

    private static TextView caption(Context context, int text) {
        var caption = new TextView(context, null, 0, R.style.NnycPanelSection);
        caption.setText(text);
        return caption;
    }

    private static Button button(Context context, CharSequence text, boolean inline) {
        var button = inline ? new Button(context, null, 0, R.style.NnycPanelAction) : new Button(context);
        button.setAllCaps(false);
        button.setText(text);
        return button;
    }

    private static Field[] fields(Context context, Selection selected) {
        String follow = context.getString(R.string.nnyc_quality_global);
        String[] resolutions = new String[WIDTHS.length];
        String[] rates = new String[FRAME_RATES.length];
        String[] bitrates = new String[BITRATES.length];
        resolutions[0] = rates[0] = bitrates[0] = follow;
        for (int i = 1; i < resolutions.length; i++) {
            resolutions[i] = context.getString(R.string.nnyc_quality_dimensions, WIDTHS[i], HEIGHTS[i]);
        }
        for (int i = 1; i < rates.length; i++) rates[i] = context.getString(R.string.nnyc_quality_fps, FRAME_RATES[i]);
        for (int i = 1; i < bitrates.length; i++) bitrates[i] = context.getString(R.string.nnyc_quality_mbps, BITRATES[i] / 1000);
        String[] audio = {follow, context.getString(R.string.nnyc_host_audio_mute), context.getString(R.string.nnyc_host_audio_both)};
        return new Field[]{
                new Field(R.string.nnyc_quality_resolution, resolutions, indexOf(WIDTHS, selected.width())),
                new Field(R.string.nnyc_quality_frame_rate, rates, indexOf(FRAME_RATES, selected.fps())),
                new Field(R.string.nnyc_quality_bitrate, bitrates, indexOf(BITRATES, selected.bitrate())),
                new Field(R.string.nnyc_host_audio, audio,
                        selected.audio() >= AUDIO_GLOBAL && selected.audio() <= AUDIO_BOTH ? selected.audio() : AUDIO_GLOBAL)
        };
    }

    private static void save(Context context, String uuid, int[] selection) {
        storage(context).edit().remove(uuid)
                .putInt(uuid + ".width", WIDTHS[selection[0]])
                .putInt(uuid + ".fps", FRAME_RATES[selection[1]])
                .putInt(uuid + ".bitrate", BITRATES[selection[2]])
                .putInt(uuid + ".audio", selection[3]).apply();
    }

    private static int indexOf(int[] values, int value) {
        for (int index = 1; index < values.length; index++) {
            if (values[index] == value) return index;
        }
        return 0;
    }

}
