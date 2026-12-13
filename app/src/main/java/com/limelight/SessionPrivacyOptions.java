package com.limelight;

/**
 * Pure presentation choices for the in-stream privacy panel: no views, no session state and no
 * commands, so Game only wires labels and visibility from one place.
 */
final class SessionPrivacyOptions {
    private final boolean active;
    private final boolean remembered;
    private final boolean leaseLost;

    SessionPrivacyOptions(boolean active, boolean remembered, boolean leaseLost) {
        this.active = active;
        this.remembered = remembered;
        this.leaseLost = leaseLost;
    }

    /** Toggle label: the action the button performs, not the state it reports. */
    int toggleLabel() {
        return active ? R.string.nnyc_tools_privacy_off : R.string.nnyc_privacy_on;
    }

    int preferenceLabel() {
        return remembered ? R.string.nnyc_privacy_pref_on : R.string.nnyc_privacy_pref_off;
    }

    int activeLabel() {
        return active ? R.string.nnyc_privacy_active_on : R.string.nnyc_privacy_active_off;
    }

    /** A switch-off screen that the user asked for, or that the host lost, offers a retry. */
    boolean offersRetry() {
        return !active && (remembered || leaseLost);
    }

    boolean showsRecoveryNotice() {
        return !active && leaseLost;
    }
}
