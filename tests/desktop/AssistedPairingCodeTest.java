import com.limelight.preferences.AssistedPairingCode;

public final class AssistedPairingCodeTest {
    public static void main(String[] args) {
        String token = "0a".repeat(12);
        String cert = "ab".repeat(32);
        String code = "nnyc://192.0.2.21:47989/v2?pin=0387&request=" + token
                + "&cert=" + cert + "&expires=1796245200";
        AssistedPairingCode accepted = AssistedPairingCode.parse(code);
        check(accepted != null && accepted.authority.equals("192.0.2.21:47989"), "host address");
        check(accepted.pin.equals("0387") && accepted.requestName.equals("nnyc-" + token), "PIN and request binding");
        check(accepted.hostFingerprint.equals(cert), "host identity");
        check(accepted.isFresh(1796245140) && !accepted.isFresh(1796245200) && !accepted.isFresh(1796245019), "expiry");
        check(AssistedPairingCode.parse(code.replace("192.0.2.21", "[2001:db8::2]")) != null, "IPv6");
        check(AssistedPairingCode.parse(code.replace("0387", "387")) == null, "missing digit");
        check(AssistedPairingCode.parse(code.replace("192.0.2.21", "name@192.0.2.21")) == null, "credentials");
        check(AssistedPairingCode.parse(code + "&pin=2222") == null, "duplicate query field");
        check(AssistedPairingCode.parse(code.replace(cert, cert.substring(1))) == null, "malformed fingerprint");
        check(AssistedPairingCode.parse(code.replace("/v2?", "/v1?")) == null, "ordinary QR versus pairing QR");

        // v2 keeps working without any fallback, and rejects a backup field
        check(AssistedPairingCode.parse(code).fallbackAddress == null, "v2 has no backup");
        check(AssistedPairingCode.parse(code + "&backup=203.0.113.9:47989") == null, "v2 rejects backup");

        String v3 = "nnyc://192.0.2.21:47989/v3?pin=0387&request=" + token
                + "&cert=" + cert + "&expires=1796245200&backup=203.0.113.9:47989";
        AssistedPairingCode withBackup = AssistedPairingCode.parse(v3);
        check(withBackup != null && withBackup.authority.equals("192.0.2.21:47989"), "v3 host address");
        check(withBackup.pin.equals("0387") && withBackup.requestName.equals("nnyc-" + token), "v3 PIN and request binding");
        check(withBackup.hostFingerprint.equals(cert) && withBackup.isFresh(1796245140), "v3 host identity and expiry");
        check(withBackup.fallbackAddress.equals("203.0.113.9:47989"), "v3 backup address");
        check(AssistedPairingCode.parse(v3.replace("203.0.113.9", "198.51.100.200")) != null, "v3 alternative IPv4");
        check(AssistedPairingCode.parse(v3.replace("backup=203.0.113.9:47989", "")) == null, "v3 requires backup");
        check(AssistedPairingCode.parse(v3.replace("203.0.113.9", "203.0.113.256")) == null, "v3 rejects invalid octet");
        check(AssistedPairingCode.parse(v3.replace("203.0.113.9", "host.example")) == null, "v3 rejects hostname backup");
        check(AssistedPairingCode.parse(v3.replace("203.0.113.9", "::ffff:203.0.113.9")) == null, "v3 rejects non-dotted backup");
        check(AssistedPairingCode.parse(v3.replace(":47989", ":47990")) == null, "v3 rejects wrong backup port");
        check(AssistedPairingCode.parse(v3 + "&extra=1") == null, "v3 backup must be last");
        check(AssistedPairingCode.parse(v3.replace(cert, cert.substring(1))) == null, "v3 malformed fingerprint");
        check(AssistedPairingCode.parse(v3.replace("0387", "387")) == null, "v3 missing PIN digit");
        System.out.println("Assisted pairing code checks passed");
    }

    private static void check(boolean passed, String scenario) {
        if (!passed) throw new AssertionError(scenario);
    }
}
