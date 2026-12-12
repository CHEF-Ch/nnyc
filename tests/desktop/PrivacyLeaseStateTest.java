package com.limelight.devicetools;

public final class PrivacyLeaseStateTest {
    public static void main(String[] args) {
        PrivacyLeaseState state = new PrivacyLeaseState();
        check(!state.active(), "a new session has no lease");
        check(!state.renewalFailed(), "an inactive lease does not warn");

        state.requested();
        check(state.active(), "requested lease becomes active");
        check(state.renewalFailed(), "the first renewal failure warns");
        check(!state.renewalFailed(), "later failures stay quiet until recovery");
        check(state.active(), "a failed renewal keeps retrying");

        check(!state.renewalSucceeded(false), "an off response ends the lease");
        check(!state.active(), "recovered lease is no longer active");
        check(!state.renewalFailed(), "recovered lease does not warn");

        state.requested();
        check(state.cleared(), "clearing an active lease reports it");
        check(!state.active() && !state.cleared(), "cleared lease stays inactive");

        check(state.renewalSucceeded(true), "successful renewal stays active");
        check(state.renewalFailed(), "a later failure warns again");
        System.out.println("Privacy lease checks passed");
    }

    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }
}
