package com.limelight.devicetools;

import android.content.Context;
import android.content.SharedPreferences;
import com.limelight.R;

import com.limelight.binding.crypto.AndroidCryptoProvider;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.*;
import java.net.InetSocketAddress;
import java.net.ConnectException;
import java.net.NoRouteToHostException;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.MessageDigest;
import java.security.Principal;
import java.security.PrivateKey;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.util.Locale;

import javax.net.ssl.KeyManager;
import javax.net.ssl.SSLContext;
import javax.net.ssl.SSLHandshakeException;
import javax.net.ssl.SSLSocket;
import javax.net.ssl.TrustManager;
import javax.net.ssl.X509TrustManager;
import javax.net.ssl.X509KeyManager;

public final class DeviceToolsClient implements AutoCloseable {
    private static final class HostRejected extends IOException {
        HostRejected(String message) { super(message); }
    }

    static final class ListingUnsupported extends IOException {
        ListingUnsupported() { super("This host cannot list folders."); }
    }

    static final class Entry {
        final String name;
        final boolean directory;
        final long size;

        Entry(String name, boolean directory, long size) {
            this.name = name;
            this.directory = directory;
            this.size = size;
        }
    }

    static final class Listing {
        final Entry[] entries;
        final int nextOffset;

        final String root;

        Listing(Entry[] entries, int nextOffset, String root) {
            this.root = root;
            this.entries = entries;
            this.nextOffset = nextOffset;
        }
    }

    public static String describeFailure(Context context, Exception problem) {
        if (problem instanceof HostRejected) {
            return context.getString(R.string.nnyc_tools_failed, problem.getMessage());
        }
        if (problem instanceof ConnectException || problem instanceof NoRouteToHostException ||
                problem instanceof SocketTimeoutException) {
            return context.getString(R.string.nnyc_privacy_host_unreachable);
        }
        if (problem instanceof SSLHandshakeException || problem instanceof GeneralSecurityException) {
            return context.getString(R.string.nnyc_tools_verify_pairing);
        }
        if (problem instanceof ListingUnsupported) {
            return context.getString(R.string.nnyc_tools_update_host);
        }
        if (problem instanceof FileNotFoundException || problem instanceof SecurityException) {
            return context.getString(R.string.nnyc_tools_file_access);
        }
        return context.getString(R.string.nnyc_tools_try_again);
    }
    static final long MAX_FILE = 256L * 1024 * 1024;
    static final long MAX_SCREENSAVER = 16L * 1024 * 1024;
    private static final int MAX_FRAME = 64 * 1024;
    private static final String STORE = "nnyc-device-tools-hosts";
    private static final int PORT = 48091;

    private final String address;
    private final String expectedRoot;
    private final String uuid;
    private final SharedPreferences hosts;
    private final AndroidCryptoProvider crypto;
    private volatile Socket active;
    private volatile boolean cancelled;

    public DeviceToolsClient(Context context, String uuid, String address) {
        this(context, uuid, address, "");
    }

    DeviceToolsClient(Context context, String uuid, String address, String expectedRoot) {
        this.address = address;
        this.expectedRoot = expectedRoot;
        this.uuid = uuid;
        this.hosts = context.getSharedPreferences(STORE, Context.MODE_PRIVATE);
        this.crypto = new AndroidCryptoProvider(context.getApplicationContext());
    }

    public static void forget(Context context, String uuid) {
        if (uuid != null) context.getSharedPreferences(STORE, Context.MODE_PRIVATE).edit().remove(uuid).apply();
    }

    public JSONObject command(String operation) throws Exception {
        return command(operation, null);
    }

    public JSONObject command(String operation, String name) throws Exception {
        return command(operation, name, null);
    }

    public JSONObject command(String operation, String name, String session) throws Exception {
        JSONObject header = request(operation);
        if (name != null) header.put("name", name);
        if (session != null) header.put("session", session);
        try (SSLSocket socket = connect("privacy-renew".equals(operation))) {
            writeFrame(new DataOutputStream(socket.getOutputStream()), header);
            return readFrame(new DataInputStream(socket.getInputStream()));
        }
    }

    byte[] screensaverThumbnail(String name) throws Exception {
        try (SSLSocket socket = connect()) {
            writeFrame(new DataOutputStream(socket.getOutputStream()), request("privacy-thumbnail").put("name", name));
            var in = new DataInputStream(socket.getInputStream());
            long size = readFrame(in).getLong("size");
            if (size <= 0 || size > 256 * 1024) throw new IOException("Invalid thumbnail size.");
            byte[] preview = new byte[(int) size];
            in.readFully(preview);
            return preview;
        }
    }

    void upload(File staged, String name, String hash) throws Exception {
        upload("upload", staged, name, hash, MAX_FILE);
    }

    JSONObject uploadScreensaver(File staged, String name, String hash) throws Exception {
        return upload("privacy-upload", staged, name, hash, MAX_SCREENSAVER);
    }

    private JSONObject upload(String operation, File staged, String name, String hash, long limit) throws Exception {
        try (SSLSocket socket = connect(); InputStream source = new FileInputStream(staged)) {
            var out = new DataOutputStream(socket.getOutputStream());
            var in = new DataInputStream(socket.getInputStream());
            writeFrame(out, request(operation).put("name", name).put("size", staged.length()).put("sha256", hash));
            readFrame(in);
            copy(source, out, limit, null);
            out.flush();
            return readFrame(in);
        }
    }

