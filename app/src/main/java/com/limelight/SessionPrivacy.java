package com.limelight;

import android.content.SharedPreferences;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;
import com.limelight.devicetools.DeviceToolsClient;
import com.limelight.devicetools.PrivacyLeaseState;
import com.limelight.devicetools.PrivacyLibraryActivity;
import com.limelight.devicetools.PrivacyScreensaverCatalog;
import com.limelight.devicetools.PrivacyScreensaverPicker;
import java.util.UUID;
import java.util.function.Consumer;
import org.json.JSONObject;

import static com.limelight.Game.EXTRA_HOST;
import static com.limelight.Game.EXTRA_PC_UUID;
import static com.limelight.Game.EXTRA_SERVER_CERT;

// One controller per stream. The menu can be dismissed without cancelling the heartbeat.
final class SessionPrivacy {
    private final Game game;

    SessionPrivacy(Game game) { this.game = game; }

    void onConnected(String uuid) {
        if (isPrivacyRemembered(uuid) && game.getIntent().hasExtra(EXTRA_SERVER_CERT))
            setPrivacyScreen(true, false, null);
    }

    boolean requested() { return sessionPrivacyRequested; }
    Thread end() { return releaseSessionPrivacy("privacy-end"); }

    private volatile boolean sessionPrivacyRequested;
    private final String privacySession = UUID.randomUUID().toString();
    private final PrivacyLeaseState privacyLease = new PrivacyLeaseState();
    private boolean privacyCommandPending;
    private boolean privacyLeaseLost;
    private void privacyWarning(String text) {
        TextView warning = game.findViewById(R.id.privacyWarning);
        if (warning == null) return;
        warning.setText(text);
        warning.setVisibility(text == null ? View.GONE : View.VISIBLE);
    }
    private volatile Thread privacyHeartbeat;
    private LinearLayout newSessionSection() {
        LinearLayout content = new LinearLayout(game);
        content.setOrientation(LinearLayout.VERTICAL);
        return content;
    }

    void openPrivacyTools(SessionPanel panel) {
        String uuid = game.getIntent().getStringExtra(EXTRA_PC_UUID);
        String address = game.getIntent().getStringExtra(EXTRA_HOST);
        if (uuid == null || address == null || !game.getIntent().hasExtra(EXTRA_SERVER_CERT)) {
            Toast.makeText(game, R.string.nnyc_tools_host_unavailable, Toast.LENGTH_LONG).show();
            return;
        }
        LinearLayout content = newSessionSection();
        content.addView(SessionPanel.caption(game, R.string.nnyc_privacy_loading));
        panel.show(R.id.nnyc_panel_privacy, content);
        loadPrivacyTools(panel, content, uuid, address);
    }

    private void loadPrivacyTools(SessionPanel panel, LinearLayout content, String uuid, String address) {
        if (!game.streamConnected() || !panel.contains(content)) return;
        Consumer<Exception> failed = error -> {
            if (!panel.contains(content)) return;
            content.removeAllViews();
            TextView message = SessionPanel.caption(game, R.string.nnyc_tools_host_unavailable);
            message.setText(DeviceToolsClient.describeFailure(game, error));
            content.addView(message);
            Button retry = SessionPanel.button(game, R.string.nnyc_privacy_retry);
            content.addView(retry);
            retry.setOnClickListener(view -> openPrivacyTools(panel));
            panel.refresh();
        };
        if (!requestPrivacy("privacy-list", null, response -> {
            if (!panel.contains(content)) return;
            try { bindPrivacyTools(panel, content, uuid, address, PrivacyScreensaverCatalog.read(response)); }
            catch (org.json.JSONException e) { failed.accept(e); }
        }, failed)) content.postDelayed(() -> loadPrivacyTools(panel, content, uuid, address), 250);
    }

