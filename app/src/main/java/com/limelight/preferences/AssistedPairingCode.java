package com.limelight.preferences;

import java.net.URI;
import java.net.URISyntaxException;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class AssistedPairingCode {
    private static final String IPV4_OCTET = "(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])";
    private static final String IPV4 = "(?:" + IPV4_OCTET + "\\.){3}" + IPV4_OCTET;
    private static final String PAIRING_FIELDS = "pin=([0-9]{4})&request=([a-f0-9]{24})"
            + "&cert=([a-f0-9]{64})&expires=([1-9][0-9]{9})";
    private static final String DNS_LABEL = "[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?";
    private static final String DNS_NAME = "(?:" + DNS_LABEL + "\\.)*[A-Za-z](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\\.?";
    private static final String PEER_AUTHORITY = "(?:" + IPV4 + "|" + DNS_NAME
            + "|\\[[0-9A-Fa-f:.]+\\]):[1-9][0-9]{0,4}";
    private static final Pattern FIELDS = Pattern.compile(PAIRING_FIELDS);
    private static final Pattern FIELDS_WITH_BACKUP = Pattern.compile(PAIRING_FIELDS
            + "&backup=(" + IPV4 + "):(47989)");
    private static final Pattern FIELDS_WITH_EASYTIER = Pattern.compile(PAIRING_FIELDS
            + "&network=([A-Za-z0-9-]{1,50})&client=(" + IPV4 + ")"
            + "&credential=([A-Za-z0-9_-]{42}[AEIMQUYcgkosw048])"
            + "&peer=(tcp|udp)://(" + PEER_AUTHORITY + ")"
            + "(?:&relay=(tcp|udp)://(" + PEER_AUTHORITY + "))?"
            + "(?:&direct=(" + IPV4 + "))?");
    private static final Pattern V4_AUTHORITY = Pattern.compile("(" + IPV4 + "):47989");

    public final String authority;
    public final String pin;
    public final String requestName;
    public final String hostFingerprint;
    public final String fallbackAddress;
    public final EasyTierProfile easyTier;
    private final long expirationSeconds;

    /**
     * Typed EasyTier fields of a v4 first-pair invitation. The overlay addresses are virtual
     * hosts on one private /24; the credential is a per-pair secret, never a network password.
     */
    public static final class EasyTierProfile {
        public final String network;
        public final String clientAddress;
        public final String credential;
        public final String peer;
        public final String relay;
        public final String direct;

        private EasyTierProfile(String network, String clientAddress, String credential,
                String peer, String relay, String direct) {
            this.network = network;
            this.clientAddress = clientAddress;
            this.credential = credential;
            this.peer = peer;
            this.relay = relay;
            this.direct = direct;
        }
    }

    private AssistedPairingCode(String authority, Matcher fields, String fallbackAddress,
            EasyTierProfile easyTier) {
        this.authority = authority;
        pin = fields.group(1);
        requestName = "nnyc-" + fields.group(2);
        hostFingerprint = fields.group(3);
        expirationSeconds = Long.parseLong(fields.group(4));
        this.fallbackAddress = fallbackAddress;
        this.easyTier = easyTier;
    }

    public boolean isFresh(long nowSeconds) {
        return expirationSeconds > nowSeconds && expirationSeconds <= nowSeconds + 180;
    }

    public static AssistedPairingCode parse(String raw) {
        if (raw == null || raw.length() > 512) return null;
        try {
            URI uri = new URI(raw.trim());
            if (!"nnyc".equalsIgnoreCase(uri.getScheme()) ||
                    uri.getRawUserInfo() != null || uri.getRawFragment() != null || uri.getRawQuery() == null ||
                    uri.getRawAuthority() == null) return null;
            if ("/v4".equals(uri.getRawPath()) || "/v5".equals(uri.getRawPath())) return parseEasyTier(uri);
            if (raw.length() > 300) return null;
            final boolean withBackup;
            if ("/v2".equals(uri.getRawPath())) withBackup = false;
            else if ("/v3".equals(uri.getRawPath())) withBackup = true;
            else return null;
            String authority = HostCode.parse("nnyc://" + uri.getRawAuthority() + "/v1");
            Matcher fields = (withBackup ? FIELDS_WITH_BACKUP : FIELDS).matcher(uri.getRawQuery());
            return authority != null && fields.matches()
                    ? new AssistedPairingCode(authority, fields,
                            withBackup ? fields.group(5) + ":" + fields.group(6) : null, null)
                    : null;
        } catch (URISyntaxException e) {
            return null;
        }
    }

    private static AssistedPairingCode parseEasyTier(URI uri) {
        Matcher authority = V4_AUTHORITY.matcher(uri.getRawAuthority());
        Matcher fields = FIELDS_WITH_EASYTIER.matcher(uri.getRawQuery());
        if (!authority.matches() || !fields.matches()) return null;
        String direct = fields.group(12);
        if ((direct != null) != "/v5".equals(uri.getRawPath())) return null;
        if (direct != null) {
            int first = Integer.parseInt(direct.substring(0, direct.indexOf('.')));
            if (first == 0 || first == 127 || first >= 224 || direct.startsWith("169.254.")) return null;
        }
        String host = authority.group(1);
        String client = fields.group(6);
        if (!virtualHost(host) || !virtualHost(client) || !sameSubnet(host, client)) return null;
        String peer = fields.group(8) + "://" + fields.group(9);
        String relay = fields.group(10) == null ? null : fields.group(10) + "://" + fields.group(11);
        // Reuse the ordinary host grammar so DNS labels, IPv4 and bracketed IPv6 peers are
        // accepted while paths, user info, queries and out-of-range ports are rejected.
        if (HostCode.parse("nnyc://" + fields.group(9) + "/v1") == null ||
                relay != null && HostCode.parse("nnyc://" + fields.group(11) + "/v1") == null) return null;
        return new AssistedPairingCode(host + ":47989", fields, null, new EasyTierProfile(
                fields.group(5), client, fields.group(7), peer, relay, direct));
    }

    // Use exactly the wire grammar for persisted fields. The synthetic fields are always expired.
    static AssistedPairingCode storedNetwork(String[] f) {
        return parse("nnyc://" + f[0] + "/v4?pin=0000&request=000000000000000000000000"
                + "&cert=0000000000000000000000000000000000000000000000000000000000000000"
                + "&expires=1000000000&network=" + f[1] + "&client=" + f[2] + "&credential=" + f[3]
                + "&peer=" + f[4] + (f[5].isEmpty() ? "" : "&relay=" + f[5]));
    }

    private static boolean virtualHost(String address) {
        String[] octets = address.split("\\.");
        int first = Integer.parseInt(octets[0]);
        int second = Integer.parseInt(octets[1]);
        boolean privateAddress = first == 10 || first == 172 && second >= 16 && second <= 31
                || first == 192 && second == 168;
        return privateAddress && Integer.parseInt(octets[3]) != 0 && Integer.parseInt(octets[3]) != 255;
    }

    private static boolean sameSubnet(String host, String client) {
        return !host.equals(client) && host.regionMatches(0, client, 0, host.lastIndexOf('.') + 1);
    }
}
