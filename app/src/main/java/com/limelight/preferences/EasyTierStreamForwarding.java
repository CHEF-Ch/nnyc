package com.limelight.preferences;

import java.util.Objects;
import java.util.UUID;

/** EasyTier settings for the app-local Sunshine transport. */
public final class EasyTierStreamForwarding {
    public static final String LOCAL_HOST = "127.0.0.1";

    private static final int[] TCP_PORTS = {47984, 47989, 48010, 48091};
    private static final int[] UDP_PORTS = {47998, 47999, 48000};

    private EasyTierStreamForwarding() {
    }

    public static String configuration(AssistedPairingCode invitation, UUID instanceId) {
        if (invitation == null || invitation.easyTier == null) {
            throw new IllegalArgumentException("An EasyTier invitation is required");
        }
        Objects.requireNonNull(instanceId, "instanceId");
        AssistedPairingCode.EasyTierProfile profile = invitation.easyTier;
        // The invitation parser has already validated each field. The native
        // EasyTier parser expects a padded, standard-base64 X25519 private key.
        String privateKey = profile.credential.replace('-', '+').replace('_', '/') + "=";
        String host = invitation.authority.substring(0, invitation.authority.indexOf(':'));
        StringBuilder config = new StringBuilder()
                .append("instance_name = \"nnyc-stream\"\n")
                .append("instance_id = \"").append(instanceId).append("\"\n")
                .append("credential_mode = true\n").append("dhcp = false\n")
                .append("ipv4 = \"").append(profile.clientAddress).append("/24\"\n")
                .append("listeners = [\"udp://0.0.0.0:0\", \"tcp://0.0.0.0:0\"]\n")
                .append("[network_identity]\nnetwork_name = \"").append(profile.network).append("\"\n")
                .append("[secure_mode]\nenabled = true\nlocal_private_key = \"").append(privateKey).append("\"\n");

        appendPeer(config, profile.peer);
        if (profile.relay != null && !profile.relay.equals(profile.peer)) {
            appendPeer(config, profile.relay);
        }
        appendForwards(config, host, "tcp", TCP_PORTS);
        appendForwards(config, host, "udp", UDP_PORTS);
        return config.append("[flags]\n")
                .append("no_tun = true\n")
                .append("bind_device = false\n")
                .append("private_mode = true\n")
                .append("enable_encryption = true\n")
                .append("disable_upnp = true\n")
                .append("p2p_only = true\n")
                .toString();
    }

    private static void appendPeer(StringBuilder config, String address) {
        config.append("[[peer]]\nuri = \"").append(address).append("\"\n");
    }

    private static void appendForwards(StringBuilder config, String host, String protocol, int[] ports) {
        for (int port : ports) {
            config.append("[[port_forward]]\n")
                    .append("proto = \"").append(protocol).append("\"\n")
                    .append("bind_addr = \"").append(LOCAL_HOST).append(':').append(port).append("\"\n")
                    .append("dst_addr = \"").append(host).append(':').append(port == 47998 ? 48198 : port).append("\"\n");
        }
    }
}
