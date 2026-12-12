import com.limelight.preferences.AssistedPairingCode;
import com.limelight.preferences.EasyTierStreamForwarding;

import java.util.UUID;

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
        String credential = "A".repeat(43);
        String peer = "tcp://bridge.example:11010";
        String relay = "udp://[2001:db8::1]:11011";
        String v4 = code.replace("192.0.2.21", "10.138.239.1").replace("/v2?", "/v4?")
                + "&network=nnyc-fixture&client=10.138.239.2&credential=" + credential
                + "&peer=" + peer + "&relay=" + relay;
        String v5 = v4.replace("/v4?", "/v5?") + "&direct=192.168.1.24";
        check("192.168.1.24".equals(AssistedPairingCode.parse(v5).easyTier.direct), "combined LAN invitation");
        check(AssistedPairingCode.parse(v5.replace("/v5?", "/v4?")) == null, "legacy QR grammar unchanged");
        check(AssistedPairingCode.parse(v4.replace("/v4?", "/v5?")) == null, "combined QR requires a LAN hint");
        for (String invalid : new String[]{"127.0.0.1", "169.254.1.1", "224.0.0.1", "0.0.0.0",
                "10.0.0.1:5555", "invalid", "10.0.0.1&direct=10.0.0.2"})
            check(AssistedPairingCode.parse(v5.replace("192.168.1.24", invalid)) == null, "invalid LAN hint");
        AssistedPairingCode firstPair = AssistedPairingCode.parse(v4);
        check(firstPair != null && firstPair.easyTier != null && firstPair.fallbackAddress == null, "v4 profile");
        check(firstPair.authority.equals("10.138.239.1:47989") && firstPair.hostFingerprint.equals(cert)
                && firstPair.pin.equals("0387") && firstPair.requestName.equals("nnyc-" + token)
                && firstPair.isFresh(1796245140) && !firstPair.isFresh(1796245200), "v4 pairing data");
        AssistedPairingCode.EasyTierProfile profile = firstPair.easyTier;
        check(profile.network.equals("nnyc-fixture") && profile.clientAddress.equals("10.138.239.2")
                && profile.credential.equals(credential) && profile.peer.equals(peer) && profile.relay.equals(relay),
                "v4 network data");
        check(AssistedPairingCode.parse(v4.replace("&relay=" + relay, "")).easyTier.relay == null, "optional relay");
        check(AssistedPairingCode.parse(v4.replace("nnyc-fixture", "n".repeat(50))) != null, "long network label");
        for (String invalidPeer : new String[] {peer + "/", peer + "?x=1", peer + "#a", "tcp://user@bridge.example:11010",
                "tcp://bridge.example:65536", "tcp://bridge.example:0", "tcp://bridge.example",
                "tcp://127.1:11010", "tcp://01.2.3.4:11010", "tcp://[::gg]:11010", "wss://bridge.example:11010"}) {
            check(AssistedPairingCode.parse(v4.replace(peer, invalidPeer)) == null, "invalid seed " + invalidPeer);
        }
        for (String address : new String[] {"10.138.239.1", "10.138.239.0", "10.138.239.255", "10.138.240.2", "192.0.2.2"}) {
            check(AssistedPairingCode.parse(v4.replace("10.138.239.2", address)) == null, "invalid client address " + address);
        }
        check(AssistedPairingCode.parse(v4.replace(credential, "A".repeat(42) + "B")) == null, "noncanonical credential");
        check(AssistedPairingCode.parse(v4.replace("10.138.239.1", "192.0.2.1")) == null, "public overlay address");
        check(AssistedPairingCode.parse(v4 + "&route=0.0.0.0/0") == null, "unexpected route");
        check(AssistedPairingCode.parse(v4.replace(peer, "tcp://" + ("a".repeat(60) + ".").repeat(5) + "example:11010"))
                == null, "oversized code");

        checkForwarding(v4.replace(credential, "-_".repeat(21) + "A"), peer, relay, accepted);
        System.out.println("Assisted pairing code checks passed");
    }


    private static void checkForwarding(String code, String peer, String relay, AssistedPairingCode legacy) {
        UUID instanceId = UUID.fromString("00000000-0000-4000-8000-000000000001");
        AssistedPairingCode invitation = AssistedPairingCode.parse(code);
        String config = EasyTierStreamForwarding.configuration(invitation, instanceId);
        check(config.contains("instance_id = \"" + instanceId + "\"\ncredential_mode = true\n"), "instance and credential mode");
        check(config.contains("ipv4 = \"10.138.239.2/24\"\n"), "client virtual address");
        check(config.contains("[secure_mode]\nenabled = true\nlocal_private_key = \"" + "+/".repeat(21) + "A=\""),
                "padded native key");
        check(config.contains("[[peer]]\nuri = \"" + peer + "\"\n[[peer]]\nuri = \"" + relay + "\"\n"),
                "primary and backup bootstrap");
        checkPorts(config, "tcp", new int[] {47984, 47989, 48010, 48091});
        checkPorts(config, "udp", new int[] {47998, 47999, 48000});
        check(config.split("\\[\\[port_forward\\]\\]", -1).length == 8, "only seven forwarded ports");
        check(config.contains("[flags]\nno_tun = true\n") && config.contains("p2p_only = true\n"), "P2P without a TUN");
        check(!config.contains("network_secret") && !config.contains(":47990") && !config.contains("0.0.0.0/0"),
                "no shared secret, management port or default route");
        String duplicate = EasyTierStreamForwarding.configuration(
                AssistedPairingCode.parse(code.replace(relay, peer)), instanceId);
        check(duplicate.split("\\[\\[peer\\]\\]", -1).length == 2, "deduplicate same bootstrap endpoint");
        try {
            EasyTierStreamForwarding.configuration(legacy, instanceId);
            throw new AssertionError("Legacy invitations cannot start EasyTier");
        } catch (IllegalArgumentException expected) {
        }
    }

    private static void checkPorts(String config, String protocol, int[] ports) {
        for (int port : ports) {
            check(config.contains("[[port_forward]]\nproto = \"" + protocol + "\"\n"
                    + "bind_addr = \"127.0.0.1:" + port + "\"\n"
                    + "dst_addr = \"10.138.239.1:" + (port == 47998 ? 48198 : port) + "\"\n"), protocol + " forward " + port);
        }
    }

    private static void check(boolean passed, String scenario) {
        if (!passed) throw new AssertionError(scenario);
    }
}
