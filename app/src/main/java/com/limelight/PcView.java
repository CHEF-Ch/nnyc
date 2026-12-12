package com.limelight;

import java.io.FileNotFoundException;
import java.io.IOException;
import java.net.UnknownHostException;
import java.security.GeneralSecurityException;
import java.security.cert.X509Certificate;
import java.util.Collections;
import java.util.HashSet;
import java.util.Objects;
import java.util.Set;

import com.limelight.binding.PlatformBinding;
import com.limelight.binding.crypto.AndroidCryptoProvider;
import com.limelight.computers.ComputerManagerListener;
import com.limelight.computers.ComputerManagerService;
import com.limelight.devicetools.DeviceToolsActivity;
import com.limelight.devicetools.DeviceToolsClient;
import com.limelight.devicetools.PrivacyLibraryActivity;
import com.limelight.grid.PcGridAdapter;
import com.limelight.grid.assets.DiskAssetLoader;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.NvApp;
import com.limelight.nvstream.http.NvHTTP;
import com.limelight.nvstream.http.PairingManager;
import com.limelight.nvstream.http.PairingManager.PairState;
import com.limelight.nvstream.wol.WakeOnLanSender;
import com.limelight.preferences.AddComputerManually;
import com.limelight.preferences.AssistedPairingCode;
import com.limelight.preferences.GlPreferences;
import com.limelight.preferences.HostStreamPreset;
import com.limelight.preferences.HostFallbackAddress;
import com.limelight.preferences.ManagedTunnel;
import com.limelight.preferences.PreferenceConfiguration;
import com.limelight.preferences.RecentStreamHost;
import com.limelight.preferences.StreamSettings;
import com.limelight.ui.AdapterFragment;
import com.limelight.ui.AdapterFragmentCallbacks;
import com.limelight.utils.Dialog;
import com.limelight.utils.HelpLauncher;
import com.limelight.utils.ServerHelper;
import com.limelight.utils.ShortcutHelper;
import com.limelight.utils.UiHelper;

import android.app.Activity;
import android.app.ActivityManager;
import android.app.Service;
import android.content.ComponentName;
import android.content.Intent;
import android.content.ServiceConnection;
import android.content.res.Configuration;
import android.os.Build;
import android.os.Bundle;
import android.os.IBinder;
import android.preference.PreferenceManager;
import android.view.ContextMenu;
import android.view.Menu;
import android.view.MenuItem;
import android.view.View;
import android.view.ViewGroup;
import android.view.ContextMenu.ContextMenuInfo;
import android.view.View.OnClickListener;
import android.widget.AbsListView;
import android.widget.AdapterView;
import android.widget.AdapterView.OnItemClickListener;
import android.widget.Button;
import android.widget.GridView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;
import android.widget.AdapterView.AdapterContextMenuInfo;

import org.xmlpull.v1.XmlPullParserException;


public class PcView extends Activity implements AdapterFragmentCallbacks {
    private View noPcFoundLayout;
    private boolean onlineOnly;
    private String recentHostUuid;
    private static final String ONLINE_ONLY = "online-only";
    private static final String TABLET_DEVICE = "tablet-device";
    private String tabletHostUuid;
    private boolean wideHome;
    private GridView deviceGrid;
    private PcGridAdapter pcGridAdapter;
    private ShortcutHelper shortcutHelper;
    private static final int ADD_HOST_REQUEST = 42;
    private AssistedPairingCode pendingPairCode;
    private String pendingPairHost;
    public static final String EXPECTED_HOST = "expected-pair-host";
    private String menuHostUuid;
    private boolean desktopLaunchPending;
    private boolean pairingInProgress;
    private android.app.AlertDialog pairDialog;
    private android.os.CancellationSignal pairCancellation;
    private String openDesktopAfterPairing;
    private ComputerManagerService.ComputerManagerBinder managerBinder;
    private boolean freezeUpdates, runningPolling, inForeground, completeOnCreateCalled;
    private final Set<String> shortcutHosts = Collections.synchronizedSet(new HashSet<>());
    private final ServiceConnection serviceConnection = new ServiceConnection() {
        public void onServiceConnected(ComponentName className, IBinder binder) {
            final ComputerManagerService.ComputerManagerBinder localBinder =
                    ((ComputerManagerService.ComputerManagerBinder)binder);

            // Wait in a separate thread to avoid stalling the UI
            new Thread() {
                @Override
                public void run() {
                    // Wait for the binder to be ready
                    localBinder.waitForReady();

                    runOnUiThread(() -> {
                        if (isFinishing() || isDestroyed()) return;
                        managerBinder = localBinder;
                        startComputerUpdates();
                        tryPendingPair();
                    });

                    // Force a keypair to be generated early to avoid discovery delays
                    new AndroidCryptoProvider(PcView.this).getClientCertificate();
                }
            }.start();
        }

        public void onServiceDisconnected(ComponentName className) {
            managerBinder = null;
        }
    };

    @Override
    public void onConfigurationChanged(Configuration newConfig) {
        super.onConfigurationChanged(newConfig);

        // Only reinitialize views if completeOnCreate() was called
        // before this callback. If it was not, completeOnCreate() will
        // handle initializing views with the config change accounted for.
        // This is not prone to races because both callbacks are invoked
        // in the main thread.
        if (completeOnCreateCalled) {
            // Keep the existing grid and focus when Android recreates its resources.
            UiHelper.styleDeviceBars(this);
            pcGridAdapter.updateLayoutWithPreferences(this, PreferenceConfiguration.readPreferences(this));
            applyHomeLayout();
            pcGridAdapter.notifyDataSetChanged();
            refreshDeviceSummary();
        }
    }

    private final static int PAIR_ID = 2;
    private final static int UNPAIR_ID = 3;
    private final static int WOL_ID = 4;
    private final static int DELETE_ID = 5;
    private final static int RESUME_ID = 6;
    private final static int QUIT_ID = 7;
    private final static int VIEW_DETAILS_ID = 8;
    private final static int FULL_APP_LIST_ID = 9;
    private final static int TEST_NETWORK_ID = 10;
    private final static int GAMESTREAM_EOL_ID = 11;
    private final static int OPEN_DESKTOP_ID = 12;
    private final static int QUALITY_PRESET_ID = 13;
    private final static int DEVICE_TOOLS_ID = 14;
    private final static int PRIVACY_LIBRARY_ID = 15;
    private final static int BACKUP_ADDRESS_ID = 16;

