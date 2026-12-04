package com.limelight;

public final class SessionPanelLayoutTest {
    public static void main(String[] args) {
        check(350, 320, 840, 580, new SessionPanelLayout(350, 320, true, false));
        check(10, 340, 360, 630, new SessionPanelLayout(10, 340, false, false));
        check(10, 340, 660, 270, new SessionPanelLayout(320, 310, true, false));
        check(10, 340, 540, 270, new SessionPanelLayout(10, 340, false, true));
        check(250, 340, 600, 270, new SessionPanelLayout(260, 250, true, false));
        System.out.println("Session panel fits tablet, portrait phone and short landscape viewports.");
    }

    private static void check(int left, int width, int right, int height, SessionPanelLayout expected) {
        SessionPanelLayout measured = SessionPanelLayout.expanded(left, width, 10, right, height, 248, 320, 420);
        if (!measured.equals(expected)) throw new AssertionError(measured + " != " + expected);
    }
}
