package com.limelight.preferences;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.SystemClock;
import com.limelight.devicetools.DeviceToolsClient;
import com.limelight.nvstream.http.NvHTTP;
import com.limelight.computers.IdentityManager;
import com.limelight.binding.crypto.AndroidCryptoProvider;
import com.limelight.nvstream.http.ComputerDetails.AddressTuple;
import com.limelight.nvstream.http.PairingManager;
import java.io.IOException;
import java.net.Socket;
import java.net.InetSocketAddress;
import java.security.cert.X509Certificate;
import java.util.UUID;

/** One active Sunshine port set per app. Only confirmed, device-specific grants survive restart. */
public final class ManagedTunnel {
    private static final String STORE = "nnyc_managed_tunnel";
    public static final AddressTuple LOCAL = new AddressTuple("127.0.0.1",47989);
    private static EasyTierPairingTunnel tunnel;
    private static String owner;
    private static String joining;
    private static AddressTuple joinAddress;

    public static synchronized AddressTuple pairingRoute(AssistedPairingCode code) throws IOException {
        if (!code.requestName.equals(joining) || joinAddress == null) throw new IOException("Invitation expired");
        return joinAddress;
    }
    private static long deadline;
    private static long started;

    private ManagedTunnel() {}
    private static SharedPreferences store(Context c) {
        return c.getSharedPreferences(STORE,Context.MODE_PRIVATE);
    }
    private static void stop() throws IOException {
        if (tunnel != null) tunnel.close();
        tunnel = null;
        owner = joining = null;
        joinAddress = null;
    }
    public static synchronized void cancel(AssistedPairingCode code) {
        if (code != null && code.requestName.equals(joining)) {
            try { stop(); } catch (IOException ignored) {}
        }
    }
    public static synchronized void forget(Context context,String uuid) {
        if (uuid == null) return;
        if (uuid.equals(store(context).getString("host",null))) store(context).edit().clear().apply();
        if (uuid.equals(owner)) try { stop(); } catch (IOException ignored) {}
    }

    public static void begin(AssistedPairingCode code) throws IOException, InterruptedException {
        begin(null, code);
    }

    public static void begin(Context context, AssistedPairingCode code) throws IOException, InterruptedException {
        AddressTuple endpoint = LOCAL;
        if (context != null && code.easyTier.direct != null) {
            var direct = new AddressTuple(code.easyTier.direct, 47989);
            try {
                var http = new NvHTTP(direct, 47984, new IdentityManager(context).getUniqueId(), null,
                        new AndroidCryptoProvider(context.getApplicationContext()));
                if (http.acceptsInvitation(code.hostFingerprint)) endpoint = direct;
            } catch (IOException ignored) { /* Use the temporary grant instead. */ }
        }
        synchronized (ManagedTunnel.class) {
            if (!code.isFresh(System.currentTimeMillis()/1000)) throw new IOException("Invitation expired");
            stop();
            if (endpoint.equals(LOCAL)) tunnel = EasyTierPairingTunnel.open(code);
            joinAddress = endpoint;
            joining = code.requestName;
            deadline = SystemClock.elapsedRealtime()+150000;
            new android.os.Handler(android.os.Looper.getMainLooper()).postDelayed(() -> cancel(code),150000);
        }
        if (!endpoint.equals(LOCAL)) return;
        try {
            awaitHost(30000);
        } catch (IOException | InterruptedException failure) {
            cancel(code);
            throw failure;
        }
    }

    private static void awaitHost(long timeout) throws InterruptedException,IOException {
        long end = SystemClock.elapsedRealtime()+timeout;
        while (SystemClock.elapsedRealtime()<end) {
            try (Socket socket = new Socket()) {
                socket.connect(new InetSocketAddress(LOCAL.address,LOCAL.port),1000);
                socket.setSoTimeout(1800);
                socket.getOutputStream().write("GET /serverinfo HTTP/1.0\r\nHost: localhost\r\n\r\n"
                        .getBytes(java.nio.charset.StandardCharsets.US_ASCII));
                if (socket.getInputStream().read()=='H') return;
            } catch (IOException ignored) {}
            Thread.sleep(350);
        }
        throw new IOException("EasyTier: 请检查引导节点、电脑是否在线和网络连通性");
    }

