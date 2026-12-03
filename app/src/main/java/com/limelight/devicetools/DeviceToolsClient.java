package com.limelight.devicetools;

import android.content.Context;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.*;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.MessageDigest;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.util.Locale;

import javax.net.ssl.SSLContext;
import javax.net.ssl.SSLSocket;
import javax.net.ssl.TrustManager;
import javax.net.ssl.X509TrustManager;

public final class DeviceToolsClient implements AutoCloseable {
    static final long MAX_FILE = 256L * 1024 * 1024;
    private static final int MAX_FRAME = 64 * 1024;
    private static final String STORE = "nnyc-device-tools";

    private final String address;
    private final int port;
    private final String pin;
    private final String invite;
    private final String key;
    private volatile Socket active;
    private volatile boolean cancelled;

    private DeviceToolsClient(String address, int port, String pin, String invite, String key) {
        this.address = address;
        this.port = port;
        this.pin = pin;
        this.invite = invite;
        this.key = key;
    }

    static DeviceToolsClient fromInvite(String text) throws IOException {
        try {
            if (text == null || text.length() > 400) throw new IllegalArgumentException();
            URI uri = URI.create(text.trim());
            String host = uri.getHost();
            if (host != null && host.startsWith("[") && host.endsWith("]")) host = host.substring(1, host.length() - 1);
            if (!"nnyc-tools".equals(uri.getScheme()) || !"/v1".equals(uri.getPath()) ||
                    host == null || !host.matches("[0-9a-fA-F:.]+") || uri.getPort() < 1 || uri.getPort() > 65535 ||
                    uri.getUserInfo() != null || uri.getFragment() != null || uri.getRawQuery() == null)
                throw new IllegalArgumentException();
            String[] parts = uri.getRawQuery().split("&", -1);
            if (parts.length != 2 || !parts[0].matches("pin=[0-9a-fA-F]{64}") ||
                    !parts[1].matches("invite=[0-9a-fA-F]{64}")) throw new IllegalArgumentException();
            return new DeviceToolsClient(host, uri.getPort(), parts[0].substring(4), text.trim(), parts[1].substring(7));
        } catch (IllegalArgumentException e) {
            throw new IOException("Invalid nnyc device tools invitation.");
        }
    }

    public static DeviceToolsClient load(Context context, String uuid) {
        if (uuid == null) return null;
        try {
            String value = context.getSharedPreferences(STORE, Context.MODE_PRIVATE).getString(uuid, null);
            if (value == null) return null;
            JSONObject saved = new JSONObject(value);
            String host = saved.getString("address");
            String pin = saved.getString("pin");
            String key = saved.getString("key");
            int port = saved.getInt("port");
            if (!host.matches("[0-9a-fA-F:.]+") || !pin.matches("[0-9a-fA-F]{64}")
                    || !key.matches("[0-9a-fA-F]{64}") || port < 1 || port > 65535) return null;
            return new DeviceToolsClient(host, port, pin, null, key);
        } catch (JSONException e) {
            return null;
        }
    }

    public static void forget(Context context, String uuid) {
        if (uuid != null) context.getSharedPreferences(STORE, Context.MODE_PRIVATE).edit().remove(uuid).apply();
    }

    void claim(Context context, String uuid) throws Exception {
        if (invite == null) throw new IOException("A new invitation is required.");
        String granted = command("pair").getString("key");
        if (!granted.matches("[0-9a-fA-F]{64}")) throw new IOException("Invalid authorization response.");
        JSONObject saved = new JSONObject().put("address", address).put("port", port).put("pin", pin).put("key", granted);
        if (!context.getSharedPreferences(STORE, Context.MODE_PRIVATE).edit().putString(uuid, saved.toString()).commit())
            throw new IOException("Could not save device authorization.");
    }

    public JSONObject command(String operation) throws Exception {
        try (SSLSocket socket = connect()) {
            writeFrame(new DataOutputStream(socket.getOutputStream()), request(operation));
            return readFrame(new DataInputStream(socket.getInputStream()));
        }
    }

    void upload(File staged, String name, String hash) throws Exception {
        try (SSLSocket socket = connect(); InputStream source = new FileInputStream(staged)) {
            var out = new DataOutputStream(socket.getOutputStream());
            var in = new DataInputStream(socket.getInputStream());
            writeFrame(out, request("upload").put("name", name).put("size", staged.length()).put("sha256", hash));
            readFrame(in);
            copy(source, out, MAX_FILE, null);
            out.flush();
            readFrame(in);
        }
    }

