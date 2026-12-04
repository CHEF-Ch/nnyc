package com.limelight.preferences;

import java.net.URI;
import java.net.URISyntaxException;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class AssistedPairingCode {
    private static final String IPV4_OCTET = "(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])";
    private static final Pattern FIELDS = Pattern.compile(
            "pin=([0-9]{4})&request=([a-f0-9]{24})&cert=([a-f0-9]{64})&expires=([1-9][0-9]{9})");
    private static final Pattern FIELDS_WITH_BACKUP = Pattern.compile(
            "pin=([0-9]{4})&request=([a-f0-9]{24})&cert=([a-f0-9]{64})&expires=([1-9][0-9]{9})"
                    + "&backup=((?:" + IPV4_OCTET + "\\.){3}" + IPV4_OCTET + "):(47989)");

    public final String authority;
    public final String pin;
    public final String requestName;
    public final String hostFingerprint;
    public final String fallbackAddress;
    private final long expirationSeconds;

    private AssistedPairingCode(String authority, Matcher fields) {
        this.authority = authority;
        pin = fields.group(1);
        requestName = "nnyc-" + fields.group(2);
        hostFingerprint = fields.group(3);
        expirationSeconds = Long.parseLong(fields.group(4));
        fallbackAddress = fields.groupCount() == 6 ? fields.group(5) + ":" + fields.group(6) : null;
    }

    public boolean isFresh(long nowSeconds) {
        return expirationSeconds > nowSeconds && expirationSeconds <= nowSeconds + 180;
    }

    public static AssistedPairingCode parse(String raw) {
        if (raw == null || raw.length() > 300) return null;
        try {
            URI uri = new URI(raw.trim());
            if (!"nnyc".equalsIgnoreCase(uri.getScheme()) ||
                    uri.getRawUserInfo() != null || uri.getRawFragment() != null || uri.getRawQuery() == null ||
                    uri.getRawAuthority() == null) return null;
            final boolean withBackup;
            if ("/v2".equals(uri.getRawPath())) withBackup = false;
            else if ("/v3".equals(uri.getRawPath())) withBackup = true;
            else return null;
            String authority = HostCode.parse("nnyc://" + uri.getRawAuthority() + "/v1");
            Matcher fields = (withBackup ? FIELDS_WITH_BACKUP : FIELDS).matcher(uri.getRawQuery());
            return authority != null && fields.matches() ? new AssistedPairingCode(authority, fields) : null;
        } catch (URISyntaxException e) {
            return null;
        }
    }
}