    public static AddressTuple enroll(Context context,String uuid,AssistedPairingCode code,
                              X509Certificate cert,android.os.CancellationSignal cancel) throws Exception {
        if (cert==null || !PairingManager.matchesHostFingerprint(cert,code.hostFingerprint))
            throw new IOException("主机证书与邀请不符");
        org.json.JSONObject response;
        while (true) {
            cancel.throwIfCanceled();
            synchronized (ManagedTunnel.class) {
                if (!code.requestName.equals(joining) || SystemClock.elapsedRealtime()>=deadline)
                    throw new IOException("组网邀请已过期");
            }
            try (var client = new DeviceToolsClient(context,uuid,pairingRoute(code).address)) {
                response = client.command("network-enroll",null,code.requestName);
            }
            if (!response.optBoolean("waiting")) break;
            Thread.sleep(800);
        }
        String secret = response.getString("credential");
        long until = response.getLong("until");
        if (!secret.matches("[A-Za-z0-9_-]{42}[AEIMQUYcgkosw048]") || until<=System.currentTimeMillis()/1000)
            throw new IOException("设备授权无效");
        var p = code.easyTier;
        String instance = UUID.randomUUID().toString();
        // Store only the network parameters. Never save the pairing PIN or temporary grant.
        synchronized (ManagedTunnel.class) {
            cancel.throwIfCanceled();
            if (!code.requestName.equals(joining)) throw new IOException();
            if (!store(context).edit().clear().putString("host",uuid).putString("authority",code.authority)
                    .putString("network",p.network).putString("client",p.clientAddress)
                    .putString("grant",secret).putString("peer",p.peer).putString("relay",p.relay)
                    .putString("instance",instance).putLong("until",until).commit()) throw new IOException();
            stop();
        }
        AddressTuple direct = verifyDirect(context,uuid,cert,response.optString("direct"));
        if (direct != null) return direct;
        if (fallback(context,uuid)==null) throw new IOException();
        awaitHost(30000);
        return LOCAL;
    }

    // A QR only bootstraps connectivity. A paired host can advertise its current
    // LAN endpoint. Verify it using the pinned Sunshine certificate and UUID.
    public static AddressTuple verifyDirect(Context context,String uuid,X509Certificate cert,String address) {
        if(address==null || !address.matches("[0-9A-Fa-f:.]{2,45}")) return null;
        try {
            var ip=java.net.InetAddress.getByName(address);
            if (ip.isLoopbackAddress() || ip.isAnyLocalAddress() || ip.isMulticastAddress() ||
                    ip.isLinkLocalAddress()) return null;
            var direct=new AddressTuple(ip.getHostAddress(),47989);
            var http=new NvHTTP(direct,47984,new IdentityManager(context).getUniqueId(),
                    cert,new AndroidCryptoProvider(context.getApplicationContext()));
            http.verifiedHost(uuid);
            if(uuid.equals(store(context).getString("host",null)))
                store(context).edit().putString("direct",direct.address).apply();
            return direct;
        } catch(Exception ignored) { return null; }
    }

    public static AddressTuple direct(Context context,String uuid) {
        SharedPreferences s=store(context);
        String address=s.getString("direct",null);
        return address!=null && uuid!=null && uuid.equals(s.getString("host",null)) ?
                new AddressTuple(address,47989):null;
    }

    private static void start(Context context,String uuid) throws IOException {
        SharedPreferences s=store(context);
        AssistedPairingCode profile = AssistedPairingCode.storedNetwork(new String[] {
            s.getString("authority",""), s.getString("network",""), s.getString("client",""),
            s.getString("grant",""), s.getString("peer",""), s.getString("relay","")});
        if(profile==null) throw new IOException();
        tunnel=EasyTierPairingTunnel.resume(profile,UUID.fromString(s.getString("instance","")));
        owner=uuid;
        started=SystemClock.elapsedRealtime();
    }

    /** Called only when the ordinary routes fail. Doesn't displace another host's live stream. */
    public static synchronized AddressTuple fallback(Context context,String uuid) {
        if (uuid==null || joining!=null || !uuid.equals(store(context).getString("host",null)) ||
                store(context).getLong("until",0)<=System.currentTimeMillis()/1000) return null;
        try {
            if (tunnel==null) start(context,uuid);
            return uuid.equals(owner)?LOCAL:null;
        } catch (IOException | IllegalArgumentException ignored) {return null;}
    }
    public static synchronized boolean owns(String uuid) {
        return uuid != null && uuid.equals(owner);
    }

    // Discovery alone must never disrupt an active forwarded stream.
    public static synchronized void directConnected(String uuid) {
        if (!owns(uuid)) return;
        var previous = tunnel;
        new Thread(() -> {
            synchronized (ManagedTunnel.class) {
                if (tunnel == previous && owns(uuid)) {
                    try { stop(); } catch (IOException ignored) {}
                }
            }
        }, "nnyc-release-forwarder").start();
    }

    public static synchronized void unreachable(String uuid) {
        if (uuid!=null && uuid.equals(owner) && SystemClock.elapsedRealtime()-started>60000) {
            try {stop();} catch (IOException ignored) {}
        }
    }
}
