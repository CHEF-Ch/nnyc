package com.limelight;

import android.content.Intent;
import android.view.View;
import android.widget.LinearLayout;
import android.widget.Toast;
import com.limelight.preferences.HostStreamPreset;
import com.limelight.preferences.PreferenceConfiguration;

import static com.limelight.Game.EXTRA_PC_UUID;
import static com.limelight.Game.EXTRA_PRESERVE_RUNNING_APP;

// Manual reconnects re-evaluate the route. Decoder retries preserve it and advance the preset.
final class StreamRestart {
    private final Game game;
    private int nextQualityIndex = -1;
    private static final String EXTRA_QUALITY_INDEX = "NnycQualityIndex";
    private static final String EXTRA_QUALITY_ATTEMPTS = "NnycQualityAttempts";
    private static final int MAX_QUALITY_RETRIES = 4;

    StreamRestart(Game game) { this.game = game; }

    void applyPreset(PreferenceConfiguration config, boolean tunneled) {
        Intent intent = game.getIntent();
        String uuid = intent.getStringExtra(EXTRA_PC_UUID);
        nextQualityIndex = HostStreamPreset.apply(game, uuid, config, intent.getIntExtra(EXTRA_QUALITY_INDEX, 0), tunneled);
    }

    boolean tryLowerQuality() {
        int attempts = game.getIntent().getIntExtra(EXTRA_QUALITY_ATTEMPTS, 0);
        if (nextQualityIndex == -1 || attempts >= MAX_QUALITY_RETRIES) return false;
        Intent next = new Intent(game.getIntent());
        next.putExtra(EXTRA_QUALITY_INDEX, nextQualityIndex);
        next.putExtra(EXTRA_QUALITY_ATTEMPTS, attempts + 1);
        restartStream(next);
        return true;
    }

    void bind(View panel, SessionPanel sessionPanel) {
        panel.findViewById(R.id.nnyc_panel_reconnect).setOnClickListener(v -> {
            sessionPanel.window.dismiss();
            restartCurrentStream();
        });
        panel.findViewById(R.id.nnyc_panel_quality).setOnClickListener(v -> {
            int action = R.id.nnyc_panel_quality;
            if (sessionPanel.isExpanded(action)) { sessionPanel.collapse(); return; }
            String uuid = game.getIntent().getStringExtra(EXTRA_PC_UUID);
            if (uuid == null) return;
            LinearLayout content = new LinearLayout(game);
            content.setOrientation(LinearLayout.VERTICAL);
            HostStreamPreset.populateInline(game, content, uuid, sessionPanel::refresh, sessionPanel::collapse, () -> {
                sessionPanel.window.dismiss();
                restartCurrentStream();
            });
            sessionPanel.show(action, content);
        });
    }

    private void restartCurrentStream() {
        if (!game.streamConnected()) return;
        Intent next = new Intent(game.getIntent());
        next.removeExtra(EXTRA_QUALITY_INDEX);
        next.removeExtra(EXTRA_QUALITY_ATTEMPTS);
        restartStream(next);
    }

    private void restartStream(Intent next) {
        next.putExtra(EXTRA_PRESERVE_RUNNING_APP, true);
        game.prepareRestart(() -> {
            boolean ready = next.hasExtra(EXTRA_QUALITY_ATTEMPTS) ||
                    com.limelight.computers.ConnectionRoutes.refresh(game.getApplicationContext(), next);
            game.runOnUiThread(() -> {
                if (game.isFinishing() || game.isDestroyed()) return;
                // Game is singleTask. Retire this instance before opening its replacement.
                boolean launch = game.sessionVisible() && ready;
                game.finish();
                if (launch) game.startActivity(next);
                else if (!ready) Toast.makeText(game, R.string.pair_pc_offline, Toast.LENGTH_LONG).show();
            });
        });
    }
}
