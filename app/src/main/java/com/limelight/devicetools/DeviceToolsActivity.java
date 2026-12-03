package com.limelight.devicetools;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.view.ContextThemeWrapper;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import com.google.zxing.integration.android.IntentIntegrator;
import com.limelight.R;
import com.limelight.utils.UiHelper;

import org.json.JSONArray;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class DeviceToolsActivity extends Activity {
    public static final String HOST = "device-tools-host";
    private static final int PICK_FILE = 41;
    private static final int SAVE_FILE = 42;
    private final ExecutorService executor = Executors.newSingleThreadExecutor();
    private final List<Button> actions = new ArrayList<>();
    private DeviceToolsClient active;
    private String uuid;
    private TextView status;
    private Button upload, download;
    private File pendingDownload;
    private boolean busy;

    private interface Work<T> { T run() throws Exception; }
    private interface Done<T> { void run(T result); }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        UiHelper.setLocale(this);
        uuid = getIntent().getStringExtra(HOST);
        if (uuid == null || uuid.isEmpty()) { finish(); return; }
        if (state != null) {
            String staged = state.getString("download");
            if (staged != null && staged.matches("nnyc-download-[0-9]+[.]part"))
                pendingDownload = new File(getCacheDir(), staged);
        }
        var root = new LinearLayout(this);
        int padding = Math.round(22 * getResources().getDisplayMetrics().density);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(padding, padding, padding, padding);
        root.setBackgroundResource(R.color.nnyc_home_background);
        var title = new TextView(this);
        title.setText(R.string.nnyc_device_tools);
        title.setTextSize(26);
        title.setTextColor(getResources().getColor(R.color.nnyc_home_primary));
        root.addView(title);
        status = new TextView(this);
        status.setTextColor(getResources().getColor(R.color.nnyc_home_secondary));
        status.setPadding(0, padding / 2, 0, padding / 2);
        root.addView(status);

        addButton(root, R.string.nnyc_tools_scan, () -> new IntentIntegrator(this)
                .setDesiredBarcodeFormats(IntentIntegrator.QR_CODE).setOrientationLocked(false)
                .setBeepEnabled(false).setPrompt(getString(R.string.nnyc_tools_scan)).initiateScan());
        addButton(root, R.string.nnyc_tools_paste, this::pasteInvite);
        upload = addButton(root, R.string.nnyc_tools_upload, () -> pickFile(Intent.ACTION_OPEN_DOCUMENT, PICK_FILE, null));
        download = addButton(root, R.string.nnyc_tools_download, this::listFiles);
        addButton(root, R.string.nnyc_settings_back, this::finish);
        var scroll = new ScrollView(this);
        scroll.addView(root);
        setContentView(scroll);
        UiHelper.notifyNewRootView(this);
        UiHelper.styleDeviceBars(this);
        updateButtons();
        status.setText(DeviceToolsClient.load(this, uuid) == null ? R.string.nnyc_tools_authorize_hint : R.string.nnyc_tools_folder_hint);
    }

    private Button addButton(LinearLayout root, int label, Runnable action) {
        var button = new Button(new ContextThemeWrapper(this, R.style.NnycHomeButton));
        button.setText(label);
        button.setOnClickListener(view -> {
            try { action.run(); }
            catch (android.content.ActivityNotFoundException | SecurityException e) {
                status.setText(R.string.nnyc_tools_action_unavailable);
            }
        });
        root.addView(button, new LinearLayout.LayoutParams(-1, -2));
        actions.add(button);
        return button;
    }

    private void pasteInvite() {
        var input = new EditText(this);
        input.setSingleLine(true);
        input.setHint(R.string.nnyc_tools_paste);
        new AlertDialog.Builder(this, R.style.NnycPickerTheme).setTitle(R.string.nnyc_tools_paste).setView(input)
                .setNegativeButton(android.R.string.cancel, null)
                .setPositiveButton(android.R.string.ok, (dialog, which) -> claim(input.getText().toString())).show();
    }

    private void claim(String invite) {
        try {
            DeviceToolsClient client = DeviceToolsClient.fromInvite(invite);
            run(client, () -> { client.claim(getApplicationContext(), uuid); return null; },
                    unused -> status.setText(R.string.nnyc_tools_folder_hint));
        } catch (IOException e) { status.setText(R.string.nnyc_tools_invalid); }
    }

    private void updateButtons() {
        boolean authorized = DeviceToolsClient.load(this, uuid) != null;
        for (Button button : actions) button.setEnabled(!busy);
        if (busy) actions.get(actions.size() - 1).setEnabled(true);
        upload.setEnabled(!busy && authorized);
        download.setEnabled(!busy && authorized);
    }

    private <T> void run(DeviceToolsClient client, Work<T> work, Done<T> done) {
        if (busy || isFinishing()) {
            if (client != null) client.close();
            return;
        }
        active = client;
        busy = true;
        updateButtons();
        status.setText(R.string.nnyc_tools_working);
        executor.execute(() -> {
            try {
                T result = work.run();
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) {
                        if (result instanceof File file) file.delete();
                        return;
                    }
                    finishWork();
                    done.run(result);
                });
            } catch (Exception e) {
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    finishWork();
                    status.setText(getString(R.string.nnyc_tools_failed,
                            e.getMessage() == null ? "" : e.getMessage()));
                });
            } finally { if (client != null) client.close(); }
        });
    }

    private void finishWork() {
        busy = false;
        active = null;
        updateButtons();
    }

    private void pickFile(String action, int request, String name) {
        Intent chooser = new Intent(action).addCategory(Intent.CATEGORY_OPENABLE).setType(
                name == null ? "*/*" : "application/octet-stream");
        if (name != null) chooser.putExtra(Intent.EXTRA_TITLE, name);
        startActivityForResult(chooser, request);
    }

    private void listFiles() {
        DeviceToolsClient client = DeviceToolsClient.load(this, uuid);
        if (client == null) return;
        run(client, () -> {
            JSONArray items = client.command("list").getJSONArray("files");
            String[] names = new String[items.length()];
            for (int i = 0; i < names.length; i++) names[i] = items.getJSONObject(i).getString("name");
            return names;
        }, names -> {
            status.setText(names.length == 0 ? R.string.nnyc_tools_empty : R.string.nnyc_tools_folder_hint);
            if (names.length != 0) new AlertDialog.Builder(this, R.style.NnycPickerTheme)
                    .setTitle(R.string.nnyc_tools_download).setItems(names, (dialog, item) -> downloadFile(names[item])).show();
        });
    }

    private void downloadFile(String name) {
        DeviceToolsClient client = DeviceToolsClient.load(this, uuid);
        if (client == null) return;
        run(client, () -> {
            File staged = File.createTempFile("nnyc-download-", ".part", getCacheDir());
            try { client.download(name, staged); return staged; }
            catch (Exception e) { staged.delete(); throw e; }
        }, staged -> {
            discardPendingDownload();
            pendingDownload = staged;
            status.setText(R.string.nnyc_tools_choose_save);
            try { pickFile(Intent.ACTION_CREATE_DOCUMENT, SAVE_FILE, name); }
            catch (android.content.ActivityNotFoundException | SecurityException e) {
                discardPendingDownload();
                status.setText(R.string.nnyc_tools_action_unavailable);
            }
        });
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        var scanned = IntentIntegrator.parseActivityResult(request, result, data);
        if (scanned != null) {
            if (scanned.getContents() != null) claim(scanned.getContents());
            return;
        }
        if (result != RESULT_OK || data == null || data.getData() == null) {
            if (request == SAVE_FILE) discardPendingDownload();
            return;
        }
        Uri uri = data.getData();
        if (request == PICK_FILE) uploadFile(uri);
        if (request == SAVE_FILE && pendingDownload != null) {
            File file = pendingDownload;
            pendingDownload = null;
            run(null, () -> {
                try (var in = new FileInputStream(file); var out = getContentResolver().openOutputStream(uri, "w")) {
                    DeviceToolsClient.copy(in, out, DeviceToolsClient.MAX_FILE, null);
                } finally { file.delete(); }
                return null;
            }, unused -> status.setText(R.string.nnyc_tools_completed));
        }
    }

    private void uploadFile(Uri uri) {
        DeviceToolsClient client = DeviceToolsClient.load(this, uuid);
        if (client == null) return;
        run(client, () -> {
            String name;
            try (Cursor row = getContentResolver().query(uri, new String[] {OpenableColumns.DISPLAY_NAME}, null, null, null)) {
                if (row == null || !row.moveToFirst()) throw new IOException("Missing file name.");
                name = row.getString(0);
            }
            File staged = File.createTempFile("nnyc-upload-", ".part", getCacheDir());
            try {
                MessageDigest digest = MessageDigest.getInstance("SHA-256");
                try (var in = getContentResolver().openInputStream(uri); var out = new FileOutputStream(staged)) {
                    DeviceToolsClient.copy(in, out, DeviceToolsClient.MAX_FILE, digest);
                }
                client.upload(staged, name, DeviceToolsClient.hex(digest.digest()));
            } finally { staged.delete(); }
            return null;
        }, unused -> status.setText(R.string.nnyc_tools_completed));
    }

    private void discardPendingDownload() {
        if (pendingDownload != null) {
            pendingDownload.delete();
            pendingDownload = null;
        }
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        if (pendingDownload != null) state.putString("download", pendingDownload.getName());
    }

    @Override protected void onDestroy() {
        if (active != null) active.close();
        if (!isChangingConfigurations()) discardPendingDownload();
        executor.shutdownNow();
        super.onDestroy();
    }
}
