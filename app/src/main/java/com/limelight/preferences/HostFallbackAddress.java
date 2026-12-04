package com.limelight.preferences;

import android.content.Context;

import com.limelight.nvstream.http.ComputerDetails.AddressTuple;
import com.limelight.nvstream.http.NvHTTP;

import java.net.URI;

public final class HostFallbackAddress {
    private static final String PREFS = "nnyc_host_fallback";

    private HostFallbackAddress() {}

    public static AddressTuple read(Context context, String uuid) {
        if (uuid == null) return null;
        return parse(context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(uuid, null));
    }

    public static void save(Context context, String uuid, AddressTuple address) {
        var editor = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit();
        if (address == null) editor.remove(uuid);
        else editor.putString(uuid, address.toString());
        editor.apply();
    }

    public static AddressTuple parse(String input) {
        if (input == null) return null;
        String value = input.trim();
        if (value.regionMatches(true, 0, "nnyc:", 0, 5)) value = HostCode.parse(value);
        if (value == null || value.isEmpty() || value.length() > 300) return null;
        AddressTuple parsed = parseAuthority(value);
        if (parsed != null || !value.contains(":") || value.startsWith("[")) return parsed;
        return parseAuthority("[" + value + "]");
    }

    private static AddressTuple parseAuthority(String value) {
        try {
            URI uri = URI.create("moonlight://" + value);
            int port = uri.getPort();
            if (uri.getHost() == null || uri.getRawUserInfo() != null || !uri.getRawPath().isEmpty()
                    || uri.getRawQuery() != null || uri.getRawFragment() != null || port == 0 || port > 65535) {
                return null;
            }
            return new AddressTuple(uri.getHost(), port == -1 ? NvHTTP.DEFAULT_HTTP_PORT : port);
        } catch (IllegalArgumentException e) {
            return null;
        }
    }
}
