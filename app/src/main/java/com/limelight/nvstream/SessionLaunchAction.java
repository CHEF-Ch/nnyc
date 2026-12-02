package com.limelight.nvstream;

enum SessionLaunchAction {
    LAUNCH, RESUME, KEEP_CURRENT, REPLACE;

    static SessionLaunchAction choose(int runningId, int requestedId, boolean preserveRunningApp) {
        if (runningId == 0) {
            return LAUNCH;
        }
        if (runningId == requestedId) {
            return RESUME;
        }
        return preserveRunningApp ? KEEP_CURRENT : REPLACE;
    }
}
