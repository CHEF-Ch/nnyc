package com.limelight;

import android.widget.TextView;
import com.limelight.devicetools.DeviceToolsClient;
import com.limelight.computers.ConnectionRoutes;
import org.json.JSONObject;

// Probe only while the session page is open. Never infer privacy from video or a saved preference.
final class SessionHealth implements AutoCloseable {
    private final Game game;
    private final SessionPanel panel;
    private final TextView label;
    private final Runnable poll = this::refresh;
    private DeviceToolsClient active;
    private boolean visible;

    SessionHealth(Game game, SessionPanel panel, TextView label) {
        this.game = game;
        this.panel = panel;
        this.label = label;
        label.setOnClickListener(view -> refresh());
    }

    void setVisible(boolean show) {
        if (!show) { close(); return; }
        visible = true;
        refresh();
    }

    private void refresh() {
        if (!visible || active != null || !game.streamConnected()) return;
        label.removeCallbacks(poll);
        String uuid = game.getIntent().getStringExtra(Game.EXTRA_PC_UUID);
        String address = game.getIntent().getStringExtra(Game.EXTRA_HOST);
        boolean tunnel = ConnectionRoutes.usesEmbeddedTunnel(game.getIntent());
        String route = game.getString(tunnel ? R.string.nnyc_health_tunnel : R.string.nnyc_health_direct);
        if (uuid == null || address == null || !game.getIntent().hasExtra(Game.EXTRA_SERVER_CERT)) {
            label.setText(game.getString(R.string.nnyc_health_unknown, route));
            return;
        }
        if (label.length() == 0) label.setText(game.getString(R.string.nnyc_health_checking, route));
        DeviceToolsClient client = new DeviceToolsClient(game.getApplicationContext(), uuid, address);
        active = client;
        new Thread(() -> {
            String detail;
            try (client) {
                JSONObject status = client.command("status");
                int privacy = switch (status.getString("state")) {
                    case "on", "trial" -> R.string.nnyc_privacy_active_on;
                    case "off" -> R.string.nnyc_privacy_active_off;
                    default -> R.string.nnyc_health_unverified;
                };
                int network = !status.has("easyTierRunning") ? R.string.nnyc_health_unverified :
                        status.getBoolean("easyTierRunning") ? R.string.nnyc_health_running : R.string.nnyc_health_idle;
                detail = game.getString(R.string.nnyc_health_result, route,
                        game.getString(privacy), game.getString(network));
            } catch (Exception ignored) {
                detail = game.getString(R.string.nnyc_health_unknown, route);
            }
            String message = detail;
            game.runOnUiThread(() -> {
                if (!visible || active != client) return;
                active = null;
                if (!game.streamConnected() || game.isDestroyed() || game.isFinishing()) return;
                label.setText(message);
                panel.refresh();
                label.postDelayed(poll, 10_000);
            });
        }, "nnyc-session-status").start();
    }

    @Override public void close() {
        visible = false;
        label.removeCallbacks(poll);
        if (active != null) { active.close(); active = null; }
        label.setText("");
    }
}