    private void initializeViews() {
        setContentView(R.layout.activity_pc_view);

        UiHelper.notifyNewRootView(this);
        UiHelper.styleDeviceBars(this);

        // Allow floating expanded PiP overlays while browsing PCs
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            setShouldDockBigOverlays(false);
        }

        // Set default preferences if we've never been run
        PreferenceManager.setDefaultValues(this, R.xml.preferences, false);

        // Set the correct layout for the PC grid
        pcGridAdapter.updateLayoutWithPreferences(this, PreferenceConfiguration.readPreferences(this));
        applyHomeLayout();

        // Setup the list view
        View settingsButton = findViewById(R.id.settingsButton);
        View addComputerButton = findViewById(R.id.manuallyAddPc);
        View helpButton = findViewById(R.id.helpButton);

        settingsButton.setOnClickListener(new OnClickListener() {
            @Override
            public void onClick(View v) {
                startActivity(new Intent(PcView.this, StreamSettings.class));
            }
        });
        addComputerButton.setOnClickListener(new OnClickListener() {
            @Override
            public void onClick(View v) {
                Intent i = new Intent(PcView.this, AddComputerManually.class);
                startActivityForResult(i, ADD_HOST_REQUEST);
            }
        });
        findViewById(R.id.nnyc_empty_add).setOnClickListener(v -> {
            if (onlineOnly) setDeviceFilter(false);
            else addComputerButton.performClick();
        });
        findViewById(R.id.nnyc_filter_all).setOnClickListener(v -> setDeviceFilter(false));
        findViewById(R.id.nnyc_filter_online).setOnClickListener(v -> setDeviceFilter(true));
        findViewById(R.id.nnyc_recent_connect).setOnClickListener(v -> {
            ComputerObject featured = getHomeDevice();
            if (isReady(featured)) doDesktop(featured.details);
            else if (wideHome && featured != null && featured.details.state == ComputerDetails.State.ONLINE) {
                doPair(featured.details);
            }
        });
        findViewById(R.id.nnyc_recent_manage).setOnClickListener(v -> {
            ComputerObject featured = getHomeDevice();
            if (featured != null) showDeviceMenu(v, featured);
        });
        findViewById(R.id.nnyc_tablet_apps).setOnClickListener(v -> {
            ComputerObject device = getHomeDevice();
            if (isReady(device)) doAppList(device.details, false, false);
        });
        findViewById(R.id.nnyc_tablet_quality).setOnClickListener(v -> {
            ComputerObject device = getHomeDevice();
            if (device != null) handleHostAction(device.details.uuid, QUALITY_PRESET_ID);
        });
        findViewById(R.id.nnyc_tablet_tools).setOnClickListener(v -> {
            ComputerObject device = getHomeDevice();
            if (isReady(device)) handleHostAction(device.details.uuid, DEVICE_TOOLS_ID);
        });
        helpButton.setOnClickListener(new OnClickListener() {
            @Override
            public void onClick(View v) {
                HelpLauncher.launchSetupGuide(PcView.this);
            }
        });

        // Amazon review didn't like the help button because the wiki was not entirely
        // navigable via the Fire TV remote (though the relevant parts were). Let's hide
        // it on Fire TV.
        if (getPackageManager().hasSystemFeature("amazon.hardware.fire_tv")) {
            helpButton.setVisibility(View.GONE);
        }

        getFragmentManager().beginTransaction()
            .replace(R.id.pcFragmentContainer, new AdapterFragment())
            .commitAllowingStateLoss();

