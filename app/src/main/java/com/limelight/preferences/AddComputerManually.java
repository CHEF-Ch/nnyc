package com.limelight.preferences;

import java.io.IOException;
import java.net.SocketException;
import java.net.SocketTimeoutException;
import java.net.URI;
import java.net.URISyntaxException;
import java.net.UnknownHostException;
import java.util.concurrent.LinkedBlockingQueue;

import org.xmlpull.v1.XmlPullParserException;

import androidx.core.app.ActivityCompat;
import androidx.core.content.ContextCompat;

import com.google.zxing.integration.android.IntentIntegrator;
import com.google.zxing.integration.android.IntentResult;
import com.limelight.binding.PlatformBinding;
import com.limelight.computers.ComputerManagerService;
import com.limelight.R;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.NvHTTP;
import com.limelight.utils.Dialog;
import com.limelight.utils.SpinnerDialog;
import com.limelight.utils.UiHelper;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.app.Service;
import android.content.ActivityNotFoundException;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.ServiceConnection;
import android.content.res.Configuration;
import android.os.Bundle;
import android.os.Build;
import android.graphics.Insets;
import android.view.WindowInsets;
import android.view.ViewGroup;
import android.provider.Settings;
import android.os.IBinder;
import android.view.KeyEvent;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.TextView;
import android.widget.Toast;

public class AddComputerManually extends Activity {
    private static final int REQUEST_CAMERA = 23;
    public static final String EXTRA_PAIR_CODE = "nnyc-pair-code";
    public static final String EXTRA_HOST_UUID = "nnyc-host-uuid";

    private TextView hostText;
    private boolean invitationOnly;
    private String scannedPairingCode;
    private ComputerManagerService.ComputerManagerBinder managerBinder;
    private final LinkedBlockingQueue<AddRequest> computersToAdd = new LinkedBlockingQueue<>();

    private record AddRequest(String address, String pairingCode) {}
    private Thread addThread;
    private final ServiceConnection serviceConnection = new ServiceConnection() {
        public void onServiceConnected(ComponentName className, final IBinder binder) {
            managerBinder = ((ComputerManagerService.ComputerManagerBinder)binder);
            startAddThread();
        }

        public void onServiceDisconnected(ComponentName className) {
            joinAddThread();
            managerBinder = null;
        }
    };

    private String describeHostFailure(ComputerDetails.AddressTuple address) {
        int reason;
        try {
            // Polling hides transient exceptions. Check serverinfo at the actual address to
            // show the difference between a path failure and an unusable host response.
            NvHTTP probe = new NvHTTP(address, 0, managerBinder.getUniqueId(), null,
                    PlatformBinding.getCryptoProvider(this));
            ComputerDetails details = probe.getComputerDetails(false);
            reason = details.uuid == null ? R.string.nnyc_add_host_invalid_response
                    : R.string.nnyc_add_host_retry;
        } catch (UnknownHostException e) {
            reason = R.string.nnyc_add_host_dns;
        } catch (SocketTimeoutException e) {
            reason = R.string.nnyc_add_host_timeout;
        } catch (SocketException e) {
            reason = R.string.nnyc_add_host_no_connection;
        } catch (XmlPullParserException | IOException e) {
            reason = R.string.nnyc_add_host_invalid_response;
        }
        return getString(reason, address.toString());
    }

    private URI parseRawUserInputToUri(String rawUserInput) {
        try {
            // Try adding a scheme and parsing the remaining input.
            // This handles input like 127.0.0.1:47989, [::1], [::1]:47989, and 127.0.0.1.
            URI uri = new URI("moonlight://" + rawUserInput);
            if (uri.getHost() != null && !uri.getHost().isEmpty()) {
                return uri;
            }
        } catch (URISyntaxException ignored) {}

        try {
            // Attempt to escape the input as an IPv6 literal.
            // This handles input like ::1.
            URI uri = new URI("moonlight://[" + rawUserInput + "]");
            if (uri.getHost() != null && !uri.getHost().isEmpty()) {
                return uri;
            }
        } catch (URISyntaxException ignored) {}

        return null;
    }