    Listing list(String directory, int offset) throws Exception {
        if (offset < 0) throw new IOException("Invalid page offset.");
        JSONObject header = request("list").put("offset", offset);
        if (!directory.isEmpty()) header.put("directory", directory);
        JSONObject reply;
        try (SSLSocket socket = connect()) {
            writeFrame(new DataOutputStream(socket.getOutputStream()), header);
            reply = readFrame(new DataInputStream(socket.getInputStream()));
        }
        if (reply.has("entries")) {
            JSONArray items = reply.getJSONArray("entries");
            Entry[] entries = new Entry[items.length()];
            for (int i = 0; i < entries.length; i++) {
                JSONObject item = items.getJSONObject(i);
                String name = item.getString("name");
                if (name.isEmpty() || name.indexOf('/') >= 0 || name.indexOf('\\') >= 0)
                    throw new IOException("Invalid shared entry name.");
                String kind = item.getString("kind");
                boolean isDirectory = "directory".equals(kind);
                if (!isDirectory && !"file".equals(kind)) throw new IOException("Unknown shared entry kind.");
                entries[i] = new Entry(name, isDirectory, isDirectory ? 0 : item.getLong("size"));
            }
            int next = reply.has("nextOffset") && !reply.isNull("nextOffset")
                    ? reply.getInt("nextOffset") : -1;
            if (next >= 0 && next <= offset) throw new IOException("Invalid next page offset.");
            return new Listing(entries, next, reply.optString("root"));
        }
        // Older Windows hosts only understand a root listing and answer with "files".
        if (directory.isEmpty() && offset == 0 && reply.has("files")) {
            JSONArray items = reply.getJSONArray("files");
            Entry[] entries = new Entry[items.length()];
            for (int i = 0; i < entries.length; i++) {
                JSONObject item = items.getJSONObject(i);
                entries[i] = new Entry(item.getString("name"), false, item.getLong("size"));
            }
            return new Listing(entries, -1, "");
        }
        throw new ListingUnsupported();
    }

    void download(String name, File staged) throws Exception {
        download("download", null, name, staged);
    }

    void downloadNested(String directory, String name, File staged) throws Exception {
        if (directory == null || directory.isEmpty()) throw new IOException("Missing shared folder.");
        download("download-nested", directory, name, staged);
    }

    private void download(String operation, String directory, String name, File staged) throws Exception {
        try (SSLSocket socket = connect()) {
            JSONObject header = request(operation).put("name", name);
            if (directory != null) header.put("directory", directory);
            writeFrame(new DataOutputStream(socket.getOutputStream()), header);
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
        JSONObject header = new JSONObject().put("operation", op);
        if (!expectedRoot.isEmpty()) header.put("expectedRoot", expectedRoot);
        return header;
    }

    private SSLSocket connect() throws GeneralSecurityException, IOException {
        return connect(false);
    }

    private SSLSocket connect(boolean renewal) throws GeneralSecurityException, IOException {
        SSLContext context = SSLContext.getInstance("TLS");
        X509KeyManager keyManager = new X509KeyManager() {
            @Override public String chooseClientAlias(String[] types, Principal[] issuers, Socket socket) { return "Limelight-RSA"; }
            @Override public String chooseServerAlias(String type, Principal[] issuers, Socket socket) { return null; }
            @Override public X509Certificate[] getCertificateChain(String alias) { return new X509Certificate[]{crypto.getClientCertificate()}; }
            @Override public String[] getClientAliases(String type, Principal[] issuers) { return null; }
            @Override public PrivateKey getPrivateKey(String alias) { return crypto.getClientPrivateKey(); }
            @Override public String[] getServerAliases(String type, Principal[] issuers) { return null; }
        };
        context.init(new KeyManager[]{keyManager}, new TrustManager[] {new X509TrustManager() {
            @Override public void checkClientTrusted(X509Certificate[] chain, String type) throws CertificateException {
                throw new CertificateException("Client certificates are not used.");
            }
            @Override public void checkServerTrusted(X509Certificate[] chain, String type) throws CertificateException {
                if (chain == null || chain.length == 0) throw new CertificateException("Missing host certificate.");
                chain[0].checkValidity();
                try {
                    String pin = hosts.getString(uuid, null);
                    if (pin != null && !pin.equals(fingerprint(chain[0])))
                        throw new CertificateException("Device tools host certificate changed.");
                } catch (GeneralSecurityException e) { throw new CertificateException(e); }
            }
            @Override public X509Certificate[] getAcceptedIssuers() { return new X509Certificate[0]; }
        }}, null);
        SSLSocket socket = (SSLSocket) context.getSocketFactory().createSocket();
        active = socket;
        try {
            if (cancelled) throw new InterruptedIOException();
            socket.connect(new InetSocketAddress(address, PORT), renewal ? 3000 : 5000);
            socket.setSoTimeout(renewal ? 4000 : 15000);
            socket.startHandshake();
            String hash = fingerprint((X509Certificate) socket.getSession().getPeerCertificates()[0]);
            synchronized (DeviceToolsClient.class) {
                String pin = hosts.getString(uuid, null);
                if (pin == null) hosts.edit().putString(uuid, hash).apply();
                else if (!pin.equals(hash)) throw new CertificateException("Device tools host certificate changed.");
            }
            return socket;
        } catch (IOException | GeneralSecurityException | RuntimeException e) {
            socket.close();
            throw e;
        }
    }

    private static String fingerprint(X509Certificate certificate) throws GeneralSecurityException {
        return hex(MessageDigest.getInstance("SHA-256").digest(certificate.getEncoded()));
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
        if (!result.optBoolean("ok")) throw new HostRejected(result.optString("error", ""));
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
