package com.limelight.preferences;

import java.net.URI;
import java.net.URISyntaxException;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class AssistedPairingCode {
    private static final Pattern FIELDS = Pattern.compile(
            "pin=([0-9]{4})&request=([a-f0-9]{24})&cert=([a-f0-9]{64})&expires=([1-9][0-9]{9})");

    public final String authority;
    public final String pin;
    public final String requestName;
    public final String hostFingerprint;
    private final long expirationSeconds;

    private AssistedPairingCode(String authority, Matcher fields) {
        this.authority = authority;
        pin = fields.group(1);
        requestName = "nnyc-" + fields.group(2);
        hostFingerprint = fields.group(3);
        expirationSeconds = Long.parseLong(fields.group(4));
    }

    public boolean isFresh(long nowSeconds) {
        return expirationSeconds > nowSeconds && expirationSeconds <= nowSeconds + 180;
    }

    public static AssistedPairingCode parse(String raw) {
        if (raw == null || raw.length() > 300) return null;
        try {
            URI uri = new URI(raw.trim());
            if (!"nnyc".equalsIgnoreCase(uri.getScheme()) || !"/v2".equals(uri.getRawPath()) ||
                    uri.getRawUserInfo() != null || uri.getRawFragment() != null || uri.getRawQuery() == null ||
                    uri.getRawAuthority() == null) return null;
            String authority = HostCode.parse("nnyc://" + uri.getRawAuthority() + "/v1");
            Matcher fields = FIELDS.matcher(uri.getRawQuery());
            return authority != null && fields.matches() ? new AssistedPairingCode(authority, fields) : null;
        } catch (URISyntaxException e) {
            return null;
        }
    }
}
