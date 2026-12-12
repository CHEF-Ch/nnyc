package com.limelight.preferences;

import com.easytier.jni.EasyTierJNI;

import java.io.IOException;
import java.util.UUID;

/** Owns the native forwarding instance used during an EasyTier pairing. */
public final class EasyTierPairingTunnel implements AutoCloseable {
    private static final String[] NO_INSTANCES = {};
    private static EasyTierPairingTunnel active;

    private EasyTierPairingTunnel() {
    }

    public static synchronized EasyTierPairingTunnel open(AssistedPairingCode invitation) throws IOException {
        if (invitation == null || invitation.easyTier == null ||
                !invitation.isFresh(System.currentTimeMillis() / 1000)) {
            throw new IllegalArgumentException("A current EasyTier invitation is required");
        }
        return resume(invitation, UUID.randomUUID());
    }

    static synchronized EasyTierPairingTunnel resume(AssistedPairingCode invitation, UUID instance) throws IOException {
        if (active != null) {
            throw new IOException("An EasyTier connection is already active");
        }

        String config = EasyTierStreamForwarding.configuration(invitation, instance);
        try {
            if (EasyTierJNI.runNetworkInstance(config) != 0) {
                throw new IOException("EasyTier could not start the forwarding instance");
            }
        } catch (LinkageError failure) {
            throw new IOException("This build does not have the EasyTier native libraries");
        } catch (RuntimeException failure) {
            // Native errors can contain configuration details. Only expose the failure stage.
            throw new IOException("EasyTier could not start the forwarding instance");
        }
        active = new EasyTierPairingTunnel();
        return active;
    }

    @Override
    public void close() throws IOException {
        synchronized (EasyTierPairingTunnel.class) {
            if (active != this) {
                return;
            }
            try {
                // The embedded runtime in this app owns a single EasyTier instance.
                if (EasyTierJNI.retainNetworkInstance(NO_INSTANCES) != 0) {
                    throw new IOException("EasyTier could not stop the forwarding instance");
                }
                active = null;
            } catch (RuntimeException | LinkageError failure) {
                throw new IOException("EasyTier could not stop the forwarding instance");
            }
        }
    }
}
