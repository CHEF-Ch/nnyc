package com.limelight.preferences;

import java.net.Inet4Address;
import java.nio.ByteBuffer;

final class Ipv4Subnet {
    private Ipv4Subnet() {}

    static boolean matches(Inet4Address local, Inet4Address target, int prefixLength) {
        if (prefixLength < 0 || prefixLength > Integer.SIZE) {
            return false;
        }
        if (prefixLength == 0) {
            return true;
        }

        // IPv4 bytes are in network order. Only the most significant prefix bits must match.
        int localAddress = ByteBuffer.wrap(local.getAddress()).getInt();
        int targetAddress = ByteBuffer.wrap(target.getAddress()).getInt();
        int mask = -1 << (Integer.SIZE - prefixLength);
        return (localAddress & mask) == (targetAddress & mask);
    }
}
