package com.limelight.computers;

import android.content.Context;
import android.content.Intent;
import android.os.SystemClock;
import com.limelight.Game;
import com.limelight.binding.PlatformBinding;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.ComputerDetails.AddressTuple;
import com.limelight.nvstream.http.NvHTTP;
import com.limelight.preferences.HostFallbackAddress;
import com.limelight.preferences.ManagedTunnel;
import org.xmlpull.v1.XmlPullParserException;
import java.io.IOException;
import java.util.Arrays;

public final class ConnectionRoutes {
    private ConnectionRoutes() {}

    public static boolean usesEmbeddedTunnel(Intent intent) {
        return "127.0.0.1".equals(intent.getStringExtra(Game.EXTRA_HOST))
                && ManagedTunnel.owns(intent.getStringExtra(Game.EXTRA_PC_UUID));
    }

    private static ComputerDetails probe(Context context, ComputerDetails host, String id,
                                         AddressTuple address, boolean requirePairing) {
        boolean online = host.state == ComputerDetails.State.ONLINE && host.activeAddress != null;
        int https = online && address.port == host.activeAddress.port ? host.httpsPort : 0;
        try {
            NvHTTP http = new NvHTTP(address, https, id, host.serverCert,
                    PlatformBinding.getCryptoProvider(context));
            ComputerDetails result = requirePairing ? http.verifiedHost(host.uuid)
                    : http.getComputerDetails(online && address.equals(host.activeAddress));
            if (result.uuid == null || host.uuid != null && !host.uuid.equals(result.uuid)) return null;
            result.activeAddress = address;
            return result;
        } catch (IOException | XmlPullParserException | IllegalArgumentException error) {
            return null;
        }
    }

    static ComputerDetails resolve(Context context, ComputerDetails host, String id, boolean reconnect)
            throws InterruptedException {
        if (host.addingViaTunnel) return probe(context, host, id, ManagedTunnel.LOCAL, false);
        AddressTuple direct = ManagedTunnel.direct(context, host.uuid);
        return RouteSelector.select((AddressTuple address) -> probe(context, host, id, address,
                reconnect || host.serverCert != null && address.equals(direct)), () -> {
            AddressTuple tunnel = ManagedTunnel.fallback(context, host.uuid);
            if (tunnel == null) return null;
            // Background polling retries naturally. A user-initiated reconnect needs time for startup.
            long deadline = SystemClock.elapsedRealtime() + (reconnect ? 12000 : 0);
            while (true) {
                var result = probe(context, host, id, tunnel, reconnect);
                if (result != null) return result;
                if (SystemClock.elapsedRealtime() >= deadline) break;
                Thread.sleep(400);
            }
            ManagedTunnel.unreachable(host.uuid);
            return null;
        }, direct, host.localAddress, host.manualAddress, host.remoteAddress,
                host.ipv6Address, HostFallbackAddress.read(context, host.uuid));
    }

    /** Called after the old stream and its privacy lease have stopped, off the UI thread. */
    public static boolean refresh(Context context, Intent next) {
        String uuid = next.getStringExtra(Game.EXTRA_PC_UUID);
        byte[] expected = next.getByteArrayExtra(Game.EXTRA_SERVER_CERT);
        if (uuid == null || expected == null) return true; // Preserve legacy launches.
        try {
            ComputerDetails host = ComputerDatabaseManager.lookup(context, uuid);
            if (host == null || host.serverCert == null ||
                    !Arrays.equals(expected, host.serverCert.getEncoded())) return false;
            var result = resolve(context, host, next.getStringExtra(Game.EXTRA_UNIQUEID), true);
            if (result == null) return false;
            next.putExtra(Game.EXTRA_HOST, result.activeAddress.address);
            next.putExtra(Game.EXTRA_PORT, result.activeAddress.port);
            next.putExtra(Game.EXTRA_HTTPS_PORT, result.httpsPort);
            return true;
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        } catch (java.security.cert.CertificateEncodingException | android.database.SQLException e) {
            return false;
        }
        return false;
    }
}
