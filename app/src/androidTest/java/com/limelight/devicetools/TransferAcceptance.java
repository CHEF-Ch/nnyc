package com.limelight.devicetools;

import android.content.Context;
import android.net.Uri;
import java.io.File;
import java.io.IOException;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.UUID;

public final class TransferAcceptance {
    public static void roundTrip(Context context, String uuid) throws Exception {
        var resolver = context.getContentResolver();
        File cache = context.getCacheDir();
        File source = File.createTempFile("transfer-probe-", ".bin", cache);
        File saved = File.createTempFile("transfer-check-", ".bin", cache);
        File download = null;
        String key = UUID.randomUUID().toString();
        String name = "probe-" + key + ".bin";
        try (var status = new DeviceToolsClient(context, uuid, "127.0.0.1")) {
            String root = status.list("", 0).root;
            if (!root.endsWith("\\pad-share-fixture\\after")) throw new IOException("Unexpected test folder");
            byte[] payload = new byte[131071];
            new java.util.Random(43).nextBytes(payload);
            Files.write(source.toPath(), payload);
            try (var client = new DeviceToolsClient(context, uuid, "127.0.0.1", root)) {
                TransferFiles.upload(client, resolver, Uri.fromFile(source), name, cache);
                download = TransferFiles.download(client, "", name, cache);
            }
            TransferFiles.save(resolver, Uri.fromFile(saved), download);
            if (!Arrays.equals(payload, Files.readAllBytes(saved.toPath()))) throw new IOException("Mismatch");
            TransferHistory.record(context,key,name,true);
            TransferHistory.record(context,key,name,false);
            var history = TransferHistory.read(context,key);
            if (history.size()!=2 || history.get(0).upload || !history.get(1).upload)
                throw new IOException("Incorrect transfer history");
        } finally {
            context.getSharedPreferences(TransferHistory.STORE,Context.MODE_PRIVATE).edit().remove("history:"+key).apply();
            if (download != null) download.delete();
            source.delete();
            saved.delete();
        }
    }
}
