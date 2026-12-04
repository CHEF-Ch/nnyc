package com.limelight;

record SessionPanelLayout(int mainLeft, int detailsWidth, boolean sideBySide, boolean detailsOnly) {
    static SessionPanelLayout expanded(int mainLeft, int mainWidth, int safeLeft, int safeRight,
                                       int maxHeight, int minSideWidth, int preferredSideWidth, int minStackHeight) {
        int existingLeftSpace = mainLeft - safeLeft;
        if (existingLeftSpace >= minSideWidth) {
            return new SessionPanelLayout(mainLeft, Math.min(preferredSideWidth, existingLeftSpace), true, false);
        }
        boolean shortWindow = maxHeight < minStackHeight;
        int availableSideWidth = safeRight - safeLeft - mainWidth;
        if (shortWindow && availableSideWidth >= minSideWidth) {
            int width = Math.min(preferredSideWidth, availableSideWidth);
            return new SessionPanelLayout(safeLeft + width, width, true, false);
        }
        return new SessionPanelLayout(mainLeft, mainWidth, false, shortWindow);
    }
}