        noPcFoundLayout = findViewById(R.id.no_pc_found_layout);
        setDeviceFilter(onlineOnly);
    }

    private void setDeviceFilter(boolean onlineOnly) {
        this.onlineOnly = onlineOnly;
        pcGridAdapter.setOnlineOnly(onlineOnly);
        refreshDeviceSummary();
    }

    private static boolean isReady(ComputerObject host) {
        return host != null && host.details.state == ComputerDetails.State.ONLINE
                && host.details.pairState == PairState.PAIRED;
    }

    private void applyHomeLayout() {
        var resources = getResources();
        Configuration config = resources.getConfiguration();
        wideHome = config.screenWidthDp >= 840 && config.screenHeightDp >= 480;
        boolean compactWidth = config.screenWidthDp <= 400;
        int gutter = compactWidth ? homeDp(12) : resources.getDimensionPixelSize(R.dimen.nnyc_home_gutter);
        View home = findViewById(R.id.nnyc_home_root);
        home.setPaddingRelative(gutter, home.getPaddingTop(), gutter, home.getPaddingBottom());

        LinearLayout workspace = findViewById(R.id.nnyc_home_workspace);
        View feature = findViewById(R.id.nnyc_feature_column);
        View devices = findViewById(R.id.nnyc_device_column);
        workspace.setOrientation(wideHome ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);
        workspace.bringChildToFront(wideHome ? feature : devices);

        int match = ViewGroup.LayoutParams.MATCH_PARENT;
        int wrap = ViewGroup.LayoutParams.WRAP_CONTENT;
        LinearLayout.LayoutParams featureParams = wideHome
                ? new LinearLayout.LayoutParams(0, match, 1)
                : new LinearLayout.LayoutParams(match, wrap);
        if (wideHome) featureParams.setMarginStart(homeDp(18));
        feature.setLayoutParams(featureParams);
        devices.setLayoutParams(wideHome ? new LinearLayout.LayoutParams(homeDp(288), match)
                : new LinearLayout.LayoutParams(match, 0, 1));
        devices.setBackgroundResource(wideHome ? R.drawable.nnyc_device_card : 0);
        int panePadding = wideHome ? homeDp(12) : 0;
        devices.setPaddingRelative(panePadding, panePadding, panePadding, 0);

        View card = findViewById(R.id.nnyc_recent_host);
        int featurePadding = homeDp(wideHome ? 24 : compactWidth ? 12 : 14);
        card.setPadding(featurePadding, featurePadding, featurePadding, featurePadding);
        View mascot = findViewById(R.id.nnyc_feature_mascot);
        ViewGroup.LayoutParams mascotSize = mascot.getLayoutParams();
        mascotSize.width = mascotSize.height = homeDp(wideHome ? 134 : compactWidth ? 52 : 76);
        mascot.setLayoutParams(mascotSize);
        mascot.setScaleX(compactWidth ? 1.25f : 1.7f);
        mascot.setScaleY(compactWidth ? 1.25f : 1.7f);
        updateLayoutWidth(findViewById(R.id.nnyc_recent_connect), wideHome ? homeDp(236) : match);

        pcGridAdapter.setTabletList(wideHome);
        updateDeviceGridSize();
    }

    private int homeDp(int dp) {
        return Math.round(dp * getResources().getDisplayMetrics().density);
    }

    private void updateDeviceGridSize() {
        if (deviceGrid == null) return;
        deviceGrid.setNumColumns(wideHome || getResources().getConfiguration().screenWidthDp < 560 ? 1 : GridView.AUTO_FIT);
        deviceGrid.setColumnWidth(wideHome ? 1 : getResources().getDimensionPixelSize(R.dimen.nnyc_card_width));
    }

    private ComputerObject getHomeDevice() {
        if (!wideHome) return getFeaturedDevice();
        ComputerObject selected = pcGridAdapter.findByUuid(tabletHostUuid);
        if (selected != null && (!onlineOnly || selected.details.state == ComputerDetails.State.ONLINE)) {
            return selected;
        }
        ComputerObject recent = pcGridAdapter.findByUuid(recentHostUuid);
        if (recent != null && (!onlineOnly || recent.details.state == ComputerDetails.State.ONLINE)) {
            return recent;
        }
        return pcGridAdapter.getCount() == 0 ? null : pcGridAdapter.getItem(0);
    }

    private ComputerObject getFeaturedDevice() {
        ComputerObject recent = pcGridAdapter.findByUuid(recentHostUuid);
        if (recent != null && (!onlineOnly || recent.details.state == ComputerDetails.State.ONLINE)) {
            return recent;
        }
        if (pcGridAdapter.savedCount() == 1 && pcGridAdapter.getCount() == 1) {
            ComputerObject only = pcGridAdapter.getItem(0);
            if (isReady(only)) return only;
        }
        return null;
    }

    private void refreshDeviceSummary() {
        int saved = pcGridAdapter.savedCount();
        ComputerObject featured = getHomeDevice();
        int minimumHeight = saved > 1 ? 500 : 380;
        boolean showFeatured = featured != null
                && (wideHome || getResources().getConfiguration().screenHeightDp >= minimumHeight);
        boolean featureOnly = !wideHome && showFeatured && saved == 1 && isReady(featured);
        ((TextView) findViewById(R.id.nnyc_home_counts)).setText(getString(
                R.string.nnyc_device_counts, pcGridAdapter.onlineCount(), saved));
        findViewById(R.id.nnyc_device_filters).setVisibility(saved == 0 || featureOnly ? View.GONE : View.VISIBLE);
        findViewById(R.id.nnyc_filter_all).setSelected(!onlineOnly);
        findViewById(R.id.nnyc_filter_online).setSelected(onlineOnly);
        View devices = findViewById(R.id.nnyc_device_column);
        devices.setVisibility(featureOnly ? View.GONE : View.VISIBLE);
        if (wideHome) updateLayoutWidth(devices, showFeatured ? homeDp(288) : ViewGroup.LayoutParams.MATCH_PARENT);
        noPcFoundLayout.setVisibility(pcGridAdapter.getCount() == 0 ? View.VISIBLE : View.GONE);
        ((TextView) findViewById(R.id.nnyc_empty_hint)).setText(onlineOnly
                ? R.string.nnyc_no_online_devices : R.string.nnyc_empty_devices);
        ((Button) findViewById(R.id.nnyc_empty_add)).setText(onlineOnly
                ? R.string.nnyc_show_all_devices : R.string.nnyc_add_device);

        View card = findViewById(R.id.nnyc_recent_host);
        card.setVisibility(showFeatured ? View.VISIBLE : View.GONE);
        findViewById(R.id.nnyc_feature_column).setVisibility(showFeatured ? View.VISIBLE : View.GONE);
        pcGridAdapter.setSelectedTabletDevice(wideHome && featured != null ? featured.details.uuid : null);
        boolean ready = isReady(featured);
        boolean paired = featured != null && featured.details.pairState == PairState.PAIRED;
        boolean showActions = paired && (wideHome || featureOnly && getResources().getConfiguration().screenHeightDp >= 520);
        findViewById(R.id.nnyc_tablet_actions).setVisibility(showActions ? View.VISIBLE : View.GONE);
        View home = findViewById(R.id.nnyc_home_root);
        int insets = home.getPaddingStart() + home.getPaddingEnd();
        int availableWidth = homeDp(getResources().getConfiguration().screenWidthDp) - insets;
        int featuredWidth = Math.min(getResources().getDimensionPixelSize(R.dimen.nnyc_feature_width),
                Math.max(0, availableWidth));
        updateLayoutWidth(home, featureOnly && featuredWidth != 0
                ? featuredWidth + insets : ViewGroup.LayoutParams.MATCH_PARENT);
        if (!showFeatured) return;
        updateLayoutWidth(card, wideHome || featuredWidth == 0 ? ViewGroup.LayoutParams.MATCH_PARENT : featuredWidth);

        ((TextView) findViewById(R.id.nnyc_recent_title)).setText(featured.details.uuid.equals(recentHostUuid)
                ? R.string.nnyc_recent_title : R.string.nnyc_quick_connect);
        ((TextView) findViewById(R.id.nnyc_recent_name)).setText(featured.details.name);
        int status = switch (featured.details.state) {
            case ONLINE -> ready ? R.string.nnyc_status_connected : R.string.nnyc_status_needs_pairing;
            case OFFLINE -> R.string.pcview_menu_header_offline;
            case UNKNOWN -> R.string.pcview_menu_header_unknown;
        };
        ((TextView) findViewById(R.id.nnyc_recent_status)).setText(status);
        Button connect = findViewById(R.id.nnyc_recent_connect);
        connect.setText(ready ? R.string.nnyc_open_desktop : R.string.nnyc_pair_device);
        connect.setVisibility(ready || (wideHome && featured.details.state == ComputerDetails.State.ONLINE)
                ? View.VISIBLE : View.GONE);
        if (showActions) {
            ((TextView) findViewById(R.id.nnyc_tablet_quality_status)).setText(getString(
                    R.string.nnyc_device_quality, HostStreamPreset.selectedName(this, featured.details.uuid)));
            findViewById(R.id.nnyc_tablet_apps).setEnabled(ready);
            findViewById(R.id.nnyc_tablet_tools).setEnabled(ready && featured.details.serverCert != null);
        }
    }

    private static void updateLayoutWidth(View view, int width) {
        ViewGroup.LayoutParams layout = view.getLayoutParams();
        if (layout.width != width) {
            layout.width = width;
            view.setLayoutParams(layout);
        }
    }

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        onlineOnly = savedInstanceState != null && savedInstanceState.getBoolean(ONLINE_ONLY);
        tabletHostUuid = savedInstanceState == null ? null : savedInstanceState.getString(TABLET_DEVICE);
        recentHostUuid = RecentStreamHost.read(this);

        // Assume we're in the foreground when created to avoid a race
        // between binding to CMS and onResume()
        inForeground = true;

        completeOnCreate();
        GlPreferences.refreshRendererAsync(getApplicationContext());
    }

    @Override
    protected void onSaveInstanceState(Bundle outState) {
        super.onSaveInstanceState(outState);
        outState.putBoolean(ONLINE_ONLY, onlineOnly);
        outState.putString(TABLET_DEVICE, tabletHostUuid);
    }

    private void completeOnCreate() {
        completeOnCreateCalled = true;

        shortcutHelper = new ShortcutHelper(this);

        UiHelper.setLocale(this);

        // Bind to the computer manager service
        bindService(new Intent(PcView.this, ComputerManagerService.class), serviceConnection,
                Service.BIND_AUTO_CREATE);

        pcGridAdapter = new PcGridAdapter(this, PreferenceConfiguration.readPreferences(this),
                computer -> doDesktop(computer.details), computer -> doPair(computer.details),
                computer -> doAppList(computer.details, false, false), this::showDeviceMenu);

        initializeViews();
    }

    private void startComputerUpdates() {
        // Only allow polling to start if we're bound to CMS, polling is not already running,
        // and our activity is in the foreground.
        if (managerBinder != null && !runningPolling && inForeground && !pairingInProgress) {
            freezeUpdates = false;
            managerBinder.startPolling(new ComputerManagerListener() {
                @Override
                public void notifyComputerUpdated(final ComputerDetails details) {
                    if (!freezeUpdates) {
                        // The manager reuses and mutates these objects across polls.
                        ComputerDetails snapshot = new ComputerDetails(details);
                        PcView.this.runOnUiThread(new Runnable() {
                            @Override
                            public void run() {
                                updateComputer(snapshot);
                                if (!pairingInProgress && inForeground && snapshot.uuid.equals(openDesktopAfterPairing)
                                        && snapshot.state == ComputerDetails.State.ONLINE
                                        && snapshot.pairState == PairState.PAIRED) {
                                    openDesktopAfterPairing = null;
                                    doDesktop(snapshot);
                                }
                            }
                        });

                        // Add a launcher shortcut for this PC (off the main thread to prevent ANRs)
                        if (snapshot.state == ComputerDetails.State.ONLINE && snapshot.pairState == PairState.PAIRED
                                && shortcutHosts.add(snapshot.uuid)) {
                            shortcutHelper.createAppViewShortcutForOnlineHost(snapshot);
                        }
                    }
                }
            });
            runningPolling = true;
        }
    }

    private void stopComputerUpdates(boolean wait) {
        if (managerBinder != null) {
            if (!runningPolling) {
                return;
            }

            freezeUpdates = true;

            managerBinder.stopPolling();

            if (wait) {
                managerBinder.waitForPollingStopped();
            }

            runningPolling = false;
        }
    }

    @Override
    public void onDestroy() {
        if (pairCancellation != null) pairCancellation.cancel();
        if (pairDialog != null) pairDialog.dismiss();
        super.onDestroy();

        if (managerBinder != null) {
            unbindService(serviceConnection);
        }
    }

    @Override
    protected void onResume() {
        super.onResume();
        recentHostUuid = RecentStreamHost.read(this);
        pcGridAdapter.notifyDataSetChanged();
        refreshDeviceSummary();

        // Display a decoder crash notification if we've returned after a crash
        UiHelper.showDecoderCrashDialog(this);

        inForeground = true;
        startComputerUpdates();
        tryPendingPair();
    }

    @Override
    protected void onPause() {
        super.onPause();

        inForeground = false;
        stopComputerUpdates(false);
    }

    @Override
    protected void onStop() {
        super.onStop();

        Dialog.closeDialogs();
    }

    @Override
    public void onCreateContextMenu(ContextMenu menu, View v, ContextMenuInfo menuInfo) {
        super.onCreateContextMenu(menu, v, menuInfo);
                
        if (!(menuInfo instanceof AdapterContextMenuInfo info) || info.position < 0
                || info.position >= pcGridAdapter.getCount()) return;
        stopComputerUpdates(false);
        ComputerObject computer = pcGridAdapter.getItem(info.position);

        menuHostUuid = computer.details.uuid;

        // Add a header with PC status details
        menu.clearHeader();
        String headerTitle = computer.details.name + " - ";
        switch (computer.details.state)
        {
            case ONLINE:
                headerTitle += getResources().getString(R.string.pcview_menu_header_online);
                break;
            case OFFLINE:
                menu.setHeaderIcon(R.drawable.ic_pc_offline);
                headerTitle += getResources().getString(R.string.pcview_menu_header_offline);
                break;
            case UNKNOWN:
                headerTitle += getResources().getString(R.string.pcview_menu_header_unknown);
                break;
        }

        menu.setHeaderTitle(headerTitle);

        populateDeviceMenu(menu, computer);
    }

    private void showDeviceMenu(View anchor, ComputerObject computer) {
        var menu = new android.widget.PopupMenu(this, anchor);
        populateDeviceMenu(menu.getMenu(), computer);
        String uuid = computer.details.uuid;
        menu.setOnMenuItemClickListener(item -> handleHostAction(uuid, item.getItemId()));
        menu.show();
    }

    private void populateDeviceMenu(Menu menu, ComputerObject computer) {
        if (computer.details.state == ComputerDetails.State.OFFLINE ||
            computer.details.state == ComputerDetails.State.UNKNOWN) {
            menu.add(Menu.NONE, WOL_ID, 1, getResources().getString(R.string.pcview_menu_send_wol));
            menu.add(Menu.NONE, GAMESTREAM_EOL_ID, 2, getResources().getString(R.string.pcview_menu_eol));
        }
        else if (computer.details.pairState != PairState.PAIRED) {
            menu.add(Menu.NONE, PAIR_ID, 1, getResources().getString(R.string.pcview_menu_pair_pc));
            if (computer.details.nvidiaServer) {
                menu.add(Menu.NONE, GAMESTREAM_EOL_ID, 2, getResources().getString(R.string.pcview_menu_eol));
            }
        }
        else {
            if (computer.details.runningGameId != 0) {
                menu.add(Menu.NONE, RESUME_ID, 1, getResources().getString(R.string.applist_menu_resume));
                menu.add(Menu.NONE, QUIT_ID, 2, getResources().getString(R.string.applist_menu_quit));
            }

            if (computer.details.nvidiaServer) {
                menu.add(Menu.NONE, GAMESTREAM_EOL_ID, 3, getResources().getString(R.string.pcview_menu_eol));
            }

            menu.add(Menu.NONE, OPEN_DESKTOP_ID, 4, R.string.nnyc_open_desktop);
            menu.add(Menu.NONE, FULL_APP_LIST_ID, 4, getResources().getString(R.string.pcview_menu_app_list));
        }

        if (computer.details.pairState == PairState.PAIRED) {
            menu.add(Menu.NONE, QUALITY_PRESET_ID, 5, R.string.nnyc_quality);
            menu.add(Menu.NONE, DEVICE_TOOLS_ID, 5, R.string.nnyc_device_tools);
            menu.add(Menu.NONE, PRIVACY_LIBRARY_ID, 5, R.string.nnyc_privacy_library);
        }
        menu.add(Menu.NONE, BACKUP_ADDRESS_ID, 6, R.string.nnyc_backup_address);
        menu.add(Menu.NONE, TEST_NETWORK_ID, 6, getResources().getString(R.string.pcview_menu_test_network));
        menu.add(Menu.NONE, DELETE_ID, 6, getResources().getString(R.string.pcview_menu_delete_pc));
        menu.add(Menu.NONE, VIEW_DETAILS_ID, 7,  getResources().getString(R.string.pcview_menu_details));
    }

    @Override
    public void onContextMenuClosed(Menu menu) {
        // For some reason, this gets called again _after_ onPause() is called on this activity.
        // startComputerUpdates() manages this and won't actual start polling until the activity
        // returns to the foreground.
        startComputerUpdates();
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != ADD_HOST_REQUEST || resultCode != RESULT_OK || data == null) {
            return;
        }
        AssistedPairingCode code = AssistedPairingCode.parse(data.getStringExtra(AddComputerManually.EXTRA_PAIR_CODE));
        if (code == null || !code.isFresh(System.currentTimeMillis() / 1000)) {
            Toast.makeText(this, R.string.nnyc_pair_code_expired, Toast.LENGTH_LONG).show();
            return;
        }
        pendingPairHost = data.getStringExtra(AddComputerManually.EXTRA_HOST_UUID);
        pendingPairCode = code;
        tryPendingPair();
    }

    private void tryPendingPair() {
        if (!inForeground || managerBinder == null || pendingPairCode == null || pairingInProgress) return;
        AssistedPairingCode code = pendingPairCode;
        pendingPairCode = null;
        ComputerDetails host = pendingPairHost == null ? null : managerBinder.getComputer(pendingPairHost);
        pendingPairHost = null;
        if (!code.isFresh(System.currentTimeMillis() / 1000)) {
            Toast.makeText(this, R.string.nnyc_pair_code_expired, Toast.LENGTH_LONG).show();
            return;
        }
        if (host != null) {
            doPair(host, code);
        } else {
            Toast.makeText(this, R.string.pair_pc_offline, Toast.LENGTH_LONG).show();
        }
    }

    private void doPair(ComputerDetails computer) {
        new android.app.AlertDialog.Builder(this)
                .setTitle(computer.name)
                .setItems(new CharSequence[] { getText(R.string.nnyc_pair_by_code), getText(R.string.nnyc_pair_by_pin) },
                        (dialog, which) -> {
                            if (which == 0) startActivityForResult(new Intent(this, AddComputerManually.class)
                                    .putExtra(EXPECTED_HOST, computer.uuid), ADD_HOST_REQUEST);
                            else doPair(computer, null);
                        })
                .setNegativeButton(android.R.string.cancel, null)
                .show();
    }

    private void doPair(final ComputerDetails computer, AssistedPairingCode code) {
        if (pairingInProgress) {
            return;
        }
        if (computer.state == ComputerDetails.State.OFFLINE || computer.activeAddress == null) {
            Toast.makeText(PcView.this, getResources().getString(R.string.pair_pc_offline), Toast.LENGTH_SHORT).show();
            return;
        }
        if (managerBinder == null) {
            Toast.makeText(PcView.this, getResources().getString(R.string.error_manager_not_running), Toast.LENGTH_LONG).show();
            return;
        }

        pairingInProgress = true;
        final android.os.CancellationSignal cancellation = new android.os.CancellationSignal();
        pairCancellation = cancellation;
        final ComputerManagerService.ComputerManagerBinder binder = managerBinder;
        Toast.makeText(this, R.string.pairing, Toast.LENGTH_SHORT).show();
        new Thread(new Runnable() {
            @Override
            public void run() {
                NvHTTP httpConn;
                String message;
                boolean success = false;
                X509Certificate confirmedCert = null;
                try {
                    // Stop updates and wait while pairing
                    stopComputerUpdates(true);

                    httpConn = new NvHTTP(code != null && code.easyTier != null ?
                            ManagedTunnel.pairingRoute(code) : ServerHelper.getCurrentAddressFromComputer(computer),
                            computer.httpsPort, binder.getUniqueId(), computer.serverCert,
                            PlatformBinding.getCryptoProvider(PcView.this));
                    confirmedCert = httpConn.existingPairing(computer.uuid, code == null ? null : code.hostFingerprint);
                    if (confirmedCert != null) {
                        message = null;
                        success = true;
                    }
                    else {
                        String pin = code == null ? PairingManager.generatePinString() : code.pin;
                        String prompt = code == null
                                ? getString(R.string.pair_pairing_msg) + " " + pin + "\n\n" + getString(R.string.nnyc_pin_in_host)
                                : getString(R.string.nnyc_pair_waiting_for_host);
                        httpConn.setPairingWaitCancellation(cancellation);
                        runOnUiThread(() -> {
                            if (isFinishing() || isDestroyed() || cancellation.isCanceled()) return;
                            pairDialog = new android.app.AlertDialog.Builder(PcView.this)
                                    .setTitle(R.string.pair_pairing_title).setMessage(prompt)
                                    .setNegativeButton(android.R.string.cancel, (dialog, which) -> cancellation.cancel())
                                    .setOnCancelListener(dialog -> cancellation.cancel()).create();
                            pairDialog.setCanceledOnTouchOutside(false);
                            pairDialog.show();
                        });
                        PairingManager pm = httpConn.getPairingManager();
                        String serverInfo = httpConn.getServerInfo(true);
                        PairState pairState = code == null ? pm.pair(serverInfo, pin)
                                : pm.pair(serverInfo, pin, code.requestName, code.hostFingerprint);
                        if (pairState == PairState.PIN_WRONG) {
                            message = getResources().getString(R.string.pair_incorrect_pin);
                        }
                        else if (pairState == PairState.FAILED) {
                            if (computer.runningGameId != 0) {
                                message = getResources().getString(R.string.pair_pc_ingame);
                            }
                            else {
                                message = getResources().getString(R.string.pair_fail);
                            }
                        }
                        else if (pairState == PairState.ALREADY_IN_PROGRESS) {
                            message = getResources().getString(R.string.pair_already_in_progress);
                        }
                        else if (pairState == PairState.PAIRED) {
                            // Just navigate to the app view without displaying a toast
                            message = null;
                            success = true;

                            confirmedCert = pm.getPairedCert();
                        }
                        else {
                            // Should be no other values
                            message = null;
                        }
                    }
                    if (success && !binder.savePairing(computer.uuid, confirmedCert)) {
                        success = false;
                        message = getString(R.string.nnyc_pair_save_failed);
                    }
                } catch (com.limelight.nvstream.http.HostHttpResponseException e) {
                    message = e.getErrorCode() == 401 || e.getErrorCode() == 403
                            ? getString(R.string.nnyc_pair_conflict) : e.getMessage();
                } catch (javax.net.ssl.SSLHandshakeException e) {
                    message = getString(R.string.nnyc_pair_cert_mismatch);
                } catch (UnknownHostException e) {
                    message = getResources().getString(R.string.error_unknown_host);
                } catch (FileNotFoundException e) {
                    message = getResources().getString(R.string.error_404);
                } catch (XmlPullParserException | IOException e) {
                    e.printStackTrace();
                    message = e.getMessage();
                }


                if (code != null && code.easyTier != null) {
                    if (success && !cancellation.isCanceled()) {
                        runOnUiThread(() -> Toast.makeText(PcView.this,
                                "请在电脑上确认内嵌组网授权", Toast.LENGTH_LONG).show());
                        try {
                            var route = ManagedTunnel.enroll(PcView.this, computer.uuid, code, confirmedCert, cancellation);
                            computer.activeAddress = route;
                            message = route.equals(ManagedTunnel.LOCAL) ? "已连接，使用 EasyTier 备用通道" :
                                    "组网完成，已切换到直连";
                        } catch (Exception error) {
                            message = getString(R.string.nnyc_pair_enroll_failed);
                            success = false;
                        }
                    }
                    ManagedTunnel.cancel(code);
                }
                final String toastMessage = message;
                final boolean toastSuccess = success;
                final ComputerDetails.AddressTuple backup = pairingFallback(code, confirmedCert);
                runOnUiThread(new Runnable() {
                    @Override
                    public void run() {
                        pairingInProgress = false;
                        pairCancellation = null;
                        if (pairDialog != null) {
                            pairDialog.dismiss();
                            pairDialog = null;
                        }
                        if (isFinishing() || isDestroyed()) {
                            return;
                        }
                        if (cancellation.isCanceled()) {
                            startComputerUpdates();
                            return;
                        }
                        if (toastMessage != null) {
                            Toast.makeText(PcView.this, toastMessage, Toast.LENGTH_LONG).show();
                        }

                        if (toastSuccess && code != null) {
                            if (backup != null) HostFallbackAddress.save(PcView.this, computer.uuid, backup);
                            openDesktopAfterPairing = computer.uuid;
                            startComputerUpdates();
                        }
                        else if (toastSuccess) {
                            doAppList(computer, true, false);
                        }
                        else {
                            startComputerUpdates();
                        }
                    }
                });
            }
        }).start();
    }

    private static ComputerDetails.AddressTuple pairingFallback(AssistedPairingCode code, X509Certificate certificate) {
        if (code == null || code.fallbackAddress == null) return null;
        try {
            if (PairingManager.matchesHostFingerprint(certificate, code.hostFingerprint)) {
                return HostFallbackAddress.parse(code.fallbackAddress);
            }
        } catch (GeneralSecurityException e) {
            LimeLog.warning("Could not verify the EasyTier backup address certificate");
        }
        return null;
    }

    private void doWakeOnLan(final ComputerDetails computer) {
        if (computer.state == ComputerDetails.State.ONLINE) {
            Toast.makeText(PcView.this, getResources().getString(R.string.wol_pc_online), Toast.LENGTH_SHORT).show();
            return;
        }

        if (computer.macAddress == null) {
            Toast.makeText(PcView.this, getResources().getString(R.string.wol_no_mac), Toast.LENGTH_SHORT).show();
            return;
        }

        new Thread(new Runnable() {
            @Override
            public void run() {
                String message;
                try {
                    WakeOnLanSender.sendWolPacket(computer);
                    message = getResources().getString(R.string.wol_waking_msg);
                } catch (IOException e) {
                    message = getResources().getString(R.string.wol_fail);
                }

                final String toastMessage = message;
                runOnUiThread(new Runnable() {
                    @Override
                    public void run() {
                        Toast.makeText(PcView.this, toastMessage, Toast.LENGTH_LONG).show();
                    }
                });
            }
        }).start();
    }

    private void doUnpair(final ComputerDetails computer) {
        if (computer.state == ComputerDetails.State.OFFLINE || computer.activeAddress == null) {
            Toast.makeText(PcView.this, getResources().getString(R.string.error_pc_offline), Toast.LENGTH_SHORT).show();
            return;
        }
        if (managerBinder == null) {
            Toast.makeText(PcView.this, getResources().getString(R.string.error_manager_not_running), Toast.LENGTH_LONG).show();
            return;
        }

        Toast.makeText(PcView.this, getResources().getString(R.string.unpairing), Toast.LENGTH_SHORT).show();
        new Thread(new Runnable() {
            @Override
            public void run() {
                NvHTTP httpConn;
                String message;
                try {
                    httpConn = new NvHTTP(ServerHelper.getCurrentAddressFromComputer(computer),
                            computer.httpsPort, managerBinder.getUniqueId(), computer.serverCert,
                            PlatformBinding.getCryptoProvider(PcView.this));
                    if (httpConn.getPairState() == PairingManager.PairState.PAIRED) {
                        httpConn.unpair();
                        if (httpConn.getPairState() == PairingManager.PairState.NOT_PAIRED) {
                            message = getResources().getString(R.string.unpair_success);
                        }
                        else {
                            message = getResources().getString(R.string.unpair_fail);
                        }
                    }
                    else {
                        message = getResources().getString(R.string.unpair_error);
                    }
                } catch (UnknownHostException e) {
                    message = getResources().getString(R.string.error_unknown_host);
                } catch (FileNotFoundException e) {
                    message = getResources().getString(R.string.error_404);
                } catch (XmlPullParserException | IOException e) {
                    message = e.getMessage();
                    e.printStackTrace();
                }

                final String toastMessage = message;
                runOnUiThread(new Runnable() {
                    @Override
                    public void run() {
                        Toast.makeText(PcView.this, toastMessage, Toast.LENGTH_LONG).show();
                    }
                });
            }
        }).start();
    }

    private void doDesktop(ComputerDetails computer) {
        if (desktopLaunchPending) {
            return;
        }
        ComputerManagerService.ComputerManagerBinder binder = managerBinder;
        if (binder == null || computer.state != ComputerDetails.State.ONLINE ||
                computer.pairState != PairState.PAIRED) {
            doAppList(computer, false, false);
            return;
        }

        ComputerDetails requestedHost = new ComputerDetails(computer);
        desktopLaunchPending = true;
        Toast.makeText(this, getString(R.string.nnyc_finding_desktop, requestedHost.name),
                Toast.LENGTH_SHORT).show();
        new Thread(() -> {
            NvApp desktop = null;
            try {
                NvHTTP http = new NvHTTP(ServerHelper.getCurrentAddressFromComputer(requestedHost),
                        requestedHost.httpsPort, binder.getUniqueId(), requestedHost.serverCert,
                        PlatformBinding.getCryptoProvider(this));
                for (NvApp app : http.getAppList()) {
                    if ("Desktop".equalsIgnoreCase(app.getAppName()) || "桌面".equals(app.getAppName())) {
                        desktop = app;
                        break;
                    }
                }
            } catch (IOException | XmlPullParserException e) {
                LimeLog.warning("Could not load the desktop entry: " + e);
            }

            NvApp selected = desktop;
            runOnUiThread(() -> {
                desktopLaunchPending = false;
                if (!inForeground || isFinishing() || isDestroyed() || managerBinder != binder) {
                    return;
                }

                ComputerDetails latest = binder.getComputer(requestedHost.uuid);
                if (latest == null || latest.state != ComputerDetails.State.ONLINE ||
                        latest.pairState != PairState.PAIRED) {
                    Toast.makeText(this, R.string.error_pc_offline, Toast.LENGTH_SHORT).show();
                    return;
                }

                if (selected == null) {
                    Toast.makeText(this, R.string.nnyc_desktop_unavailable, Toast.LENGTH_SHORT).show();
                } else if (latest.runningGameId != 0 && latest.runningGameId != selected.getAppId()) {
                    Toast.makeText(this, R.string.nnyc_other_app_running, Toast.LENGTH_SHORT).show();
                } else {
                    ServerHelper.doStart(this, selected, latest, binder, true);
                    return;
                }
                doAppList(latest, false, false);
            });
        }, "nnyc-desktop-lookup").start();
    }

    private void doAppList(ComputerDetails computer, boolean newlyPaired, boolean showHiddenGames) {
        if (computer.state == ComputerDetails.State.OFFLINE) {
            Toast.makeText(PcView.this, getResources().getString(R.string.error_pc_offline), Toast.LENGTH_SHORT).show();
            return;
        }
        if (managerBinder == null) {
            Toast.makeText(PcView.this, getResources().getString(R.string.error_manager_not_running), Toast.LENGTH_LONG).show();
            return;
        }

        Intent i = new Intent(this, AppView.class);
        i.putExtra(AppView.NAME_EXTRA, computer.name);
        i.putExtra(AppView.UUID_EXTRA, computer.uuid);
        i.putExtra(AppView.NEW_PAIR_EXTRA, newlyPaired);
        i.putExtra(AppView.SHOW_HIDDEN_APPS_EXTRA, showHiddenGames);
        startActivity(i);
    }

    @Override
    public boolean onContextItemSelected(MenuItem item) {
        return handleHostAction(menuHostUuid, item.getItemId()) || super.onContextItemSelected(item);
    }

    private void editBackupAddress(ComputerDetails computer) {
        var input = new android.widget.EditText(this);
        input.setSingleLine(true);
        input.setInputType(android.text.InputType.TYPE_CLASS_TEXT | android.text.InputType.TYPE_TEXT_VARIATION_URI);
        input.setHint(R.string.nnyc_backup_address);
        ComputerDetails.AddressTuple saved = HostFallbackAddress.read(this, computer.uuid);
        if (saved != null) input.setText(saved.toString());

        var container = new android.widget.FrameLayout(this);
        int padding = Math.round(24 * getResources().getDisplayMetrics().density);
        container.setPadding(padding, 0, padding, 0);
        container.addView(input, new android.widget.FrameLayout.LayoutParams(
                android.view.ViewGroup.LayoutParams.MATCH_PARENT, android.view.ViewGroup.LayoutParams.WRAP_CONTENT));
        var dialog = new android.app.AlertDialog.Builder(this)
                .setTitle(R.string.nnyc_backup_address)
                .setMessage(R.string.nnyc_backup_address_help)
                .setView(container)
                .setPositiveButton(android.R.string.ok, null)
                .setNegativeButton(android.R.string.cancel, null)
                .create();
        dialog.setOnShowListener(ignored -> dialog.getButton(android.app.AlertDialog.BUTTON_POSITIVE).setOnClickListener(view -> {
            String value = input.getText().toString().trim();
            ComputerDetails.AddressTuple address = HostFallbackAddress.parse(value);
            if (!value.isEmpty() && address == null) {
                input.setError(getText(R.string.addpc_unknown_host));
                return;
            }
            HostFallbackAddress.save(this, computer.uuid, address);
            if (managerBinder != null) managerBinder.invalidateStateForComputer(computer.uuid);
            dialog.dismiss();
        }));
        dialog.show();
    }

    private boolean handleHostAction(String uuid, int itemId) {
        final ComputerObject computer = pcGridAdapter.findByUuid(uuid);
        if (computer == null) return false;
        switch (itemId) {
            case PAIR_ID:
                doPair(computer.details);
                return true;

            case UNPAIR_ID:
                doUnpair(computer.details);
                return true;

            case WOL_ID:
                doWakeOnLan(computer.details);
                return true;

            case DELETE_ID:
                if (ActivityManager.isUserAMonkey()) {
                    LimeLog.info("Ignoring delete PC request from monkey");
                    return true;
                }
                UiHelper.displayDeletePcConfirmationDialog(this, computer.details, new Runnable() {
                    @Override
                    public void run() {
                        if (managerBinder == null) {
                            Toast.makeText(PcView.this, getResources().getString(R.string.error_manager_not_running), Toast.LENGTH_LONG).show();
                            return;
                        }
                        removeComputer(computer.details);
                    }
                }, null);
                return true;

            case BACKUP_ADDRESS_ID:
                editBackupAddress(computer.details);
                return true;

            case QUALITY_PRESET_ID:
                HostStreamPreset.showPicker(this, computer.details.uuid, () -> {
                    pcGridAdapter.notifyDataSetChanged();
                    refreshDeviceSummary();
                });
                return true;

            case PRIVACY_LIBRARY_ID:
            case DEVICE_TOOLS_ID:
                if (computer.details.activeAddress == null || computer.details.serverCert == null) {
                    Toast.makeText(this, R.string.nnyc_tools_host_unavailable, Toast.LENGTH_LONG).show();
                    return true;
                }
                if (itemId == PRIVACY_LIBRARY_ID) {
                    startActivity(PrivacyLibraryActivity.intent(this, computer.details.uuid, computer.details.activeAddress.address));
                    return true;
                }
                startActivity(new Intent(this, DeviceToolsActivity.class)
                        .putExtra(DeviceToolsActivity.HOST, computer.details.uuid)
                        .putExtra(DeviceToolsActivity.HOST_NAME, computer.details.name)
                        .putExtra(DeviceToolsActivity.ADDRESS, computer.details.activeAddress.address));
                return true;

            case OPEN_DESKTOP_ID:
                doDesktop(computer.details);
                return true;

            case FULL_APP_LIST_ID:
                doAppList(computer.details, false, true);
                return true;

            case RESUME_ID:
                if (managerBinder == null) {
                    Toast.makeText(PcView.this, getResources().getString(R.string.error_manager_not_running), Toast.LENGTH_LONG).show();
                    return true;
                }

                ServerHelper.doStart(this, new NvApp("app", computer.details.runningGameId, false), computer.details, managerBinder);
                return true;

            case QUIT_ID:
                if (managerBinder == null) {
                    Toast.makeText(PcView.this, getResources().getString(R.string.error_manager_not_running), Toast.LENGTH_LONG).show();
                    return true;
                }

                // Display a confirmation dialog first
                UiHelper.displayQuitConfirmationDialog(this, new Runnable() {
                    @Override
                    public void run() {
                        ServerHelper.doQuit(PcView.this, computer.details,
                                new NvApp("app", 0, false), managerBinder, null);
                    }
                }, null);
                return true;

            case VIEW_DETAILS_ID:
                Dialog.displayDialog(PcView.this, getResources().getString(R.string.title_details), computer.details.toString(), false);
                return true;

            case TEST_NETWORK_ID:
                ServerHelper.doNetworkTest(PcView.this);
                return true;

            case GAMESTREAM_EOL_ID:
                HelpLauncher.launchGameStreamEolFaq(PcView.this);
                return true;

            default:
                return false;
        }
    }
    
    private void removeComputer(ComputerDetails details) {
        managerBinder.removeComputer(details);

        new DiskAssetLoader(this).deleteAssetsForComputer(details.uuid);

        // Delete hidden games preference value
        getSharedPreferences(AppView.HIDDEN_APPS_PREF_FILENAME, MODE_PRIVATE)
                .edit()
                .remove(details.uuid)
                .apply();

        ComputerObject computer = pcGridAdapter.findByUuid(details.uuid);
        if (computer != null) {
            shortcutHelper.disableComputerShortcut(details, getString(R.string.scut_deleted_pc));
            shortcutHosts.remove(details.uuid);
            RecentStreamHost.forget(this, details.uuid);
            HostStreamPreset.forget(this, details.uuid);
            DeviceToolsClient.forget(this, details.uuid);
            recentHostUuid = RecentStreamHost.read(this);
            pcGridAdapter.removeComputer(computer);
            if (pcGridAdapter.savedCount() == 0) onlineOnly = false;
            setDeviceFilter(onlineOnly);
        }
    }
    
    private void updateComputer(ComputerDetails details) {
        ComputerObject existingEntry = pcGridAdapter.findByUuid(details.uuid);

        if (existingEntry != null) {
            ComputerDetails previous = existingEntry.details;
            existingEntry.details = details;
            if (previous.state == details.state && previous.pairState == details.pairState
                    && previous.runningGameId == details.runningGameId && Objects.equals(previous.name, details.name)
                    && Objects.equals(previous.activeAddress, details.activeAddress)) return;
        }
        else {
            // Add a new entry
            pcGridAdapter.addComputer(new ComputerObject(details));

        }

        // Notify the view that the data has changed
        pcGridAdapter.notifyDataSetChanged();
        refreshDeviceSummary();
    }

    @Override
    public int getAdapterFragmentLayoutId() {
        return R.layout.pc_grid_view;
    }

    @Override
    public void receiveAbsListView(AbsListView listView) {
        deviceGrid = (GridView) listView;
        updateDeviceGridSize();
        listView.setAdapter(pcGridAdapter);
        listView.setOnItemClickListener(new OnItemClickListener() {
            @Override
            public void onItemClick(AdapterView<?> arg0, View arg1, int pos,
                                    long id) {
                ComputerObject computer = pcGridAdapter.getItem(pos);
                if (wideHome) {
                    tabletHostUuid = computer.details.uuid;
                    refreshDeviceSummary();
                    return;
                }
                if (computer.details.state == ComputerDetails.State.UNKNOWN ||
                    computer.details.state == ComputerDetails.State.OFFLINE) {
                    // Open the context menu if a PC is offline or refreshing
                    openContextMenu(arg1);
                } else if (computer.details.pairState != PairState.PAIRED) {
                    // Pair an unpaired machine by default
                    doPair(computer.details);
                } else {
                    doDesktop(computer.details);
                }
            }
        });
        UiHelper.applyStatusBarPadding(listView);
        registerForContextMenu(listView);
    }

    public static class ComputerObject {
        public ComputerDetails details;

        public ComputerObject(ComputerDetails details) {
            if (details == null) {
                throw new IllegalArgumentException("details must not be null");
            }
            this.details = details;
        }

        @Override
        public String toString() {
            return details.name;
        }
    }
}