    private void bindPrivacyTools(SessionPanel panel, LinearLayout content, String uuid, String address,
                                  PrivacyScreensaverCatalog catalog) {
        content.removeAllViews();
        boolean remembered = isPrivacyRemembered(uuid);
        boolean active = catalog.active();
        boolean enabled = active;
        SessionPrivacyOptions options = new SessionPrivacyOptions(active, remembered, privacyLeaseLost);
        Button toggle = SessionPanel.button(game, options.toggleLabel());
        toggle.setSelected(active);
        content.addView(toggle);
        TextView privacyState = SessionPanel.caption(game, R.string.nnyc_privacy_state);
        privacyState.setText(game.getString(R.string.nnyc_privacy_state,
                game.getString(options.preferenceLabel()), game.getString(options.activeLabel())));
        content.addView(privacyState);
        Runnable reload = () -> {
            if (panel.contains(content)) openPrivacyTools(panel);
        };
        toggle.setOnClickListener(view -> setPrivacyScreen(!enabled, true, reload));
        if (options.offersRetry()) {
            if (options.showsRecoveryNotice()) content.addView(SessionPanel.caption(game, R.string.nnyc_privacy_recovered));
            Button retry = SessionPanel.button(game, R.string.nnyc_privacy_retry);
            content.addView(retry);
            retry.setOnClickListener(view -> setPrivacyScreen(true, false, reload));
        }

        Button change = SessionPanel.button(game, R.string.nnyc_privacy_change);
        content.addView(change);
        change.setOnClickListener(view -> {
            LinearLayout gallery = newSessionSection();
            Button back = SessionPanel.button(game, R.string.nnyc_tools_privacy);
            gallery.addView(back);
            back.setOnClickListener(ignored -> openPrivacyTools(panel));
            gallery.addView(PrivacyScreensaverPicker.inline(game, uuid, address, catalog, panel.detailsWidth(), name ->
                    requestPrivacy("privacy-select", name, response -> {
                        if (panel.contains(gallery)) openPrivacyTools(panel);
                    })));
            panel.show(R.id.nnyc_panel_privacy, gallery);
        });

        boolean lock = lockAfterPrivacyDisconnect(uuid);
        Button lockToggle = SessionPanel.button(game, lock ? R.string.nnyc_privacy_lock_enabled : R.string.nnyc_privacy_lock_disabled);
        lockToggle.setSelected(lock);
        content.addView(lockToggle);
        if (lock) content.addView(SessionPanel.caption(game, R.string.nnyc_privacy_lock_explanation));
        lockToggle.setOnClickListener(view -> {
            Runnable save = () -> {
                privacyPreferences().edit().putBoolean(uuid, !lock).apply();
                reload.run();
            };
            if (sessionPrivacyRequested) requestPrivacy(lock ? "privacy-lock-off" : "privacy-lock-on", null, result -> save.run());
            else save.run();
        });
        Button add = SessionPanel.button(game, R.string.nnyc_privacy_add);
        content.addView(add);
        content.addView(SessionPanel.caption(game, R.string.nnyc_privacy_add_after_stream));
        add.setOnClickListener(view -> {
            panel.window.dismiss();
            game.startActivity(PrivacyLibraryActivity.intent(game, uuid, address));
        });
        panel.refresh();
    }

    private SharedPreferences privacyPreferences() {
        return game.getSharedPreferences("nnyc-privacy", android.content.Context.MODE_PRIVATE);
    }

    private boolean lockAfterPrivacyDisconnect(String uuid) {
        return uuid != null && privacyPreferences().getBoolean(uuid, false);
    }

    private boolean isPrivacyRemembered(String uuid) {
        return uuid != null && privacyPreferences().getBoolean(uuid + ".remember", false);
    }

    void setPrivacyScreen(boolean enable, boolean remember, Runnable onChanged) {
        if (!game.streamConnected() || privacyCommandPending) return;
        String uuid = game.getIntent().getStringExtra(EXTRA_PC_UUID);
        if (enable) {
            sessionPrivacyRequested = true;
            privacyLease.requested();
        }
        boolean lock = lockAfterPrivacyDisconnect(uuid);
        String operation = enable ? (lock ? "privacy-on-lock" : "privacy-on") : "privacy-off";
        requestPrivacy(operation, null, result -> {
            boolean stillOn = "on".equals(result.optString("state"));
            sessionPrivacyRequested = stillOn;
            privacyLease.renewalSucceeded(stillOn);
            privacyLeaseLost = false;
            privacyWarning(null);
            if (remember && uuid != null) {
                privacyPreferences().edit().putBoolean(uuid + ".remember", sessionPrivacyRequested).apply();
            }
            stopPrivacyHeartbeat();
            if (stillOn) startPrivacyHeartbeat(uuid, game.getIntent().getStringExtra(EXTRA_HOST));
            if (onChanged != null) onChanged.run();
        });
    }