    void download(String name, File staged) throws Exception {
        try (SSLSocket socket = connect()) {
            writeFrame(new DataOutputStream(socket.getOutputStream()), request("download").put("name", name));
            var in = new DataInputStream(socket.getInputStream());
            JSONObject info = readFrame(in);
            long remaining = info.getLong("size");
            if (remaining < 0 || remaining > MAX_FILE) throw new IOException("File size exceeds the limit.");
            MessageDigest digest = MessageDigest.getInstance("SHA-256");
            try (OutputStream out = new FileOutputStream(staged)) {
                byte[] buffer = new byte[65536];
                while (remaining > 0) {
                    int n = in.read(buffer, 0, (int) Math.min(buffer.length, remaining));
                    if (n == -1) throw new EOFException("Incomplete file.");
                    out.write(buffer, 0, n);
                    digest.update(buffer, 0, n);
                    remaining -= n;
                }
            }
            if (!hex(digest.digest()).equalsIgnoreCase(info.getString("sha256")))
                throw new IOException("File integrity verification failed.");
        }
    }

    static void copy(InputStream in, OutputStream out, long limit, MessageDigest digest) throws IOException {
        if (in == null || out == null) throw new IOException("Could not open the selected file.");
        byte[] buffer = new byte[65536];
        long count = 0;
        int read;
        while ((read = in.read(buffer)) != -1) {
            if (Thread.currentThread().isInterrupted()) throw new InterruptedIOException();
            count += read;
            if (count > limit) throw new IOException("File size exceeds the limit.");
            out.write(buffer, 0, read);
            if (digest != null) digest.update(buffer, 0, read);
        }
    }

    static String hex(byte[] bytes) {
        StringBuilder text = new StringBuilder(bytes.length * 2);
        for (byte value : bytes) {
            text.append(Character.forDigit((value & 0xf0) >>> 4, 16));
            text.append(Character.forDigit(value & 0x0f, 16));
        }
        return text.toString().toUpperCase(Locale.ROOT);
    }

    private JSONObject request(String op) throws JSONException {
        return new JSONObject().put("operation", op).put("key", key);
    }

    private SSLSocket connect() throws GeneralSecurityException, IOException {
        SSLContext context = SSLContext.getInstance("TLS");
        context.init(null, new TrustManager[] {new X509TrustManager() {
            @Override public void checkClientTrusted(X509Certificate[] chain, String type) throws CertificateException {
                throw new CertificateException("Client certificates are not used.");
            }
            @Override public void checkServerTrusted(X509Certificate[] chain, String type) throws CertificateException {
                if (chain == null || chain.length == 0) throw new CertificateException("Missing host certificate.");
                chain[0].checkValidity();
                try {
                    String hash = hex(MessageDigest.getInstance("SHA-256").digest(chain[0].getEncoded()));
                    if (!pin.equalsIgnoreCase(hash)) throw new CertificateException("Host fingerprint changed. Scan again.");
                } catch (GeneralSecurityException e) { throw new CertificateException(e); }
            }
            @Override public X509Certificate[] getAcceptedIssuers() { return new X509Certificate[0]; }
        }}, null);
        SSLSocket socket = (SSLSocket) context.getSocketFactory().createSocket();
        active = socket;
        try {
            if (cancelled) throw new InterruptedIOException();
            socket.connect(new InetSocketAddress(address, port), 5000);
            socket.setSoTimeout(15000);
            socket.startHandshake();
            return socket;
        } catch (IOException | RuntimeException e) {
            socket.close();
            throw e;
        }
    }

    private static void writeFrame(DataOutputStream out, JSONObject data) throws IOException {
        byte[] bytes = data.toString().getBytes(StandardCharsets.UTF_8);
        if (bytes.length > MAX_FRAME) throw new IOException("Request is too long.");
        out.writeInt(bytes.length);
        out.write(bytes);
        out.flush();
    }

    private static JSONObject readFrame(DataInputStream in) throws IOException, JSONException {
        int size = in.readInt();
        if (size < 1 || size > MAX_FRAME) throw new IOException("Invalid response length.");
        byte[] data = new byte[size];
        in.readFully(data);
        JSONObject result = new JSONObject(new String(data, StandardCharsets.UTF_8));
        if (!result.optBoolean("ok")) throw new IOException(result.optString("error", "Host rejected this request."));
        return result;
    }

    @Override public void close() {
        cancelled = true;
        Socket socket = active;
        if (socket != null) {
            try { socket.close(); } catch (IOException ignored) {}
        }
    }
}
