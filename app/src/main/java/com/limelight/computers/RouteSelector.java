package com.limelight.computers;

import java.util.LinkedHashSet;
import java.util.ArrayList;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.FutureTask;

/** Concurrent probes, deterministic preference order. Defer starting the tunnel until needed. */
final class RouteSelector {
    interface Probe<A, R> { R run(A address); }
    interface Backup<R> { R run() throws InterruptedException; }

    @SafeVarargs
    static <A, R> R select(Probe<A, R> probe, Backup<R> fallback, A... addresses)
            throws InterruptedException {
        var seen = new LinkedHashSet<A>();
        var probes = new ArrayList<FutureTask<R>>();
        try {
            for (A address : addresses) {
                if (address == null || !seen.add(address)) continue;
                var task = new FutureTask<R>(() -> probe.run(address));
                probes.add(task);
                new Thread(task, "nnyc-route-probe").start();
            }
            for (var task : probes) {
                try {
                    R result = task.get();
                    if (result != null) return result;
                } catch (ExecutionException error) {
                    if (error.getCause() instanceof Error) throw (Error) error.getCause();
                    throw new IllegalStateException("Route probe failed", error.getCause());
                }
            }
            if (Thread.interrupted()) throw new InterruptedException();
            return fallback.run();
        } finally {
            for (var task : probes) task.cancel(true);
        }
    }

    private RouteSelector() {}
}
