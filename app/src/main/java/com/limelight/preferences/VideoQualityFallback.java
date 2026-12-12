package com.limelight.preferences;

import java.util.ArrayList;
import java.util.List;
import java.util.function.Predicate;

public final class VideoQualityFallback {
    public record Mode(int width, int height, int fps) {}

    /** Ceiling for the app-local tunnel, whose loopback forwarder must not queue large bursts. */
    public static final int TUNNEL_BITRATE_CAP = 3000;
    private static final int TUNNEL_LONG_EDGE = 1280;
    private static final int TUNNEL_SHORT_EDGE = 720;
    private static final int TUNNEL_FPS_CAP = 30;

    private static final int[] LOWER_RATES = {120, 90, 60, 45, 30, 24};
    private static final int[][] RESOLUTIONS = {
            {3840, 2160}, {2560, 1440}, {1920, 1080}, {1280, 720}, {854, 480}, {640, 360}
    };

    private VideoQualityFallback() {}

    /**
     * Caps an embedded tunnel stream at 720p30. Orientation is preserved and a smaller
     * request is never upscaled, so the tunnel cannot ask for more than it did before.
     */
    public static Mode limitForTunnel(Mode requested) {
        boolean portrait = requested.height() > requested.width();
        int maxWidth = portrait ? TUNNEL_SHORT_EDGE : TUNNEL_LONG_EDGE;
        int maxHeight = portrait ? TUNNEL_LONG_EDGE : TUNNEL_SHORT_EDGE;
        return new Mode(Math.min(requested.width(), maxWidth), Math.min(requested.height(), maxHeight),
                Math.min(requested.fps(), TUNNEL_FPS_CAP));
    }

    public static List<Mode> candidates(Mode requested) {
        var candidates = new ArrayList<Mode>();
        addRates(candidates, requested.width(), requested.height(), requested.fps());
        boolean portrait = requested.height() > requested.width();
        for (int[] resolution : RESOLUTIONS) {
            int width = resolution[portrait ? 1 : 0];
            int height = resolution[portrait ? 0 : 1];
            if (width <= requested.width() && height <= requested.height()
                    && (width < requested.width() || height < requested.height())) {
                addRates(candidates, width, height, requested.fps());
            }
        }
        return candidates;
    }

    private static void addRates(List<Mode> result, int width, int height, int fps) {
        result.add(new Mode(width, height, fps));
        for (int rate : LOWER_RATES) {
            if (rate < fps) result.add(new Mode(width, height, rate));
        }
    }

    public static int select(List<Mode> modes, int start, Predicate<Mode> supported) {
        int first = Math.max(0, Math.min(start, modes.size() - 1));
        for (int index = first; index < modes.size(); index++) {
            if (supported.test(modes.get(index))) return index;
        }
        // If this device reports incomplete capabilities, leave startup to the real decoder.
        return first;
    }

    public static int nextAfterDecoderFailure(List<Mode> modes, int previousIndex) {
        Mode previous = modes.get(previousIndex);
        int retryFps = previous.fps() > 60 ? 60 : previous.fps() > 30 ? 30 : 24;
        for (int index = previousIndex + 1; index < modes.size(); index++) {
            Mode candidate = modes.get(index);
            if (candidate.width() != previous.width() || candidate.height() != previous.height()
                    || candidate.fps() <= retryFps) return index;
        }
        return -1;
    }
}
