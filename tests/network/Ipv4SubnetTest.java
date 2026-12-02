package com.limelight.preferences;

import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.UnknownHostException;

public final class Ipv4SubnetTest {
    private static void check(String local, int prefix, String target, boolean expected)
            throws UnknownHostException {
        boolean actual = Ipv4Subnet.matches((Inet4Address) InetAddress.getByName(local),
                (Inet4Address) InetAddress.getByName(target), prefix);
        if (actual != expected) {
            throw new AssertionError(local + "/" + prefix + " vs " + target + ": expected " + expected);
        }
    }

    public static void main(String[] args) throws UnknownHostException {
        check("10.42.56.7", 17, "10.42.57.7", true);
        check("10.42.56.7", 17, "10.42.184.7", false);
        check("10.42.56.7", 17, "10.42.127.255", true);
        check("10.42.56.7", 17, "10.42.128.0", false);

        check("10.8.38.9", 22, "10.8.36.0", true);
        check("10.8.38.9", 22, "10.8.39.255", true);
        check("10.8.38.9", 22, "10.8.40.0", false);

        check("192.168.1.20", 24, "192.168.1.220", true);
        check("192.168.1.20", 24, "192.168.0.20", false);
        check("10.42.56.7", 16, "10.42.254.255", true);
        check("10.42.56.7", 16, "10.8.56.46", false);
        check("10.0.0.1", 0, "203.0.113.1", true);
        check("192.168.0.1", 32, "192.168.0.1", true);
        check("192.168.0.1", 32, "192.168.0.0", false);
        check("192.168.0.1", -1, "192.168.0.1", false);
        check("192.168.0.1", 33, "192.168.0.1", false);
        System.out.println("IPv4 subnet checks passed");
    }
}
