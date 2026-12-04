package com.limelight.preferences;

import android.view.View;

import androidx.core.graphics.Insets;
import androidx.core.view.ViewCompat;
import androidx.core.view.WindowInsetsCompat;

import com.journeyapps.barcodescanner.CaptureActivity;
import com.journeyapps.barcodescanner.DecoratedBarcodeView;
import com.limelight.R;
import com.limelight.utils.UiHelper;

public final class HostQrActivity extends CaptureActivity {
    @Override
    protected DecoratedBarcodeView initializeContent() {
        UiHelper.setLocale(this);
        setContentView(R.layout.activity_host_qr);
        UiHelper.styleDeviceBars(this);

        View root = findViewById(R.id.nnyc_qr_root);
        ViewCompat.setOnApplyWindowInsetsListener(root, (view, insets) -> {
            Insets safe = insets.getInsets(WindowInsetsCompat.Type.systemBars()
                    | WindowInsetsCompat.Type.displayCutout()
                    | WindowInsetsCompat.Type.mandatorySystemGestures());
            view.setPadding(safe.left, safe.top, safe.right, safe.bottom);
            return insets;
        });
        ViewCompat.requestApplyInsets(root);
        findViewById(R.id.nnyc_qr_back).setOnClickListener(view -> finish());
        return findViewById(R.id.nnyc_qr_preview);
    }
}
