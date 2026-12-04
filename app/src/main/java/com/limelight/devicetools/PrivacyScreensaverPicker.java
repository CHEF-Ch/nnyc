package com.limelight.devicetools;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.util.LruCache;
import android.view.ContextThemeWrapper;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;
import android.widget.AbsListView;
import android.widget.BaseAdapter;
import android.widget.FrameLayout;
import android.widget.GridView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import androidx.core.content.ContextCompat;
import com.limelight.R;

import java.io.IOException;
import java.util.HashSet;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.function.Consumer;

public final class PrivacyScreensaverPicker {
    private PrivacyScreensaverPicker() {}

    public static void show(Activity activity, int theme, String uuid, String address,
                            PrivacyScreensaverCatalog catalog, Consumer<String> select) {
        Context styled = new ContextThemeWrapper(activity, theme);
        int windowWidth = styled.getResources().getConfiguration().screenWidthDp;
        int windowHeight = styled.getResources().getConfiguration().screenHeightDp;
        int count = catalog.files().length;
        if (count == 0) {
            new AlertDialog.Builder(activity, theme).setTitle(R.string.nnyc_privacy_change)
                    .setMessage(R.string.nnyc_privacy_gallery_empty)
                    .setPositiveButton(android.R.string.ok, null).show();
            return;
        }
        int columns = Math.max(1, Math.min(Math.min(4, count), (windowWidth - 60) / 145));
        int rows = (count + columns - 1) / columns;
        int width = Math.min(windowWidth - 20, Math.max(280, 178 * columns + 32));
        int height = Math.min(106 * rows + 10, Math.max(106, windowHeight - 165));
        var dialog = new AlertDialog.Builder(activity, theme).setTitle(R.string.nnyc_privacy_change)
                .setNegativeButton(android.R.string.cancel, null).create();
        var content = previews(activity, styled, uuid, address, catalog, columns, height, false, name -> {
            dialog.dismiss();
            select.accept(name);
        });
        content.setPadding(dp(styled, 14), dp(styled, 5), dp(styled, 14), 0);
        dialog.setView(content);
        dialog.show();
        if (dialog.getWindow() != null) dialog.getWindow().setLayout(dp(styled, width), ViewGroup.LayoutParams.WRAP_CONTENT);
    }

    public static View inline(Activity activity, String uuid, String address, PrivacyScreensaverCatalog catalog,
                              int width, Consumer<String> select) {
        int count = catalog.files().length;
        if (count == 0) {
            var message = new TextView(activity, null, 0, R.style.NnycPanelSection);
            message.setText(R.string.nnyc_privacy_gallery_empty);
            return message;
        }
        int columns = Math.max(1, Math.min(Math.min(count, 3), width / dp(activity, 103)));
        int rows = Math.min(2, (count + columns - 1) / columns);
        return previews(activity, activity, uuid, address, catalog, columns, 106 * rows, true, select);
    }

    private static LinearLayout previews(Activity activity, Context styled, String uuid, String address,
                                         PrivacyScreensaverCatalog catalog, int columns, int height,
                                         boolean inline, Consumer<String> select) {
        var content = new LinearLayout(styled);
        content.setOrientation(LinearLayout.VERTICAL);
        var grid = new GridView(styled);
        grid.setNumColumns(columns);
        grid.setStretchMode(GridView.STRETCH_COLUMN_WIDTH);
        grid.setHorizontalSpacing(dp(styled, 8));
        grid.setVerticalSpacing(dp(styled, 8));
        grid.setSelector(android.R.color.transparent);
        content.addView(grid, ViewGroup.LayoutParams.MATCH_PARENT, dp(styled, height));
        int highlight = inline ? Color.WHITE
                : ContextCompat.getColor(styled, R.color.nnyc_home_action);
        var adapter = new PreviewAdapter(activity, new DeviceToolsClient(activity, uuid, address),
                catalog, highlight);
        grid.setAdapter(adapter);
        content.addOnAttachStateChangeListener(new View.OnAttachStateChangeListener() {
            @Override public void onViewAttachedToWindow(View view) { }
            @Override public void onViewDetachedFromWindow(View view) { adapter.close(); }
        });
        if (inline) grid.setOnTouchListener((view, event) -> {
            if (event.getActionMasked() == MotionEvent.ACTION_DOWN &&
                    (grid.canScrollVertically(1) || grid.canScrollVertically(-1))) {
                grid.getParent().requestDisallowInterceptTouchEvent(true);
            }
            return false;
        });
        grid.setOnItemClickListener((parent, view, position, id) -> {
            if (adapter.hasPreview(position)) select.accept(adapter.getItem(position));
            else adapter.retry(position);
        });
        return content;
    }

