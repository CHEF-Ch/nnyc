package com.limelight.devicetools;

import android.app.Activity;
import com.limelight.R;
import org.json.JSONException;
import org.json.JSONObject;

import java.net.ConnectException;
import java.net.NoRouteToHostException;
import java.net.SocketTimeoutException;

public record PrivacyScreensaverCatalog(String selected, String[] files, boolean active) {
    public static PrivacyScreensaverCatalog read(JSONObject result) throws JSONException {
        var items = result.getJSONArray("files");
        String[] files = new String[items.length()];
        for (int i = 0; i < files.length; i++) files[i] = items.getString(i);
        return new PrivacyScreensaverCatalog(result.getString("selected"), files, !"off".equals(result.getString("state")));
    }

    public String selectedLabel(Activity activity) {
        return selected.isEmpty() ? activity.getString(R.string.nnyc_privacy_default) : selected;
    }

    public static String describeFailure(Activity activity, Exception problem) {
        if (problem instanceof ConnectException || problem instanceof NoRouteToHostException ||
                problem instanceof SocketTimeoutException) {
            return activity.getString(R.string.nnyc_privacy_host_unreachable);
        }
        return activity.getString(R.string.nnyc_tools_failed,
                problem.getMessage() == null ? "" : problem.getMessage());
    }
}
