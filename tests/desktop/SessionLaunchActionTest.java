package com.limelight.nvstream;

public class SessionLaunchActionTest {
    private static void check(SessionLaunchAction expected, int liveApp, boolean fromDesktopButton) {
        SessionLaunchAction actual = SessionLaunchAction.choose(liveApp, 7, fromDesktopButton);
        if (actual != expected) {
            throw new AssertionError("Expected " + expected + ", got " + actual);
        }
    }

    public static void main(String[] args) {
        check(SessionLaunchAction.LAUNCH, 0, true);
        check(SessionLaunchAction.RESUME, 7, true);
        // The card showed idle, but a subsequent serverinfo response reports another app.
        check(SessionLaunchAction.KEEP_CURRENT, 12, true);
        check(SessionLaunchAction.LAUNCH, 0, false);
        check(SessionLaunchAction.RESUME, 7, false);
        check(SessionLaunchAction.REPLACE, 12, false);
        System.out.println("Passed six desktop and app-list launch decisions.");
    }
}
