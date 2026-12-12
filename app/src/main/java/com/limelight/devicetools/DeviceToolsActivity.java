package com.limelight.devicetools;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.res.ColorStateList;
import android.database.Cursor;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.text.format.Formatter;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.BaseAdapter;
import android.widget.Button;
import android.widget.HorizontalScrollView;
import android.widget.ImageButton;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.ProgressBar;
import android.widget.TextView;

import androidx.core.content.ContextCompat;
import com.limelight.R;
import com.limelight.utils.UiHelper;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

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
    private static final int TAB_FILES = 0;
    private static final int TAB_HISTORY = 1;
    private static final String HISTORY_STORE = "nnyc-device-tools-history";
    private static final int HISTORY_LIMIT = 30;

    private static final class HistoryEntry {
        final String name;
        final boolean upload;

        HistoryEntry(String name, boolean upload) {
            this.name = name;
            this.upload = upload;
        }
    }

    private final ExecutorService executor = Executors.newSingleThreadExecutor();
    private final List<String> navigation = new ArrayList<>();
    private final List<DeviceToolsClient.Entry> entries = new ArrayList<>();
    private final List<HistoryEntry> historyEntries = new ArrayList<>();

    private DeviceToolsClient active;
    private String uuid;
    private String address;
    private String folder = "";
    private int nextOffset = -1;
    private int tab = TAB_FILES;
    private boolean busy;
    private boolean listLoaded;
    private boolean footerAttached;
    private boolean compactLayout;
    private int lastLayoutWidth;
    private File pendingDownload;
    private String pendingDownloadName;
    private Runnable pendingRetry;
    private Runnable retryAction;
    private Uri pendingUploadUri;
    private Uri pendingSaveUri;

    private LinearLayout content;
    private LinearLayout body;
    private LinearLayout sidebar;
    private LinearLayout main;
    private LinearLayout filesPane;
    private LinearLayout historyPane;
    private LinearLayout toolbar;
    private LinearLayout toolbarActions;
    private View divider;
    private View toolbarSpace;
    private HorizontalScrollView pathScroll;
    private LinearLayout path;
    private Button sectionFiles;
    private Button sectionHistory;
    private Button upload;
    private Button retry;
    private ImageButton back;
    private ImageButton up;
    private ImageButton refresh;
    private ListView list;
    private ListView historyList;
    private TextView status;
    private TextView count;
    private TextView emptyText;
    private TextView historyEmpty;
    private View empty;
    private View feedback;
    private View feedbackIcon;
    private ProgressBar progress;
    private ProgressBar listProgress;
    private FileAdapter adapter;
    private HistoryAdapter historyAdapter;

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
            String stagedName = state.getString("download-name");
            if (staged != null && staged.matches("nnyc-download-[0-9]+[.]part") && stagedName != null) {
                File file = new File(getCacheDir(), staged);
                if (file.isFile()) {
                    pendingDownload = file;
                    pendingDownloadName = stagedName;
                }
            }
        }
        setContentView(R.layout.activity_device_tools);
        UiHelper.notifyNewRootView(this);
        UiHelper.styleDeviceBars(this);

        content = findViewById(R.id.nnyc_transfer_content);
        body = findViewById(R.id.nnyc_transfer_body);
        sidebar = findViewById(R.id.nnyc_transfer_sidebar);
        main = findViewById(R.id.nnyc_transfer_main);
        filesPane = findViewById(R.id.nnyc_transfer_files_pane);
        historyPane = findViewById(R.id.nnyc_transfer_history_pane);
        toolbar = findViewById(R.id.nnyc_transfer_toolbar);
        toolbarActions = findViewById(R.id.nnyc_transfer_toolbar_actions);
        toolbarSpace = findViewById(R.id.nnyc_transfer_toolbar_space);
        divider = findViewById(R.id.nnyc_transfer_divider);
        pathScroll = findViewById(R.id.nnyc_transfer_path_scroll);
        path = findViewById(R.id.nnyc_transfer_path);
        sectionFiles = findViewById(R.id.nnyc_transfer_section_files);
        sectionHistory = findViewById(R.id.nnyc_transfer_section_history);
        upload = findViewById(R.id.nnyc_transfer_upload);
        retry = findViewById(R.id.nnyc_transfer_retry);
        back = findViewById(R.id.nnyc_transfer_back);
        up = findViewById(R.id.nnyc_transfer_up);
        refresh = findViewById(R.id.nnyc_transfer_refresh);
        list = findViewById(R.id.nnyc_transfer_list);
        historyList = findViewById(R.id.nnyc_transfer_history);
        status = findViewById(R.id.nnyc_transfer_status);
        count = findViewById(R.id.nnyc_transfer_count);
        empty = findViewById(R.id.nnyc_transfer_empty);
        emptyText = findViewById(R.id.nnyc_transfer_empty_text);
        historyEmpty = findViewById(R.id.nnyc_transfer_history_empty);
        feedback = findViewById(R.id.nnyc_transfer_feedback);
        feedbackIcon = findViewById(R.id.nnyc_transfer_feedback_icon);
        progress = findViewById(R.id.nnyc_transfer_progress);
        listProgress = findViewById(R.id.nnyc_transfer_list_progress);

        UiHelper.applyStatusBarPadding(content);
        body.setClipToOutline(true);

        findViewById(R.id.nnyc_transfer_exit).setOnClickListener(view -> finish());
        back.setOnClickListener(view -> goBack());
        up.setOnClickListener(view -> goUp());
        refresh.setOnClickListener(view -> refresh());
        upload.setOnClickListener(view -> {
            try { pickFile(Intent.ACTION_OPEN_DOCUMENT, PICK_FILE, null); }
            catch (android.content.ActivityNotFoundException | SecurityException e) {
                setFeedback(getString(R.string.nnyc_tools_action_unavailable), false, true, null);
            }
        });
        sectionFiles.setOnClickListener(view -> selectTab(TAB_FILES, true));
        sectionHistory.setOnClickListener(view -> selectTab(TAB_HISTORY, false));
        retry.setOnClickListener(view -> {
            Runnable action = pendingRetry;
            if (!busy && action != null) action.run();
        });

        tintStartDrawable(sectionFiles, R.color.nnyc_home_action);
        tintStartDrawable(sectionHistory, R.color.nnyc_home_action);
        tintStartDrawable(upload, R.color.nnyc_home_button_ink);

        String hostName = getIntent().getStringExtra(HOST_NAME);
        TextView host = findViewById(R.id.nnyc_transfer_host_name);
        if (hostName != null && !hostName.trim().isEmpty()) {
            host.setText(getString(R.string.nnyc_transfer_host_share, hostName.trim()));
        }
        else {
            host.setText(R.string.nnyc_transfer_pc_share);
        }

        adapter = new FileAdapter();
        list.setAdapter(adapter);
        historyAdapter = new HistoryAdapter();
        historyList.setAdapter(historyAdapter);

        findViewById(R.id.nnyc_transfer_root).addOnLayoutChangeListener((view, left, top, right, bottom, oldLeft, oldTop, oldRight, oldBottom) -> {
            int width = right - left;
            if (width > 0 && width != lastLayoutWidth) {
                lastLayoutWidth = width;
                layoutWindow(width);
            }
        });

        renderHistory();
        selectTab(TAB_FILES, true);
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private void layoutWindow(int windowWidth) {
        int maximumWidth = dp(1024);
        ViewGroup.LayoutParams layout = content.getLayoutParams();
        int width = windowWidth > maximumWidth ? maximumWidth : ViewGroup.LayoutParams.MATCH_PARENT;
        if (layout.width != width) {
            layout.width = width;
            content.setLayoutParams(layout);
        }

        boolean compact = windowWidth < dp(720);
        compactLayout = compact;
        body.setOrientation(compact ? LinearLayout.VERTICAL : LinearLayout.HORIZONTAL);
        sidebar.setOrientation(compact ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);

        LinearLayout.LayoutParams sidebarLayout = compact
                ? new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
                        ViewGroup.LayoutParams.WRAP_CONTENT)
                : new LinearLayout.LayoutParams(dp(176), ViewGroup.LayoutParams.MATCH_PARENT);
        if (compact) sidebarLayout.setMarginStart(0);
        sidebar.setLayoutParams(sidebarLayout);
        main.setLayoutParams(compact
                ? new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1)
                : new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1));
        sidebar.setPadding(dp(10), dp(8), dp(10), dp(8));

        LinearLayout.LayoutParams dividerLayout = compact
                ? new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(1))
                : new LinearLayout.LayoutParams(dp(1), ViewGroup.LayoutParams.MATCH_PARENT);
        divider.setLayoutParams(dividerLayout);

        int gap = dp(6);
        for (Button section : new Button[] {sectionFiles, sectionHistory}) {
            LinearLayout.LayoutParams sectionLayout = compact
                    ? new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1)
                    : new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
                            ViewGroup.LayoutParams.WRAP_CONTENT);
            sectionLayout.setMarginEnd(compact ? gap : 0);
            sectionLayout.topMargin = compact ? 0 : gap;
            section.setLayoutParams(sectionLayout);
            section.setGravity(compact ? Gravity.CENTER : Gravity.START | Gravity.CENTER_VERTICAL);
        }

        layoutToolbar(compact);
    }

    private void layoutToolbar(boolean compact) {
        toolbar.removeAllViews();
        toolbarActions.removeAllViews();
        toolbar.setOrientation(compact ? LinearLayout.VERTICAL : LinearLayout.HORIZONTAL);
        toolbarActions.setOrientation(LinearLayout.HORIZONTAL);

        LinearLayout.LayoutParams pathLayout = compact
                ? new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
                        ViewGroup.LayoutParams.WRAP_CONTENT)
                : new LinearLayout.LayoutParams(0, dp(48), 1);
        pathLayout.bottomMargin = compact ? dp(4) : 0;
        pathLayout.setMarginStart(compact ? 0 : dp(6));
        pathLayout.setMarginEnd(compact ? 0 : dp(6));

        if (compact) {
            toolbar.addView(pathScroll, pathLayout);
            toolbar.addView(toolbarActions, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
            toolbarActions.addView(back, new LinearLayout.LayoutParams(dp(48), dp(48)));
            toolbarActions.addView(up, actionParams());
            toolbarActions.addView(refresh, actionParams());
            toolbarActions.addView(toolbarSpace, new LinearLayout.LayoutParams(0, 1, 1));
            toolbarActions.addView(upload, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        }
        else {
            toolbar.addView(back, new LinearLayout.LayoutParams(dp(48), dp(48)));
            toolbar.addView(up, actionParams());
            toolbar.addView(pathScroll, pathLayout);
            toolbar.addView(refresh, actionParams());
            LinearLayout.LayoutParams uploadLayout = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            uploadLayout.setMarginStart(dp(6));
            toolbar.addView(upload, uploadLayout);
        }
    }

    private LinearLayout.LayoutParams actionParams() {
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(dp(48), dp(48));
        params.setMarginStart(dp(6));
        return params;
    }

    private void tintStartDrawable(Button button, int color) {
        Drawable[] drawables = button.getCompoundDrawablesRelative();
        if (drawables[0] != null) {
            drawables[0].setTint(ContextCompat.getColor(this, color));
        }
    }

    private void selectTab(int which, boolean resetRoot) {
        if (busy) return;
        tab = which;
        boolean files = which == TAB_FILES;
        filesPane.setVisibility(files ? View.VISIBLE : View.GONE);
        historyPane.setVisibility(files ? View.GONE : View.VISIBLE);
        updateSections();
        if (files) {
            if (resetRoot) openRoot();
            else updateListState();
        }
        else {
            renderHistory();
        }
    }

    private void updateSections() {
        boolean files = tab == TAB_FILES;
        sectionFiles.setActivated(files);
        sectionHistory.setActivated(!files);
        sectionFiles.setTextColor(ContextCompat.getColor(this,
                files ? R.color.nnyc_home_primary : R.color.nnyc_home_secondary));
        sectionHistory.setTextColor(ContextCompat.getColor(this,
                files ? R.color.nnyc_home_secondary : R.color.nnyc_home_primary));
    }

    private void openRoot() {
        if (busy) return;
        navigation.clear();
        folder = "";
        nextOffset = -1;
        listLoaded = false;
        entries.clear();
        adapter.notifyDataSetChanged();
        renderPath();
        updateListState();
        load("", 0, false, false, null);
    }

    private void navigateTo(String target) {
        if (busy || target.equals(folder)) return;
        navigation.add(folder);
        folder = target;
        nextOffset = -1;
        listLoaded = false;
        entries.clear();
        adapter.notifyDataSetChanged();
        renderPath();
        updateListState();
        load(folder, 0, false, false, null);
    }

    private void goBack() {
        if (busy || navigation.isEmpty()) return;
        folder = navigation.remove(navigation.size() - 1);
        nextOffset = -1;
        listLoaded = false;
        entries.clear();
        adapter.notifyDataSetChanged();
        renderPath();
        updateListState();
        load(folder, 0, false, false, null);
    }

    private void goUp() {
        if (busy || folder.isEmpty()) return;
        navigateTo(parentFolder(folder));
    }

    private void refresh() {
        if (busy) return;
        listLoaded = false;
        load(folder, 0, false, true, null);
    }

    private void loadMore() {
        if (busy || nextOffset <= 0) return;
        load(folder, nextOffset, true, false, null);
    }

    private void load(String target, int offset, boolean append, boolean refreshed, String successMessage) {
        final boolean appendPage = append;
        var client = new DeviceToolsClient(this, uuid, address);
        CharSequence working = getString(appendPage ? R.string.nnyc_transfer_loading_more
                : R.string.nnyc_transfer_listing);
        run(client, working, () -> client.list(target, offset), listing -> {
            if (appendPage && target.equals(folder)) {
                entries.addAll(List.of(listing.entries));
            }
            else {
                entries.clear();
                entries.addAll(List.of(listing.entries));
            }
            nextOffset = listing.nextOffset;
            listLoaded = true;
            renderPath();
            updateListState();
            adapter.notifyDataSetChanged();
            if (successMessage != null) setFeedback(successMessage, false, false, null);
            else if (refreshed) setFeedback(getString(R.string.nnyc_transfer_refreshed), false, false, null);
            else setFeedback(null, false, false, null);
        }, null, () -> load(target, offset, appendPage, refreshed, successMessage));
    }

    private void renderPath() {
        path.removeAllViews();
        addCrumb(getString(R.string.nnyc_tools_root_path), "", true);
        if (folder.isEmpty()) return;
        String target = "";
        String[] parts = folder.split("/");
        for (String part : parts) {
            if (part.isEmpty()) continue;
            target = target.isEmpty() ? part : target + "/" + part;
            addChevron();
            addCrumb(part, target, false);
        }
    }

    private void addCrumb(String label, String target, boolean root) {
        Button crumb = new Button(this);
        crumb.setText(label);
        crumb.setAllCaps(false);
        crumb.setTextSize(14);
        crumb.setMinHeight(dp(48));
        crumb.setMinimumHeight(dp(48));
        crumb.setMinWidth(0);
        crumb.setMinimumWidth(0);
        crumb.setPadding(dp(8), 0, dp(8), 0);
        crumb.setBackgroundResource(R.drawable.nnyc_transfer_crumb);
        crumb.setSingleLine(true);
        boolean current = root ? folder.isEmpty() : target.equals(folder);
        crumb.setTextColor(ContextCompat.getColor(this,
                current ? R.color.nnyc_home_primary : R.color.nnyc_home_secondary));
        if (current) crumb.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        if (root) crumb.setOnClickListener(view -> openRoot());
        else crumb.setOnClickListener(view -> navigateTo(target));
        path.addView(crumb, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
    }

    private void addChevron() {
        ImageView chevron = new ImageView(this);
        chevron.setImageResource(R.drawable.nnyc_ic_chevron);
        chevron.setImageTintList(ColorStateList.valueOf(
                ContextCompat.getColor(this, R.color.nnyc_home_secondary)));
        chevron.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        path.addView(chevron, new LinearLayout.LayoutParams(dp(16), dp(16)));
    }

    private static String parentFolder(String target) {
        int slash = target.lastIndexOf('/');
        return slash < 0 ? "" : target.substring(0, slash);
    }

    private void updateListState() {
        boolean files = tab == TAB_FILES;
        boolean emptyFolder = files && listLoaded && entries.isEmpty() && !busy;
        empty.setVisibility(emptyFolder ? View.VISIBLE : View.GONE);
        emptyText.setText(folder.isEmpty() ? R.string.nnyc_tools_empty
                : R.string.nnyc_tools_empty_folder);
        listProgress.setVisibility(files && busy && entries.isEmpty()
                ? View.VISIBLE : View.GONE);
        if (files) count.setText(getString(R.string.nnyc_transfer_items, entries.size()));
        else count.setText(getString(R.string.nnyc_transfer_records, historyEntries.size()));
    }

    private void updateControls() {
        boolean idle = !busy;
        boolean canBack = idle && !navigation.isEmpty();
        boolean canUp = idle && !folder.isEmpty();
        back.setEnabled(canBack);
        back.setAlpha(canBack ? 1f : 0.4f);
        up.setEnabled(canUp);
        up.setAlpha(canUp ? 1f : 0.4f);
        refresh.setEnabled(idle);
        refresh.setAlpha(idle ? 1f : 0.5f);
        upload.setEnabled(idle);
        upload.setAlpha(idle ? 1f : 0.6f);
        sectionFiles.setEnabled(idle);
        sectionHistory.setEnabled(idle);
        retry.setEnabled(idle);
        if (adapter != null) adapter.notifyDataSetChanged();
        updateListState();
    }

    private void setFeedback(CharSequence message, boolean working, boolean failed, Runnable retryOperation) {
        pendingRetry = retryOperation;
        if (message == null || message.length() == 0) {
            feedback.setVisibility(View.GONE);
            progress.setVisibility(View.GONE);
            retry.setVisibility(View.GONE);
            return;
        }
        feedback.setVisibility(View.VISIBLE);
        status.setText(message);
        int color = ContextCompat.getColor(this, failed ? R.color.nnyc_home_attention
                : R.color.nnyc_home_action);
        status.setTextColor(color);
        progress.setVisibility(working ? View.VISIBLE : View.GONE);
        feedbackIcon.setVisibility(working ? View.GONE : View.VISIBLE);
        ImageView icon = (ImageView) feedbackIcon;
        icon.setImageResource(failed ? R.drawable.nnyc_ic_alert : R.drawable.nnyc_ic_check);
        icon.setImageTintList(ColorStateList.valueOf(color));
        retry.setVisibility(retryOperation == null ? View.GONE : View.VISIBLE);
        retry.setEnabled(!busy);
    }

    private <T> void run(DeviceToolsClient client, CharSequence workingMessage, Work<T> work,
                         Done<T> done, String itemName, Runnable retryOperation) {
        if (busy || isFinishing()) {
            if (client != null) client.close();
            return;
        }
        active = client;
        busy = true;
        updateControls();
        setFeedback(workingMessage, true, false, null);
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
                    runPendingPickerResults();
                });
            }
            catch (Exception e) {
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    finishWork();
                    String problem = DeviceToolsClient.describeFailure(this, e);
                    CharSequence message = itemName == null ? problem
                            : getString(R.string.nnyc_transfer_failed_name, itemName, problem);
                    setFeedback(message, false, true, retryOperation);
                    runPendingPickerResults();
                });
            }
            finally { if (client != null) client.close(); }
        });
    }

    private void finishWork() {
        busy = false;
        active = null;
        updateControls();
    }

    private void pickFile(String action, int request, String name) {
        Intent chooser = new Intent(action).addCategory(Intent.CATEGORY_OPENABLE).setType(
                name == null ? "*/*" : "application/octet-stream");
        if (name != null) chooser.putExtra(Intent.EXTRA_TITLE, name);
        startActivityForResult(chooser, request);
    }

    private void downloadFile(String sourceFolder, String name) {
        var client = new DeviceToolsClient(this, uuid, address);
        run(client, getString(R.string.nnyc_transfer_downloading_name, name), () -> {
            File staged = File.createTempFile("nnyc-download-", ".part", getCacheDir());
            try {
                if (sourceFolder.isEmpty()) client.download(name, staged);
                else client.downloadNested(sourceFolder, name, staged);
                return staged;
            }
            catch (Exception e) { staged.delete(); throw e; }
        }, staged -> {
            discardPendingDownload();
            pendingDownload = staged;
            pendingDownloadName = name;
            setFeedback(getString(R.string.nnyc_tools_choose_save), false, false, null);
            openSavePicker(name);
        }, name, () -> downloadFile(sourceFolder, name));
    }

    private void openSavePicker(String name) {
        try { pickFile(Intent.ACTION_CREATE_DOCUMENT, SAVE_FILE, name); }
        catch (android.content.ActivityNotFoundException | SecurityException e) {
            discardPendingDownload();
            setFeedback(getString(R.string.nnyc_tools_action_unavailable), false, true, null);
        }
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request == SAVE_FILE) {
            if (result != RESULT_OK || data == null || data.getData() == null) {
                pendingSaveUri = null;
                discardPendingDownload();
                setFeedback(getString(R.string.nnyc_tools_picker_cancelled), false, false, null);
                return;
            }
            pendingSaveUri = data.getData();
            runPendingPickerResults();
            return;
        }
        if (request == PICK_FILE) {
            if (result != RESULT_OK || data == null || data.getData() == null) {
                pendingUploadUri = null;
                setFeedback(getString(R.string.nnyc_tools_picker_cancelled), false, false, null);
                return;
            }
            pendingUploadUri = data.getData();
            runPendingPickerResults();
        }
    }

    /** Runs a picker result that arrived while the activity was still busy after recreation. */
    private void runPendingPickerResults() {
        if (busy || isFinishing() || isDestroyed()) return;
        if (pendingUploadUri != null) {
            Uri uri = pendingUploadUri;
            pendingUploadUri = null;
            uploadFile(uri);
            return;
        }
        if (pendingSaveUri != null) {
            Uri uri = pendingSaveUri;
            pendingSaveUri = null;
            if (pendingDownload == null) {
                setFeedback(getString(R.string.nnyc_tools_file_access), false, true, null);
                return;
            }
            saveDownload(uri);
        }
    }

    private void saveDownload(Uri uri) {
        final File staged = pendingDownload;
        final String name = pendingDownloadName == null ? "" : pendingDownloadName;
        if (staged == null) return;
        run(null, getString(R.string.nnyc_transfer_saving_name, name), () -> {
            try (var in = new FileInputStream(staged);
                 var out = getContentResolver().openOutputStream(uri, "w")) {
                DeviceToolsClient.copy(in, out, DeviceToolsClient.MAX_FILE, null);
            }
            return null;
        }, unused -> {
            discardPendingDownload();
            recordTransfer(name, false);
            setFeedback(getString(R.string.nnyc_transfer_saved_name, name), false, false, null);
            updateListState();
        }, name, () -> {
            if (pendingDownload == staged) openSavePicker(name);
        });
    }

    private void uploadFile(Uri uri) {
        String name = displayName(uri);
        if (name == null) {
            setFeedback(getString(R.string.nnyc_tools_file_access), false, true, null);
            return;
        }
        var client = new DeviceToolsClient(this, uuid, address);
        run(client, getString(R.string.nnyc_transfer_uploading_name, name), () -> {
            File staged = File.createTempFile("nnyc-upload-", ".part", getCacheDir());
            try {
                MessageDigest digest = MessageDigest.getInstance("SHA-256");
                try (var in = getContentResolver().openInputStream(uri);
                     var out = new FileOutputStream(staged)) {
                    DeviceToolsClient.copy(in, out, DeviceToolsClient.MAX_FILE, digest);
                }
                // Uploads always land in the Windows share root, not the folder being browsed.
                client.upload(staged, name, DeviceToolsClient.hex(digest.digest()));
            }
            finally { staged.delete(); }
            return null;
        }, unused -> {
            recordTransfer(name, true);
            if (folder.isEmpty() && tab == TAB_FILES) {
                load("", 0, false, false,
                        getString(R.string.nnyc_transfer_uploaded_name, name));
            }
            else {
                setFeedback(getString(R.string.nnyc_transfer_uploaded_name, name),
                        false, false, null);
            }
        }, name, () -> uploadFile(uri));
    }

    private String displayName(Uri uri) {
        try (Cursor row = getContentResolver().query(uri,
                new String[] {OpenableColumns.DISPLAY_NAME}, null, null, null)) {
            if (row != null && row.moveToFirst()) {
                String name = row.getString(0);
                if (name != null && !name.trim().isEmpty()) return name;
            }
        }
        catch (RuntimeException ignored) {}
        return null;
    }

    private void discardPendingDownload() {
        if (pendingDownload != null) pendingDownload.delete();
        pendingDownload = null;
        pendingDownloadName = null;
    }

    private String historyKey() {
        return "history:" + uuid;
    }

    private void recordTransfer(String name, boolean upload) {
        if (name == null || name.isEmpty()) return;
        SharedPreferences preferences = getSharedPreferences(HISTORY_STORE, MODE_PRIVATE);
        JSONArray next = new JSONArray();
        try {
            next.put(new JSONObject().put("name", name).put("upload", upload)
                    .put("time", System.currentTimeMillis()));
            JSONArray previous = new JSONArray(preferences.getString(historyKey(), "[]"));
            for (int i = 0; i < previous.length() && next.length() < HISTORY_LIMIT; i++) {
                JSONObject item = previous.optJSONObject(i);
                if (item != null) next.put(item);
            }
        }
        catch (JSONException ignored) {}
        preferences.edit().putString(historyKey(), next.toString()).apply();
        renderHistory();
    }

    private void renderHistory() {
        historyEntries.clear();
        try {
            JSONArray stored = new JSONArray(getSharedPreferences(HISTORY_STORE, MODE_PRIVATE)
                    .getString(historyKey(), "[]"));
            for (int i = 0; i < stored.length(); i++) {
                JSONObject item = stored.optJSONObject(i);
                if (item == null) continue;
                String name = item.optString("name", "");
                if (name.isEmpty()) continue;
                historyEntries.add(new HistoryEntry(name, item.optBoolean("upload")));
            }
        }
        catch (JSONException ignored) {}
        historyAdapter.notifyDataSetChanged();
        historyEmpty.setVisibility(historyEntries.isEmpty() ? View.VISIBLE : View.GONE);
        updateListState();
    }

    private final class FileAdapter extends BaseAdapter {
        @Override public int getCount() {
            return entries.size() + (nextOffset > 0 ? 1 : 0);
        }

        @Override public DeviceToolsClient.Entry getItem(int position) {
            return position < entries.size() ? entries.get(position) : null;
        }

        @Override public long getItemId(int position) { return position; }

        @Override public int getViewTypeCount() { return 2; }

        @Override public int getItemViewType(int position) {
            return position < entries.size() ? 0 : 1;
        }

        @Override public boolean isEnabled(int position) { return position < entries.size(); }

        @Override public View getView(int position, View convertView, ViewGroup parent) {
            if (getItemViewType(position) == 1) {
                Button more = convertView instanceof Button ? (Button) convertView
                        : (Button) getLayoutInflater().inflate(R.layout.nnyc_transfer_more_row,
                                parent, false);
                more.setEnabled(!busy);
                more.setOnClickListener(view -> loadMore());
                return more;
            }
            View row = convertView;
            if (row == null || !(row.findViewById(R.id.nnyc_transfer_row_name) instanceof TextView)) {
                row = getLayoutInflater().inflate(R.layout.nnyc_transfer_file_row, parent, false);
            }
            DeviceToolsClient.Entry entry = entries.get(position);
            ImageView icon = row.findViewById(R.id.nnyc_transfer_row_icon);
            TextView name = row.findViewById(R.id.nnyc_transfer_row_name);
            TextView size = row.findViewById(R.id.nnyc_transfer_row_size);
            Button download = row.findViewById(R.id.nnyc_transfer_row_download);

            name.setText(entry.name);
            if (entry.directory) {
                icon.setImageResource(R.drawable.nnyc_ic_folder);
                icon.setImageTintList(ColorStateList.valueOf(
                        ContextCompat.getColor(DeviceToolsActivity.this, R.color.nnyc_home_action)));
                size.setText("—");
                download.setVisibility(View.GONE);
                String child = folder.isEmpty() ? entry.name : folder + "/" + entry.name;
                row.setOnClickListener(view -> navigateTo(child));
                row.setClickable(true);
                row.setFocusable(true);
                row.setContentDescription(getString(R.string.nnyc_transfer_open_folder, entry.name));
            }
            else {
                icon.setImageResource(R.drawable.nnyc_ic_file);
                icon.setImageTintList(ColorStateList.valueOf(
                        ContextCompat.getColor(DeviceToolsActivity.this, R.color.nnyc_home_secondary)));
                size.setText(Formatter.formatShortFileSize(DeviceToolsActivity.this, entry.size));
                download.setVisibility(View.VISIBLE);
                download.setContentDescription(getString(R.string.nnyc_transfer_download_named, entry.name));
                download.setEnabled(!busy);
                String parentFolder = folder;
                download.setOnClickListener(view -> downloadFile(parentFolder, entry.name));
                row.setOnClickListener(null);
                row.setClickable(false);
                row.setFocusable(false);
                row.setContentDescription(null);
            }
            return row;
        }
    }

    private final class HistoryAdapter extends BaseAdapter {
        @Override public int getCount() { return historyEntries.size(); }
        @Override public HistoryEntry getItem(int position) { return historyEntries.get(position); }
        @Override public long getItemId(int position) { return position; }

        @Override public View getView(int position, View convertView, ViewGroup parent) {
            View row = convertView;
            if (row == null) {
                row = getLayoutInflater().inflate(R.layout.nnyc_transfer_history_row, parent, false);
            }
            HistoryEntry entry = historyEntries.get(position);
            ((TextView) row.findViewById(R.id.nnyc_transfer_history_name)).setText(entry.name);
            ((TextView) row.findViewById(R.id.nnyc_transfer_history_status)).setText(
                    entry.upload ? R.string.nnyc_transfer_history_upload
                            : R.string.nnyc_transfer_history_save);
            return row;
        }
    }

    @Override public void onBackPressed() {
        if (tab == TAB_HISTORY) {
            selectTab(TAB_FILES, false);
            return;
        }
        if (!busy && !navigation.isEmpty()) {
            goBack();
            return;
        }
        super.onBackPressed();
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        if (pendingDownload != null && pendingDownloadName != null) {
            state.putString("download", pendingDownload.getName());
            state.putString("download-name", pendingDownloadName);
        }
    }

    @Override protected void onDestroy() {
        if (active != null) active.close();
        if (!isChangingConfigurations()) {
            pendingUploadUri = null;
            pendingSaveUri = null;
            discardPendingDownload();
        }
        executor.shutdownNow();
        super.onDestroy();
    }
}
