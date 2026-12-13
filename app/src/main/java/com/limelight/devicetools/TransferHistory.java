package com.limelight.devicetools;

import android.content.Context;
import android.content.SharedPreferences;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/**
 * Per-host transfer history. Newest first, capped at {@link #LIMIT}, stored under the
 * "history:&lt;host&gt;" preference key so existing installs keep their records.
 */
final class TransferHistory {
    static final String STORE = "nnyc-device-tools-history";
    static final int LIMIT = 30;

    static final class Entry {
        final String name;
        final boolean upload;

        Entry(String name, boolean upload) {
            this.name = name;
            this.upload = upload;
        }
    }

    private TransferHistory() {}

    private static String key(String uuid) {
        return "history:" + uuid;
    }

    static void record(Context context, String uuid, String name, boolean upload) {
        if (name == null || name.isEmpty()) return;
        SharedPreferences preferences = context.getSharedPreferences(STORE, Context.MODE_PRIVATE);
        JSONArray next = new JSONArray();
        try {
            next.put(new JSONObject().put("name", name).put("upload", upload)
                    .put("time", System.currentTimeMillis()));
            JSONArray previous = new JSONArray(preferences.getString(key(uuid), "[]"));
            for (int i = 0; i < previous.length() && next.length() < LIMIT; i++) {
                JSONObject item = previous.optJSONObject(i);
                if (item != null) next.put(item);
            }
        }
        catch (JSONException ignored) {}
        preferences.edit().putString(key(uuid), next.toString()).apply();
    }

    static List<Entry> read(Context context, String uuid) {
        List<Entry> entries = new ArrayList<>();
        try {
            JSONArray stored = new JSONArray(context.getSharedPreferences(STORE, Context.MODE_PRIVATE)
                    .getString(key(uuid), "[]"));
            for (int i = 0; i < stored.length(); i++) {
                JSONObject item = stored.optJSONObject(i);
                if (item == null) continue;
                String name = item.optString("name", "");
                if (name.isEmpty()) continue;
                entries.add(new Entry(name, item.optBoolean("upload")));
            }
        }
        catch (JSONException ignored) {}
        return entries;
    }
}