    private static int dp(Context context, int size) {
        return Math.round(size * context.getResources().getDisplayMetrics().density);
    }

    private static final class PreviewAdapter extends BaseAdapter implements AutoCloseable {
        private final Activity activity;
        private final DeviceToolsClient client;
        private final PrivacyScreensaverCatalog catalog;
        private final int highlight;
        private final ExecutorService worker = Executors.newSingleThreadExecutor();
        private final LruCache<Integer, Bitmap> previews = new LruCache<>(24);
        private final Set<Integer> requested = new HashSet<>();
        private final Set<Integer> failed = new HashSet<>();
        private boolean closed;

        PreviewAdapter(Activity activity, DeviceToolsClient client, PrivacyScreensaverCatalog catalog,
                       int highlight) {
            this.activity = activity;
            this.client = client;
            this.catalog = catalog;
            this.highlight = highlight;
        }

        @Override public int getCount() { return catalog.files().length; }
        @Override public String getItem(int position) { return catalog.files()[position]; }
        @Override public long getItemId(int position) { return position; }
        boolean hasPreview(int position) { return previews.get(position) != null; }

        void retry(int position) {
            if (closed || !failed.remove(position)) return;
            notifyDataSetChanged();
        }

        @Override public View getView(int position, View recycled, ViewGroup parent) {
            FrameLayout tile;
            if (recycled == null) {
                tile = new FrameLayout(activity);
                tile.setLayoutParams(new AbsListView.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(activity, 98)));
                int padding = dp(activity, 4);
                tile.setPadding(padding, padding, padding, padding);
                var image = new ImageView(activity);
                image.setScaleType(ImageView.ScaleType.FIT_CENTER);
                image.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
                tile.addView(image, new FrameLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
                var message = new TextView(activity);
                message.setGravity(Gravity.CENTER);
                message.setTextColor(Color.WHITE);
                message.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
                tile.addView(message, new FrameLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
            } else tile = (FrameLayout) recycled;

            String name = getItem(position);
            boolean selected = catalog.selected().equals(name);
            var border = new GradientDrawable();
            border.setCornerRadius(dp(activity, 9));
            border.setColor(0xFF252931);
            border.setStroke(dp(activity, selected ? 3 : 1), selected ? highlight : 0xFF59616E);
            tile.setBackground(border);
            tile.setSelected(selected);
            Bitmap preview = previews.get(position);
            ((ImageView) tile.getChildAt(0)).setImageBitmap(preview);
            var message = (TextView) tile.getChildAt(1);
            boolean unavailable = failed.contains(position);
            message.setText(unavailable ? R.string.nnyc_privacy_preview_failed : R.string.nnyc_privacy_preview_loading);
            message.setVisibility(preview == null ? View.VISIBLE : View.GONE);
            tile.setContentDescription(preview == null
                    ? activity.getString(R.string.nnyc_privacy_preview_description, name, message.getText()) : name);
            if (preview == null && !unavailable && !closed && requested.add(position)) loadPreview(position, name);
            return tile;
        }

        private void loadPreview(int position, String name) {
            worker.execute(() -> {
                try {
                    byte[] image = client.screensaverThumbnail(name);
                    Bitmap preview = BitmapFactory.decodeByteArray(image, 0, image.length);
                    if (preview == null) throw new IOException("Cannot decode a screensaver preview.");
                    activity.runOnUiThread(() -> {
                        if (closed) return;
                        requested.remove(position);
                        previews.put(position, preview);
                        notifyDataSetChanged();
                    });
                } catch (Exception ignored) {
                    activity.runOnUiThread(() -> {
                        if (closed) return;
                        requested.remove(position);
                        failed.add(position);
                        notifyDataSetChanged();
                    });
                }
            });
        }

        @Override public void close() {
            closed = true;
            client.close();
            worker.shutdownNow();
        }
    }
}
