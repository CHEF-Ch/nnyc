package com.limelight.computers;

import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.atomic.AtomicInteger;

public final class RouteSelectorTest {
    public static void main(String[] args) throws Exception {
        AtomicInteger tunnels = new AtomicInteger();
        RouteSelector.Backup<String> tunnel = () -> {
            tunnels.incrementAndGet();
            return "tunnel";
        };
        var attempts = ConcurrentHashMap.<String>newKeySet();
        String selected = RouteSelector.select(address -> {
            if (!attempts.add(address)) throw new AssertionError("Repeated probe");
            return address.equals("lan") ? null : address;
        }, tunnel, null, "lan", "lan", "manual", "backup");
        if (!"manual".equals(selected) || tunnels.get() != 0) throw new AssertionError("Prefer ordinary paths");
        if (!"tunnel".equals(RouteSelector.select(address -> null, tunnel, "offline", null)) ||
                tunnels.get() != 1) throw new AssertionError("One fallback per attempt");
        for (int i = 0; i < 10; i++)
            if (!"lan".equals(RouteSelector.select(address -> address, tunnel, "lan", "backup")))
                throw new AssertionError("A recovered LAN path must win");
        if (tunnels.get() != 1) throw new AssertionError("Unnecessary tunnel startup");
        Thread.currentThread().interrupt();
        try {
            RouteSelector.select(address -> null, tunnel, (String) null);
            throw new AssertionError("Cancelled poll opened a tunnel");
        } catch (InterruptedException expected) { }
        System.out.println("PASS route order, duplicate addresses, cancellation, fallback and LAN recovery.");
    }
}
