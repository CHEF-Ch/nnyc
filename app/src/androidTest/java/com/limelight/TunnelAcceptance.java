package com.limelight;

import android.app.Instrumentation;
import android.os.Bundle;
import android.content.Context;
import com.limelight.computers.ComputerDatabaseManager;
import com.limelight.computers.IdentityManager;
import com.limelight.binding.crypto.AndroidCryptoProvider;
import com.limelight.nvstream.http.*;
import com.limelight.preferences.*;
import com.limelight.devicetools.DeviceToolsClient;
import java.io.*;
import java.security.MessageDigest;

// Hardware acceptance only. No credentials in instrumentation arguments or results.
public final class TunnelAcceptance extends Instrumentation {
    private String mode;
    public void onCreate(Bundle args) {
        super.onCreate(args);
        mode=args.getString("mode");
        start();
    }
    private static int metric(Object object, String name) throws Exception {
        var field=object.getClass().getDeclaredField(name);
        field.setAccessible(true);
        return ((Number)field.get(object)).intValue();
    }

    private String observe(Game game, boolean sustained) throws Exception {
        var decoder=Game.class.getDeclaredField("decoderRenderer");
        decoder.setAccessible(true);
        int count=0, idle=0, maxIdle=0;
        long first=0;
        for(int i=0; i<(sustained?90:35); i++) {
            Thread.sleep(1000);
            if(game.isFinishing()) break;
            Object renderer=decoder.get(game);
            if(renderer==null) continue;
            var field=renderer.getClass().getDeclaredField("globalVideoStats");
            field.setAccessible(true);
            Object stats=field.get(renderer);
            int next=metric(stats,"totalFramesRendered");
            if(next==0) continue;
            long now=android.os.SystemClock.elapsedRealtime();
            if(first==0) first=now;
            idle=next>count ? 0 : idle+1;
            maxIdle=Math.max(idle,maxIdle);
            count=next;
            if(count>=100 && (!sustained || now-first>=60000)) {
                if(maxIdle>=8) throw new IOException("Video stalled");
                return "frames-"+count+"-received-"+metric(stats,"totalFramesReceived")+
                    "-lost-"+metric(stats,"framesLost")+"-elapsedMs-"+(now-first)+"-maxIdle-"+maxIdle;
            }
        }
        throw new IOException("Playback ended early");
    }

    private Game reconnect(Game game) throws Exception {
        var menu=Game.class.getDeclaredField("sessionMenu");
        menu.setAccessible(true);
        var monitor=addMonitor(Game.class.getName(),null,false);
        try {
            runOnMainSync(() -> game.findViewById(R.id.nnyc_session_tools).performClick());
            waitForIdleSync();
            var popup=(android.widget.PopupWindow)menu.get(game);
            if(popup==null) throw new IOException("Stream panel missing");
            runOnMainSync(() -> popup.getContentView().findViewById(R.id.nnyc_panel_reconnect).performClick());
            var next=(Game)monitor.waitForActivityWithTimeout(35000);
            if(next==null || next==game) throw new IOException("No new session");
            return next;
        } finally { removeMonitor(monitor); }
    }