    private void doAddPc(AddRequest request) throws InterruptedException {
        String rawUserInput = request.address();
        String hostUuid = null;
        String failure = null;

        String expectedHost = getIntent().getStringExtra(com.limelight.PcView.EXPECTED_HOST);
        boolean hasInvitation = request.pairingCode() != null;
        AssistedPairingCode code = AssistedPairingCode.parse(request.pairingCode());
        boolean managed = code != null && code.easyTier != null;
        SpinnerDialog dialog = SpinnerDialog.displayDialog(this,
                getString(hasInvitation ? R.string.pair_pairing_title : R.string.title_add_pc),
                getString(R.string.msg_add_pc), false);

        try {
            if (managed) {
                ManagedTunnel.begin(this, code);
                rawUserInput = ManagedTunnel.pairingRoute(code).toString();
            }
            ComputerDetails details = new ComputerDetails();

            // Check if we parsed a host address successfully
            URI uri = parseRawUserInputToUri(rawUserInput);
            if (uri != null && uri.getHost() != null && !uri.getHost().isEmpty()) {
                String host = uri.getHost();
                int port = uri.getPort();

                // If a port was not specified, use the default
                if (port == -1) {
                    port = NvHTTP.DEFAULT_HTTP_PORT;
                }

                details.manualAddress = new ComputerDetails.AddressTuple(host, port);
                if (managed && ManagedTunnel.LOCAL.equals(details.manualAddress)) {
                    details.addingViaTunnel = true;
                    details.manualAddress = null;
                }
                if (managerBinder.addComputerBlocking(details, expectedHost)) {
                    hostUuid = details.uuid;
                } else if (expectedHost != null && details.uuid != null && !expectedHost.equals(details.uuid)) {
                    failure = getString(R.string.nnyc_pair_different_host);
                } else {
                    failure = describeHostFailure(details.addingViaTunnel || details.manualAddress == null ? ManagedTunnel.LOCAL : details.manualAddress);
                }
            } else {
                failure = getString(R.string.addpc_unknown_host);
            }
        } catch (InterruptedException e) {
            if (managed) ManagedTunnel.cancel(code);
            // Propagate the InterruptedException to the caller for proper handling
            dialog.dismiss();
            throw e;
        } catch (IOException e) {
            failure = "EasyTier 连接失败，请检查安装版本、电脑与引导节点。";
        } catch (IllegalArgumentException e) {
            // This can be thrown from OkHttp if the host fails to canonicalize to a valid name.
            // https://github.com/square/okhttp/blob/okhttp_27/okhttp/src/main/java/com/squareup/okhttp/HttpUrl.java#L705
            e.printStackTrace();
            failure = getString(R.string.addpc_unknown_host);
        }

        dialog.dismiss();

        if (failure != null) {
            if (managed) ManagedTunnel.cancel(code);
            Dialog.displayDialog(this, getString(R.string.conn_error_title), failure, false);
        } else {
            String connectedHostUuid = hostUuid;
            AddComputerManually.this.runOnUiThread(new Runnable() {
                @Override
                public void run() {
                if (!hasInvitation) {
                    Toast.makeText(AddComputerManually.this, R.string.addpc_success, Toast.LENGTH_LONG).show();
                }

                if (!isFinishing()) {
                    if (expectedHost != null && !expectedHost.equals(connectedHostUuid)) {
                        if (managed) ManagedTunnel.cancel(code);
                        scannedPairingCode = null;
                        hostText.setText("");
                        Toast.makeText(AddComputerManually.this, R.string.nnyc_pair_different_host, Toast.LENGTH_LONG).show();
                        return;
                    }
                    if (request.pairingCode() != null && connectedHostUuid != null) {
                        setResult(RESULT_OK, new Intent()
                                .putExtra(EXTRA_PAIR_CODE, request.pairingCode())
                                .putExtra(EXTRA_HOST_UUID, connectedHostUuid));
                    }
                    AddComputerManually.this.finish();
                }
                }
            });
        }

    }

    private void startAddThread() {
        addThread = new Thread() {
            @Override
            public void run() {
                while (!isInterrupted()) {
                    try {
                        doAddPc(computersToAdd.take());
                    } catch (InterruptedException e) {
                        return;
                    }
                }
            }
        };
        addThread.setName("UI - AddComputerManually");
        addThread.start();
    }

