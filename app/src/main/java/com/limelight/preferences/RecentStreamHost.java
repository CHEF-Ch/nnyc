package com.limelight.preferences;

import android.content.Context;

public final class RecentStreamHost {
    private static final String STORE = "nnyc-recent-stream";
    private static final String HOST = "host-uuid";

    private RecentStreamHost() {}

    public static String read(Context context) {
        return context.getSharedPreferences(STORE, Context.MODE_PRIVATE).getString(HOST, null);
    }

    public static void record(Context context, String uuid) {
        if (uuid != null && !uuid.isEmpty() && !uuid.equals(read(context))) {
            context.getSharedPreferences(STORE, Context.MODE_PRIVATE).edit().putString(HOST, uuid).apply();
        }
    }

    public static void forget(Context context, String uuid) {
        if (uuid.equals(read(context))) {
            context.getSharedPreferences(STORE, Context.MODE_PRIVATE).edit().remove(HOST).apply();
        }
    }
}
