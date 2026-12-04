package com.limelight.devicetools;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.text.format.Formatter;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.TextView;

import androidx.core.content.ContextCompat;
import com.limelight.R;
import com.limelight.utils.UiHelper;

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
    public static final String ADDRESS = "device-tools-address";
    public static final String HOST_NAME = "device-tools-host-name";
    private static final int PICK_FILE = 41;
    private static final int SAVE_FILE = 42;
    private static final int PAGE_SIZE = 40;
    private final ExecutorService executor = Executors.newSingleThreadExecutor();
    private final List<Button> actions = new ArrayList<>();
    private DeviceToolsClient active;
    private String uuid;
    private String address;
    private TextView status;
    private Button retry;
    private ProgressBar progress;
    private File pendingDownload;
    private boolean busy;
    private String lastFolder = "";
    private int lastOffset;

    private interface Work<T> { T run() throws Exception; }
    private interface Done<T> { void run(T result); }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        UiHelper.setLocale(this);
        uuid = getIntent().getStringExtra(HOST);
        address = getIntent().getStringExtra(ADDRESS);
        if (uuid == null || address == null) { finish(); return; }
        if (state != null) {
            String staged = state.getString("download");
            if (staged != null && staged.matches("nnyc-download-[0-9]+[.]part"))
                pendingDownload = new File(getCacheDir(), staged);
            String folder = state.getString("browse-folder");
            if (folder != null) lastFolder = folder;
            lastOffset = Math.max(0, state.getInt("browse-offset", 0));
        }
        setContentView(R.layout.activity_device_tools);
        UiHelper.notifyNewRootView(this);
        UiHelper.styleDeviceBars(this);
        View scroll = findViewById(R.id.nnyc_transfer_scroll);
        UiHelper.applyStatusBarPadding(scroll);
        status = findViewById(R.id.nnyc_transfer_status);
        retry = findViewById(R.id.nnyc_transfer_retry);
        progress = findViewById(R.id.nnyc_transfer_progress);
        findViewById(R.id.nnyc_transfer_back).setOnClickListener(view -> finish());

        String hostName = getIntent().getStringExtra(HOST_NAME);
        if (hostName != null && !hostName.trim().isEmpty()) {
            TextView host = findViewById(R.id.nnyc_transfer_host_name);
            host.setText(hostName);
            host.setVisibility(View.VISIBLE);
        }

        View upload = findViewById(R.id.nnyc_transfer_upload_card);
        View download = findViewById(R.id.nnyc_transfer_download_card);
        bindAction(upload, R.drawable.nnyc_ic_upload, R.string.nnyc_tools_upload,
                R.string.nnyc_transfer_upload_hint, R.string.nnyc_transfer_pick_file,
                () -> pickFile(Intent.ACTION_OPEN_DOCUMENT, PICK_FILE, null));
        bindAction(download, R.drawable.nnyc_ic_download, R.string.nnyc_tools_download,
                R.string.nnyc_transfer_download_hint, R.string.nnyc_transfer_browse, this::resumeBrowse);
        upload.setBackgroundResource(R.drawable.nnyc_device_hero);
        download.setBackgroundResource(R.drawable.nnyc_device_card);
        Button send = upload.findViewById(R.id.nnyc_transfer_action_button);
        send.setBackgroundResource(R.drawable.nnyc_primary_action);
        send.setTextColor(ContextCompat.getColorStateList(this, R.color.nnyc_home_button_text));
        scroll.addOnLayoutChangeListener((view, left, top, right, bottom, oldLeft, oldTop, oldRight, oldBottom) -> {
            int width = right - left;
            if (width > 0 && width != oldRight - oldLeft) layoutActions(upload, download, width);
        });

        CharSequence previousStatus = state == null ? null : state.getCharSequence("transfer-status");
        if (previousStatus == null) status.setText(R.string.nnyc_tools_folder_hint);
        else status.setText(previousStatus);
        updateButtons();
    }

    private void layoutActions(View upload, View download, int windowWidth) {
        float density = getResources().getDisplayMetrics().density;
        int match = ViewGroup.LayoutParams.MATCH_PARENT;
        int maximumWidth = Math.round(1024 * density);
        View content = findViewById(R.id.nnyc_transfer_content);
        ViewGroup.LayoutParams layout = content.getLayoutParams();
        int contentWidth = windowWidth > maximumWidth ? maximumWidth : match;
        if (layout.width != contentWidth) {
            layout.width = contentWidth;
            content.setLayoutParams(layout);
        }

        boolean wide = windowWidth >= Math.round(720 * density);
        int wrap = ViewGroup.LayoutParams.WRAP_CONTENT;
        LinearLayout cards = findViewById(R.id.nnyc_transfer_actions);
        cards.setOrientation(wide ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);
        upload.setLayoutParams(wide ? new LinearLayout.LayoutParams(0, match, 1)
                : new LinearLayout.LayoutParams(match, wrap));
        LinearLayout.LayoutParams downloadLayout = wide ? new LinearLayout.LayoutParams(0, match, 1)
                : new LinearLayout.LayoutParams(match, wrap);
        int gap = Math.round(14 * density);
        if (wide) downloadLayout.setMarginStart(gap);
        else downloadLayout.topMargin = gap;
        download.setLayoutParams(downloadLayout);
    }

    private void bindAction(View card, int icon, int title, int hint, int label, Runnable action) {
        ((ImageView) card.findViewById(R.id.nnyc_transfer_icon)).setImageResource(icon);
        ((TextView) card.findViewById(R.id.nnyc_transfer_action_title)).setText(title);
        ((TextView) card.findViewById(R.id.nnyc_transfer_action_hint)).setText(hint);
        Button button = card.findViewById(R.id.nnyc_transfer_action_button);
        button.setText(label);
        button.setOnClickListener(view -> {
            try { action.run(); }
            catch (android.content.ActivityNotFoundException | SecurityException e) {
                status.setText(R.string.nnyc_tools_action_unavailable);
            }
        });
        actions.add(button);
    }

    private void updateButtons() {
        for (Button button : actions) {
            button.setEnabled(!busy);
            button.setAlpha(busy ? 0.65f : 1f);
        }
        progress.setVisibility(busy ? View.VISIBLE : View.GONE);
    }

    private <T> void run(DeviceToolsClient client, int workingMessage, Work<T> work, Done<T> done) {
        run(client, workingMessage, work, done, null);
    }

    private <T> void run(DeviceToolsClient client, int workingMessage, Work<T> work, Done<T> done, Runnable retryOperation) {
        if (busy || isFinishing()) {
            if (client != null) client.close();
            return;
        }
        active = client;
        busy = true;
        updateButtons();
        status.setText(workingMessage);
        retry.setVisibility(View.GONE);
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
                    status.setText(DeviceToolsClient.describeFailure(this, e));
                    if (retryOperation != null) {
                        retry.setOnClickListener(view -> retryOperation.run());
                        retry.setVisibility(View.VISIBLE);
                    }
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

    private void resumeBrowse() {
        loadFolder(lastFolder, lastOffset);
    }

    private void loadFolder(String folder, int offset) {
        final String target = folder;
        final int page = offset;
        var client = new DeviceToolsClient(this, uuid, address);
        run(client, R.string.nnyc_transfer_listing, () -> client.list(target, page), listing -> {
            lastFolder = target;
            lastOffset = page;
            showFolder(target, page, listing);
        }, () -> loadFolder(target, page));
    }

    private void showFolder(String folder, int offset, DeviceToolsClient.Listing listing) {
        List<String> labels = new ArrayList<>();
        List<Runnable> actions = new ArrayList<>();
        boolean empty = listing.entries.length == 0 && offset == 0 && listing.nextOffset <= 0;
        status.setText(empty ? getString(folder.isEmpty() ? R.string.nnyc_tools_empty
                : R.string.nnyc_tools_empty_folder) : folderTitle(folder));
        if (!folder.isEmpty()) {
            labels.add(getString(R.string.nnyc_transfer_parent));
            actions.add(() -> loadFolder(parentFolder(folder), 0));
        }
        for (DeviceToolsClient.Entry entry : listing.entries) {
            if (entry.directory) {
                String child = folder.isEmpty() ? entry.name : folder + "/" + entry.name;
                labels.add(getString(R.string.nnyc_transfer_folder_entry, entry.name));
                actions.add(() -> loadFolder(child, 0));
            } else {
                labels.add(getString(R.string.nnyc_transfer_file_size, entry.name,
                        Formatter.formatShortFileSize(this, entry.size)));
                actions.add(() -> downloadFile(folder, entry.name));
            }
        }
        if (offset > 0) {
            final int previous = Math.max(0, offset - PAGE_SIZE);
            labels.add(getString(R.string.nnyc_transfer_previous_page));
            actions.add(() -> loadFolder(folder, previous));
        }
        if (listing.nextOffset > 0) {
            final int next = listing.nextOffset;
            labels.add(getString(R.string.nnyc_transfer_next_page));
            actions.add(() -> loadFolder(folder, next));
        }
        if (labels.isEmpty()) return;
        new AlertDialog.Builder(this, R.style.NnycPickerTheme)
                .setTitle(folderTitle(folder))
                .setItems(labels.toArray(new String[0]), (dialog, index) -> actions.get(index).run())
                .setNegativeButton(R.string.nnyc_tools_browse_close, null)
                .show();
    }

    private String folderTitle(String folder) {
        return folder.isEmpty() ? getString(R.string.nnyc_tools_root_path) : "/" + folder;
    }

    private static String parentFolder(String folder) {
        int slash = folder.lastIndexOf('/');
        return slash < 0 ? "" : folder.substring(0, slash);
    }

    private void downloadFile(String folder, String name) {
        var client = new DeviceToolsClient(this, uuid, address);
        run(client, R.string.nnyc_transfer_receiving, () -> {
            File staged = File.createTempFile("nnyc-download-", ".part", getCacheDir());
            try {
                if (folder.isEmpty()) client.download(name, staged);
                else client.downloadNested(folder, name, staged);
                return staged;
            } catch (Exception e) { staged.delete(); throw e; }
        }, staged -> {
            discardPendingDownload();
            pendingDownload = staged;
            status.setText(R.string.nnyc_tools_choose_save);
            try { pickFile(Intent.ACTION_CREATE_DOCUMENT, SAVE_FILE, name); }
            catch (android.content.ActivityNotFoundException | SecurityException e) {
                discardPendingDownload();
                status.setText(R.string.nnyc_tools_action_unavailable);
            }
        }, () -> downloadFile(folder, name));
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (result != RESULT_OK || data == null || data.getData() == null) {
            if (request == SAVE_FILE) {
                discardPendingDownload();
                status.setText(R.string.nnyc_tools_folder_hint);
            }
            return;
        }
        Uri uri = data.getData();
        if (request == PICK_FILE) uploadFile(uri);
        if (request == SAVE_FILE && pendingDownload != null) {
            File file = pendingDownload;
            pendingDownload = null;
            run(null, R.string.nnyc_transfer_saving, () -> {
                try (var in = new FileInputStream(file); var out = getContentResolver().openOutputStream(uri, "w")) {
                    DeviceToolsClient.copy(in, out, DeviceToolsClient.MAX_FILE, null);
                } finally { file.delete(); }
                return null;
            }, unused -> status.setText(R.string.nnyc_tools_completed));
        }
    }

    private void uploadFile(Uri uri) {
        var client = new DeviceToolsClient(this, uuid, address);
        run(client, R.string.nnyc_transfer_sending, () -> {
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
        }, unused -> status.setText(R.string.nnyc_tools_completed), () -> uploadFile(uri));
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
        state.putString("browse-folder", lastFolder);
        state.putInt("browse-offset", lastOffset);
        if (!busy && status != null) state.putCharSequence("transfer-status", status.getText());
    }

    @Override protected void onDestroy() {
        if (active != null) active.close();
        if (!isChangingConfigurations()) discardPendingDownload();
        executor.shutdownNow();
        super.onDestroy();
    }
}