    private void joinAddThread() {
        if (addThread != null) {
            addThread.interrupt();

            try {
                addThread.join();
            } catch (InterruptedException e) {
                e.printStackTrace();

                // InterruptedException clears the thread's interrupt status. Since we can't
                // handle that here, we will re-interrupt the thread to set the interrupt
                // status back to true.
                Thread.currentThread().interrupt();
            }

            addThread = null;
        }
    }

    @Override
    protected void onStop() {
        super.onStop();

        Dialog.closeDialogs();
        SpinnerDialog.closeDialogs(this);
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();

        if (managerBinder != null) {
            joinAddThread();
            unbindService(serviceConnection);
        }
    }

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        UiHelper.setLocale(this);

        setContentView(R.layout.activity_add_computer_manually);

        UiHelper.notifyNewRootView(this);
        UiHelper.styleDeviceBars(this);

        this.hostText = findViewById(R.id.hostTextView);
        invitationOnly = getIntent().hasExtra(com.limelight.PcView.EXPECTED_HOST);
        if (invitationOnly) {
            ((TextView) findViewById(R.id.nnyc_add_title)).setText(R.string.nnyc_pair_by_code);
            ((TextView) findViewById(R.id.nnyc_add_field_label)).setText(R.string.nnyc_paste_invitation);
            ((TextView) findViewById(R.id.addPcButton)).setText(R.string.nnyc_submit_invitation);
            TextView hint = findViewById(R.id.nnyc_add_hint);
            hint.setText(R.string.nnyc_pair_methods);
            hint.setVisibility(View.VISIBLE);
        }
        findViewById(R.id.nnyc_add_back).setOnClickListener(v -> finish());
        sizeFormForWindow();
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            View content = findViewById(android.R.id.content);
            content.setOnApplyWindowInsetsListener((view, insets) -> {
                Insets safe = insets.getInsets(WindowInsets.Type.systemBars()
                        | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
                view.setPadding(safe.left, safe.top, safe.right, safe.bottom);
                return insets;
            });
            content.requestApplyInsets();
        }
        hostText.setOnEditorActionListener(new TextView.OnEditorActionListener() {
            @Override
            public boolean onEditorAction(TextView textView, int actionId, KeyEvent keyEvent) {
                if (actionId == EditorInfo.IME_ACTION_DONE ||
                        (keyEvent != null &&
                                keyEvent.getAction() == KeyEvent.ACTION_DOWN &&
                                keyEvent.getKeyCode() == KeyEvent.KEYCODE_ENTER)) {
                    return handleDoneEvent();
                }
                else if (actionId == EditorInfo.IME_ACTION_PREVIOUS) {
                    // This is how the Fire TV dismisses the keyboard
                    InputMethodManager imm = (InputMethodManager)getSystemService(Context.INPUT_METHOD_SERVICE);
                    imm.hideSoftInputFromWindow(hostText.getWindowToken(), 0);
                    return false;
                }

                return false;
            }
        });