    // The cover belongs to the stream, independently of SurfaceView attachment,
    // menu requests and UI callbacks. Only the current worker can change its state.
    private void startPrivacyHeartbeat(String uuid, String address) {
        Thread worker = new Thread(() -> {
            Thread self = Thread.currentThread();
            long delay = 10_000;
            while (privacyHeartbeat == self && game.streamConnected()) {
                try {
                    Thread.sleep(delay);
                } catch (InterruptedException stopped) {
                    return;
                }
                if (privacyHeartbeat != self || !game.streamConnected()) return;
                try (var client = new DeviceToolsClient(game.getApplicationContext(), uuid, address)) {
                    JSONObject result = client.command("privacy-renew", null, privacySession);
                    boolean active = "on".equals(result.getString("state"));
                    game.runOnUiThread(() -> {
                        if (privacyHeartbeat != self || !game.streamConnected()) return;
                        sessionPrivacyRequested = privacyLease.renewalSucceeded(active);
                        privacyLeaseLost = !active;
                        privacyWarning(active ? null : game.getString(R.string.nnyc_privacy_recovered));
                        if (!active) stopPrivacyHeartbeat();
                    });
                    if (!active) return;
                    delay = 10_000;
                } catch (Exception error) {
                    delay = 2_000;
                    game.runOnUiThread(() -> {
                        if (privacyHeartbeat == self && game.streamConnected() && privacyLease.renewalFailed()) {
                            privacyWarning(game.getString(R.string.nnyc_privacy_renew_failed,
                                    DeviceToolsClient.describeFailure(game, error)));
                        }
                    });
                }
            }
        }, "nnyc-privacy-heartbeat");
        privacyHeartbeat = worker;
        worker.start();
    }

    private void stopPrivacyHeartbeat() {
        Thread worker = privacyHeartbeat;
        privacyHeartbeat = null;
        if (worker != null) worker.interrupt();
    }

    private void requestPrivacy(String operation, String name, Consumer<JSONObject> done) {
        requestPrivacy(operation, name, done, this::showPrivacyFailure);
    }

    private boolean requestPrivacy(String operation, String name, Consumer<JSONObject> done, Consumer<Exception> failed) {
        if (!game.streamConnected() || privacyCommandPending) return false;
        privacyCommandPending = true;
        String uuid = game.getIntent().getStringExtra(EXTRA_PC_UUID);
        String address = game.getIntent().getStringExtra(EXTRA_HOST);
        boolean startingPrivacy = "privacy-on".equals(operation) || "privacy-on-lock".equals(operation);
        new Thread(() -> {
            try (var client = new DeviceToolsClient(game.getApplicationContext(), uuid, address)) {
                JSONObject result = client.command(operation, name, privacySession);
                if (startingPrivacy && !game.streamConnected()) client.command("privacy-end", null, privacySession);
                game.runOnUiThread(() -> {
                    privacyCommandPending = false;
                    if (game.streamConnected() && !game.isFinishing() && !game.isDestroyed()) done.accept(result);
                });
            } catch (Exception e) {
                game.runOnUiThread(() -> {
                    privacyCommandPending = false;
                    if (!game.streamConnected() || game.isFinishing() || game.isDestroyed()) return;
                    if (startingPrivacy) {
                        releaseSessionPrivacy("privacy-off");
                        privacyLeaseLost = true;
                        privacyWarning(game.getString(R.string.nnyc_privacy_unconfirmed));
                    }
                    failed.accept(e);
                });
            }
        }, "nnyc-privacy").start();
        return true;
    }

    private void showPrivacyFailure(Exception problem) {
        Toast.makeText(game, DeviceToolsClient.describeFailure(game, problem), Toast.LENGTH_LONG).show();
    }

    private Thread releaseSessionPrivacy(String operation) {
        stopPrivacyHeartbeat();
        if (!sessionPrivacyRequested) return null;
        sessionPrivacyRequested = false;
        privacyLease.cleared();
        String uuid = game.getIntent().getStringExtra(EXTRA_PC_UUID);
        String address = game.getIntent().getStringExtra(EXTRA_HOST);
        if (uuid == null || address == null) return null;
        Thread release = new Thread(() -> {
            try (var client = new DeviceToolsClient(game.getApplicationContext(), uuid, address)) {
                client.command(operation, null, privacySession);
            } catch (Exception ignored) {
                // The host expires its own privacy lease if the controller is unreachable.
            }
        }, "nnyc-privacy-release");
        release.start();
        return release;
    }
}
