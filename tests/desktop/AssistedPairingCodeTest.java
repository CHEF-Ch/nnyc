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
        System.out.println("Assisted pairing code checks passed");
    }

    private static void check(boolean passed, String scenario) {
        if (!passed) throw new AssertionError(scenario);
    }
}
