package com.limelight.devicetools;

/**
 * Tracks whether the host-side privacy lease is actually active.
 * A remembered preference is not enough: the host may refuse or drop the lease.
 */
public final class PrivacyLeaseState {
    private boolean active;
    private boolean warned;

    public void requested() {
        active = true;
        warned = false;
    }

    public boolean active() {
        return active;
    }

    /** Returns whether the lease is still active after a renewal response. */
    public boolean renewalSucceeded(boolean stillActive) {
        active = stillActive;
        if (stillActive) warned = false;
        return stillActive;
    }

    /** Returns true only for the first failed renewal of the current lease. */
    public boolean renewalFailed() {
        if (!active || warned) return false;
        warned = true;
        return true;
    }

    /** Clears the lease and returns whether it had been active. */
    public boolean cleared() {
        boolean wasActive = active;
        active = false;
        warned = false;
        return wasActive;
    }
}
