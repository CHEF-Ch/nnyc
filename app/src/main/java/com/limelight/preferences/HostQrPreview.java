package com.limelight.preferences;

import android.content.Context;
import android.graphics.Rect;
import android.util.AttributeSet;

import com.journeyapps.barcodescanner.BarcodeView;

public final class HostQrPreview extends BarcodeView {
    public HostQrPreview(Context context, AttributeSet attrs) {
        super(context, attrs);
    }

    @Override
    protected Rect calculateFramingRect(Rect container, Rect surface) {
        Rect frame = super.calculateFramingRect(container, surface);
        int maxSize = Math.round(336 * getResources().getDisplayMetrics().density);
        int side = Math.min(maxSize, Math.min(frame.width(), frame.height()));
        if (side <= 0) {
            return frame;
        }
        int left = frame.centerX() - side / 2;
        int top = frame.centerY() - side / 2;
        return new Rect(left, top, left + side, top + side);
    }
}
