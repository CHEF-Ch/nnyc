package com.limelight.devicetools;

import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.widget.TextView;
import com.limelight.R;
import com.limelight.utils.UiHelper;
import org.json.JSONObject;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.security.MessageDigest;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.function.Consumer;

public final class PrivacyLibraryActivity extends Activity {
    private static final int PICK_IMAGE = 1;
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private DeviceToolsClient activeClient;
    private TextView selected;
    private TextView status;
    private String uuid;
    private String address;

    private interface Request { JSONObject execute(DeviceToolsClient client) throws Exception; }

    public static Intent intent(Context context, String uuid, String address) {
        return new Intent(context, PrivacyLibraryActivity.class)
                .putExtra(DeviceToolsActivity.HOST, uuid).putExtra(DeviceToolsActivity.ADDRESS, address);
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        UiHelper.setLocale(this);
        uuid = getIntent().getStringExtra(DeviceToolsActivity.HOST);
        address = getIntent().getStringExtra(DeviceToolsActivity.ADDRESS);
        if (uuid == null || address == null) { finish(); return; }
        setContentView(R.layout.activity_privacy_library);
        UiHelper.notifyNewRootView(this);
        UiHelper.styleDeviceBars(this);
        UiHelper.applyStatusBarPadding(findViewById(R.id.nnyc_privacy_library_scroll));
        selected = findViewById(R.id.nnyc_privacy_library_selected);
        status = findViewById(R.id.nnyc_privacy_library_status);
        findViewById(R.id.nnyc_privacy_library_back).setOnClickListener(v -> finish());
        findViewById(R.id.nnyc_privacy_library_add).setOnClickListener(v -> pickImage());
        findViewById(R.id.nnyc_privacy_library_change).setOnClickListener(v ->
                runRequest(client -> client.command("privacy-list"), catalog ->
                        PrivacyScreensaverPicker.show(this, R.style.NnycPickerTheme, uuid, address, catalog, name ->
                                runRequest(client -> client.command("privacy-select", name), null))));
        runRequest(client -> client.command("privacy-list"), null);
    }

    private void pickImage() {
        var pick = new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("image/*").addCategory(Intent.CATEGORY_OPENABLE);
        pick.putExtra(Intent.EXTRA_MIME_TYPES, new String[]{"image/png", "image/jpeg"});
        try { startActivityForResult(pick, PICK_IMAGE); }
        catch (ActivityNotFoundException e) { status.setText(R.string.nnyc_tools_action_unavailable); }
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != PICK_IMAGE || result != RESULT_OK || data == null || data.getData() == null) return;
        Uri image = data.getData();
        runRequest(client -> importImage(client, image), catalog -> status.setText(R.string.nnyc_privacy_added));
    }

    private JSONObject importImage(DeviceToolsClient client, Uri image) throws Exception {
        String name;
        try (var cursor = getContentResolver().query(image, new String[]{OpenableColumns.DISPLAY_NAME}, null, null, null)) {
            if (cursor == null || !cursor.moveToFirst() || cursor.getString(0) == null) throw new IOException("Missing file name.");
            name = cursor.getString(0);
        }
        File staged = File.createTempFile("nnyc-screensaver-", ".part", getCacheDir());
        try {
            MessageDigest sha256 = MessageDigest.getInstance("SHA-256");
            try (var input = getContentResolver().openInputStream(image); var output = new FileOutputStream(staged)) {
                DeviceToolsClient.copy(input, output, DeviceToolsClient.MAX_SCREENSAVER, sha256);
            }
            return client.uploadScreensaver(staged, name, DeviceToolsClient.hex(sha256.digest()));
        } finally { staged.delete(); }
    }

    private void runRequest(Request request, Consumer<PrivacyScreensaverCatalog> done) {
        if (activeClient != null || isFinishing()) return;
        var client = new DeviceToolsClient(this, uuid, address);
        activeClient = client;
        enableActions(false);
        status.setText(R.string.nnyc_privacy_loading);
        worker.execute(() -> {
            try (client) {
                PrivacyScreensaverCatalog catalog = PrivacyScreensaverCatalog.read(request.execute(client));
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    enableActions(true);
                    selected.setText(getString(R.string.nnyc_privacy_selected, catalog.selectedLabel(this)));
                    status.setText(R.string.nnyc_privacy_image_hint);
                    if (done != null) done.accept(catalog);
                });
            } catch (Exception e) {
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    enableActions(true);
                    status.setText(PrivacyScreensaverCatalog.describeFailure(this, e));
                });
            }
        });
    }

    private void enableActions(boolean enabled) {
        if (enabled) activeClient = null;
        findViewById(R.id.nnyc_privacy_library_add).setEnabled(enabled);
        findViewById(R.id.nnyc_privacy_library_change).setEnabled(enabled);
    }

    @Override protected void onDestroy() {
        if (activeClient != null) activeClient.close();
        worker.shutdownNow();
        super.onDestroy();
    }
}