    public void onStart() {
        Context c=getTargetContext();
        Bundle out=new Bundle();
        String stage="lookup";
        try {
            AndroidCryptoProvider crypto=new AndroidCryptoProvider(c);
            if ("identity".equals(mode)) {
                byte[] hash=MessageDigest.getInstance("SHA-256").digest(crypto.getClientCertificate().getEncoded());
                StringBuilder key=new StringBuilder();
                for(byte b:hash) key.append(String.format("%02X",b));
                out.putString("identity",key.toString());
                finish(-1,out);
                return;
            }
            String fingerprint;
            AssistedPairingCode code=null;
            File input=new File(c.getCacheDir(),"validation-invite");
            try(BufferedReader reader=new BufferedReader(new FileReader(input))) {
                String data=reader.readLine();
                if ("join".equals(mode) || "handoff".equals(mode) || "combined".equals(mode)) {
                    byte[] png = android.util.Base64.decode(data,android.util.Base64.DEFAULT);
                    var bitmap=android.graphics.BitmapFactory.decodeByteArray(png,0,png.length);
                    int width=bitmap.getWidth(),height=bitmap.getHeight();
                    int[] pixels=new int[width*height];
                    bitmap.getPixels(pixels,0,width,0,0,width,height);
                    bitmap.recycle();
                    var source=new com.google.zxing.RGBLuminanceSource(width,height,pixels);
                    var qr = new com.google.zxing.BinaryBitmap(new com.google.zxing.common.HybridBinarizer(source));
                    code=AssistedPairingCode.parse(new com.google.zxing.qrcode.QRCodeReader().decode(qr).getText());
                    fingerprint=code.hostFingerprint;
                } else fingerprint=data;
            } finally {input.delete();}
            ComputerDetails host=null;
            ComputerDatabaseManager db=new ComputerDatabaseManager(c);
            try {
                for(ComputerDetails d:db.getAllComputers()) if(d.serverCert!=null &&
                        PairingManager.matchesHostFingerprint(d.serverCert,fingerprint)) host=d;
            } finally { db.close(); }
            if(host==null) throw new IOException("Not paired");
            stage="start";
            if(code!=null) ManagedTunnel.begin(c,code);
            else if(ManagedTunnel.fallback(c,host.uuid)==null) throw new IOException();
            var route=code==null ? ManagedTunnel.LOCAL : ManagedTunnel.pairingRoute(code);
            if ("combined".equals(mode) && (code.easyTier.direct==null || !route.address.equals(code.easyTier.direct)))
                throw new IOException("Expected authenticated direct connection");
            stage="sunshine";
            String id=new IdentityManager(c).getUniqueId();
            if ("revoked".equals(mode)) {
                for(int i=0;i<8;i++) {
                    try {
                        new NvHTTP(ManagedTunnel.LOCAL,47984,id,host.serverCert,crypto).verifiedHost(host.uuid);
                    } catch(Exception expected) {Thread.sleep(900);continue;}
                    throw new IllegalStateException("Revoked device rejoined");
                }
                out.putString("stage","PASS-revoked");
                finish(-1,out);
                return;
            }
            for(int i=0;;i++){
                try {
                    var http=new NvHTTP(route,0,id,host.serverCert,crypto);
                    var details=http.getComputerDetails(false);
                    if(!host.uuid.equals(details.uuid)||http.getPairState()!=PairingManager.PairState.PAIRED)
                        throw new IOException();
                    break;
                } catch(Exception e){if(i>16) throw e;Thread.sleep(900);}
            }
            if ("combined".equals(mode)) {
                stage="reuse";
                // Re-check the real TLS chain both with a saved pin and with only the QR fingerprint.
                for (int i=0; i<10; i++) {
                    var http=new NvHTTP(route,47984,id,i%2==0 ? host.serverCert : null,crypto);
                    if (!host.serverCert.equals(http.existingPairing(host.uuid,code.hostFingerprint)))
                        throw new IOException("Pairing not reused");
                }
                stage="direct-tools";
                try(var client=new DeviceToolsClient(c,host.uuid,route.address)) {
                    client.command("status");
                    stage="approval";
                    if (!client.command("network-enroll",null,code.requestName).optBoolean("waiting"))
                        throw new IOException("Unexpected approval");
                } finally { ManagedTunnel.cancel(code); }
            } else if(code!=null) {
                stage="enroll";
                route=ManagedTunnel.enroll(c,host.uuid,code,host.serverCert,new android.os.CancellationSignal());
                if ("handoff".equals(mode) && (route.equals(ManagedTunnel.LOCAL) || ManagedTunnel.owns(host.uuid)))
                    throw new IOException("No authenticated direct route");
            }
            stage="mutual-tls";
            if(!route.equals(ManagedTunnel.LOCAL)) {
                stage="direct";
                new NvHTTP(route,47984,id,host.serverCert,crypto).verifiedHost(host.uuid);
            } else try(var client=new DeviceToolsClient(c,host.uuid,"127.0.0.1")){
                client.command("status");
            }
            if ("stream".equals(mode) || "handoff".equals(mode) || "combined".equals(mode) || "recover".equals(mode) || "endurance".equals(mode)) {
                stage="desktop";
                ComputerDetails info=null;
                NvApp desktop=null;
                for(int attempt=0;attempt<4;attempt++) {
                    try {
                        stage="desktop-info";
                        var http=new NvHTTP(route,0,id,host.serverCert,crypto);
                        info=http.getComputerDetails(true);
                        stage="desktop-list";
                        for(var item:http.getAppList()) if("Desktop".equalsIgnoreCase(item.getAppName()) ||
                                "桌面".equals(item.getAppName())) desktop=item;
                        break;
                    } catch(IOException e) { if(attempt==3) throw e; Thread.sleep(900); }
                }
                if (desktop==null || (info.runningGameId!=0 && info.runningGameId!=desktop.getAppId()))
                    throw new IllegalStateException();
                var intent=new android.content.Intent(c,Game.class)
                    .addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)
                    .putExtra(Game.EXTRA_HOST,route.address).putExtra(Game.EXTRA_PORT,47989)
                    .putExtra(Game.EXTRA_HTTPS_PORT,info.httpsPort)
                    .putExtra(Game.EXTRA_APP_NAME,desktop.getAppName()).putExtra(Game.EXTRA_APP_ID,desktop.getAppId())
                    .putExtra(Game.EXTRA_APP_HDR,desktop.isHdrSupported()).putExtra(Game.EXTRA_UNIQUEID,id)
                    .putExtra(Game.EXTRA_PC_UUID,host.uuid).putExtra(Game.EXTRA_PC_NAME,host.name)
                    .putExtra(Game.EXTRA_PRESERVE_RUNNING_APP,true)
                    .putExtra(Game.EXTRA_SERVER_CERT,host.serverCert.getEncoded());
                if ("recover".equals(mode)) {
                    stage="reselect";
                    if (!ManagedTunnel.owns(host.uuid) ||
                            !com.limelight.computers.ConnectionRoutes.refresh(c,intent) ||
                            "127.0.0.1".equals(intent.getStringExtra(Game.EXTRA_HOST)))
                        throw new IOException("Authenticated direct route unavailable");
                }
                stage="launch";
                Game game=(Game)startActivitySync(intent);
                try {
                    stage="video";
                    boolean endurance="endurance".equals(mode);
                    String stats=observe(game,endurance);
                    if(endurance) {
                        stage="reconnect";
                        if(!ManagedTunnel.owns(host.uuid)) throw new IOException("Expected active forwarding");
                        game=reconnect(game);
                        stage="reconnect-video";
                        if("127.0.0.1".equals(game.getIntent().getStringExtra(Game.EXTRA_HOST)))
                            throw new IOException("Direct route not selected");
                        stats+="-direct-"+observe(game,false);
                    }
                    if (endurance || "recover".equals(mode) || "combined".equals(mode)) {
                        stage="release";
                        if(ManagedTunnel.owns(host.uuid)) throw new IOException("Forwarder still active");
                    }
                    mode+="-"+stats;
                } finally {runOnMainSync(game::finish);Thread.sleep(2000);}
            }
            out.putString("stage","PASS-"+mode);
        } catch(Throwable e) {
            out.putString("stage","FAIL-"+stage+"-"+e.getClass().getSimpleName()+"-"+e.getStackTrace()[0].getLineNumber()+"-"+e.getStackTrace()[0].getMethodName());
        }
        finish(-1,out);
    }
}
