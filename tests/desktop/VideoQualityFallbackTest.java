package com.limelight.preferences;

import java.util.List;

import com.limelight.preferences.VideoQualityFallback.Mode;

public final class VideoQualityFallbackTest {
    public static void main(String[] args) {
        var requested = new Mode(2560, 1440, 120);
        var modes = VideoQualityFallback.candidates(requested);
        int selected = VideoQualityFallback.select(modes, 0, mode ->
                mode.equals(new Mode(1920, 1080, 120)) || mode.equals(new Mode(2560, 1440, 60)));
        check(new Mode(2560, 1440, 60), modes.get(selected), "preserve resolution before lowering it");

        selected = VideoQualityFallback.select(modes, 0, mode -> mode.width() <= 1920 && mode.fps() <= 60);
        check(new Mode(1920, 1080, 60), modes.get(selected), "lower resolution once requested size cannot decode");

        int retry = VideoQualityFallback.select(modes, selected + 1, mode -> mode.width() <= 1920 && mode.fps() <= 60);
        check(new Mode(1920, 1080, 45), modes.get(retry), "retry starts strictly after the failed mode");
        int sixty = VideoQualityFallback.nextAfterDecoderFailure(modes, 0);
        int thirty = VideoQualityFallback.nextAfterDecoderFailure(modes, sixty);
        check(new Mode(2560, 1440, 60), modes.get(sixty), "high refresh runtime retry tries 60 first");
        check(new Mode(2560, 1440, 30), modes.get(thirty), "runtime retry tries 30 before dropping resolution");
        int twentyFour = VideoQualityFallback.nextAfterDecoderFailure(modes, thirty);
        int lower = VideoQualityFallback.nextAfterDecoderFailure(modes, twentyFour);
        check(new Mode(1920, 1080, 120), modes.get(lower), "bounded retry can reach a lower resolution");

        check(requested, modes.get(VideoQualityFallback.select(modes, 0, mode -> false)),
                "missing capability data keeps the initial request");

        List<Mode> portrait = VideoQualityFallback.candidates(new Mode(1440, 2560, 60));
        Mode smaller = portrait.get(VideoQualityFallback.select(portrait, 0, mode -> mode.width() <= 1080));
        check(new Mode(1080, 1920, 60), smaller, "portrait orientation is preserved");

        // Embedded tunnel: capped at 720p30/3 Mbps, orientation kept, smaller requests never upscaled.
        check(new Mode(1280, 720, 30), VideoQualityFallback.limitForTunnel(new Mode(2560, 1440, 120)),
                "tunnel caps landscape to 720p30");
        check(new Mode(720, 1280, 30), VideoQualityFallback.limitForTunnel(new Mode(1440, 2560, 60)),
                "tunnel keeps portrait orientation when capping");
        check(new Mode(854, 480, 24), VideoQualityFallback.limitForTunnel(new Mode(854, 480, 24)),
                "tunnel does not upscale a smaller request");
        check(new Mode(640, 360, 30), VideoQualityFallback.limitForTunnel(new Mode(640, 360, 60)),
                "tunnel still lowers an excessive frame rate below 720p");
        check(new Mode(1280, 720, 30), VideoQualityFallback.limitForTunnel(new Mode(1280, 720, 30)),
                "tunnel leaves an already capped request alone");
        check(3000, VideoQualityFallback.TUNNEL_BITRATE_CAP, "tunnel bitrate ceiling is 3 Mbps");
        List<Mode> tunneled = VideoQualityFallback.candidates(
                VideoQualityFallback.limitForTunnel(new Mode(2560, 1440, 120)));
        check(new Mode(1280, 720, 30), tunneled.get(0), "tunnel candidates start at the capped mode");
        check(tunneled.stream().noneMatch(mode -> mode.width() > 1280 || mode.height() > 720 || mode.fps() > 30),
                "no tunnel candidate exceeds 720p30");

        System.out.println("Quality fallback preserves resolution, retries a lower FPS, caps embedded tunnels and handles missing capability data.");
    }

    private static void check(Mode expected, Mode actual, String description) {
        if (!expected.equals(actual)) {
            throw new AssertionError(description + ": expected " + expected + ", got " + actual);
        }
    }

    private static void check(int expected, int actual, String description) {
        if (expected != actual) {
            throw new AssertionError(description + ": expected " + expected + ", got " + actual);
        }
    }

    private static void check(boolean passed, String description) {
        if (!passed) throw new AssertionError(description);
    }
}
