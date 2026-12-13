package com.limelight.devicetools;

import android.content.ContentResolver;
import android.database.Cursor;
import android.net.Uri;
import android.provider.OpenableColumns;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.security.MessageDigest;

// Upload staging is scoped to one operation. A verified download survives until the save picker returns.
final class TransferFiles {
    private TransferFiles() {}

    /** Streams one file out of the share into a cache file; a partial file is removed on failure. */
    static File download(DeviceToolsClient client, String sourceFolder, String name, File cacheDir)
            throws Exception {
        File staged = File.createTempFile("nnyc-download-", ".part", cacheDir);
        try {
            if (sourceFolder.isEmpty()) client.download(name, staged);
            else client.downloadNested(sourceFolder, name, staged);
            return staged;
        }
        catch (Exception e) {
            staged.delete();
            throw e;
        }
    }

    /** Copies the picked document into the share root, then discards the cached copy. */
    static void upload(DeviceToolsClient client, ContentResolver resolver, Uri uri, String name, File cacheDir)
            throws Exception {
        File staged = File.createTempFile("nnyc-upload-", ".part", cacheDir);
        try {
            MessageDigest digest = MessageDigest.getInstance("SHA-256");
            try (var in = resolver.openInputStream(uri);
                 var out = new FileOutputStream(staged)) {
                if (in == null) throw new IOException("Document provider unavailable");
                DeviceToolsClient.copy(in, out, DeviceToolsClient.MAX_FILE, digest);
            }
            // Uploads always land in the Windows share root, not the folder being browsed.
            client.upload(staged, name, DeviceToolsClient.hex(digest.digest()));
        }
        finally {
            staged.delete();
        }
    }

    /** Writes a verified download to the document the user picked. */
    static void save(ContentResolver resolver, Uri uri, File staged) throws IOException {
        try (var in = new FileInputStream(staged);
             var out = resolver.openOutputStream(uri, "w")) {
            if (out == null) throw new IOException("Document provider unavailable");
            DeviceToolsClient.copy(in, out, DeviceToolsClient.MAX_FILE, null);
        }
    }

    static String displayName(ContentResolver resolver, Uri uri) {
        try (Cursor row = resolver.query(uri,
                new String[] {OpenableColumns.DISPLAY_NAME}, null, null, null)) {
            if (row != null && row.moveToFirst()) {
                String name = row.getString(0);
                if (name != null && !name.trim().isEmpty()) return name;
            }
        }
        catch (RuntimeException ignored) {}
        return null;
    }
}