        findViewById(R.id.addPcButton).setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View view) {
                handleDoneEvent();
            }
        });

        View scanButton = findViewById(R.id.nnyc_scan_host);
        boolean hasCamera = getPackageManager().hasSystemFeature(PackageManager.FEATURE_CAMERA_ANY);
        if (hasCamera) {
            scanButton.setOnClickListener(view -> openScannerWithPermission());
        } else {
            scanButton.setVisibility(View.GONE);
        }

        // Bind to the ComputerManager service
        bindService(new Intent(AddComputerManually.this,
                    ComputerManagerService.class), serviceConnection, Service.BIND_AUTO_CREATE);
        if (invitationOnly && hasCamera && savedInstanceState == null) {
            scanButton.post(() -> {
                if (!isFinishing()) openScannerWithPermission();
            });
        }
    }

    @Override
    public void onConfigurationChanged(Configuration configuration) {
        super.onConfigurationChanged(configuration);
        UiHelper.styleDeviceBars(this);
        sizeFormForWindow();
    }

    private void sizeFormForWindow() {
        View form = findViewById(R.id.nnyc_add_form);
        ViewGroup.LayoutParams params = form.getLayoutParams();
        params.width = getResources().getConfiguration().screenWidthDp >= 600
                ? Math.round(520 * getResources().getDisplayMetrics().density)
                : ViewGroup.LayoutParams.MATCH_PARENT;
        form.setLayoutParams(params);
    }

    private void openScannerWithPermission() {
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA)
                == PackageManager.PERMISSION_GRANTED) {
            openScanner();
        } else {
            ActivityCompat.requestPermissions(this, new String[] { Manifest.permission.CAMERA }, REQUEST_CAMERA);
        }
    }

    private void openScanner() {
        try {
            new IntentIntegrator(this)
                    .setCaptureActivity(HostQrActivity.class)
                    .setDesiredBarcodeFormats(IntentIntegrator.QR_CODE)
                    .setBeepEnabled(false)
                    .setOrientationLocked(false)
                    .initiateScan();
        } catch (ActivityNotFoundException | SecurityException e) {
            Toast.makeText(this, R.string.nnyc_camera_unavailable, Toast.LENGTH_LONG).show();
        }
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != REQUEST_CAMERA || isFinishing()) {
            return;
        }
        if (grantResults.length > 0 && grantResults[0] == PackageManager.PERMISSION_GRANTED) {
            openScanner();
            return;
        }
        new AlertDialog.Builder(this)
                .setMessage(R.string.nnyc_camera_permission)
                .setNegativeButton(android.R.string.cancel, null)
                .setPositiveButton(R.string.nnyc_application_settings, (dialog, which) -> {
                    try {
                        startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                                android.net.Uri.fromParts("package", getPackageName(), null)));
                    } catch (ActivityNotFoundException ignored) {
                        Toast.makeText(this, R.string.nnyc_camera_unavailable, Toast.LENGTH_LONG).show();
                    }
                })
                .show();
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        IntentResult result = IntentIntegrator.parseActivityResult(requestCode, resultCode, data);
        if (result == null) {
            super.onActivityResult(requestCode, resultCode, data);
            return;
        }
        if (result.getContents() == null) {
            return;
        }
        String rawCode = result.getContents();
        AssistedPairingCode pairingCode = AssistedPairingCode.parse(rawCode);
        if (invitationOnly && pairingCode == null) {
            showInvitationRequired();
            return;
        }
        scannedPairingCode = pairingCode == null ? null : rawCode;
        String authority = pairingCode == null ? HostCode.parse(rawCode) : pairingCode.authority;
        if (authority == null) {
            Toast.makeText(this, R.string.nnyc_invalid_host_code, Toast.LENGTH_LONG).show();
            return;
        }
        hostText.setText(authority);
        if (pairingCode != null) handleDoneEvent();
    }

    private void showInvitationRequired() {
        Toast.makeText(this, R.string.nnyc_invitation_required, Toast.LENGTH_LONG).show();
    }

    // Returns true if the event should be eaten
    private boolean handleDoneEvent() {
        String hostAddress = hostText.getText().toString().trim();

        if (hostAddress.length() == 0) {
            if (invitationOnly) showInvitationRequired();
            else Toast.makeText(this, R.string.addpc_enter_ip, Toast.LENGTH_LONG).show();
            return true;
        }

        String pairingRaw = scannedPairingCode;
        AssistedPairingCode pairing = AssistedPairingCode.parse(pairingRaw);
        if (hostAddress.regionMatches(true, 0, "nnyc:", 0, 5)) {
            pairingRaw = hostAddress;
            pairing = AssistedPairingCode.parse(pairingRaw);
            hostAddress = pairing == null ? HostCode.parse(hostAddress) : pairing.authority;
            if (hostAddress == null) {
                Toast.makeText(this, R.string.nnyc_invalid_host_code, Toast.LENGTH_LONG).show();
                return true;
            }
        }
        boolean usePairingCode = pairing != null && pairing.authority.equals(hostAddress);
        if (invitationOnly && !usePairingCode) {
            showInvitationRequired();
            return true;
        }
        if (usePairingCode && !pairing.isFresh(System.currentTimeMillis() / 1000)) {
            scannedPairingCode = null;
            hostText.setText("");
            Toast.makeText(this, R.string.nnyc_pair_code_expired, Toast.LENGTH_LONG).show();
            return true;
        }
        computersToAdd.add(new AddRequest(hostAddress, usePairingCode ? pairingRaw : null));
        return true;
    }
}
