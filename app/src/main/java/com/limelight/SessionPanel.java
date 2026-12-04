package com.limelight;

import android.content.Context;
import android.graphics.Color;
import android.graphics.drawable.ColorDrawable;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.PopupWindow;
import android.widget.ScrollView;
import android.widget.TextView;

import androidx.core.view.ViewCompat;

final class SessionPanel {
    private final View anchor;
    private final View main;
    private final LinearLayout frame;
    private final ScrollView details;
    private final int mainLeft;
    private final int top;
    private final int mainWidth;
    private final int maxHeight;
    private final int detailsWidth;
    private final boolean fitsOnLeft;
    private int expandedAction;

    final PopupWindow window;

    SessionPanel(View anchor, View main, int left, int top, int width, int height, int safeLeft) {
        this.anchor = anchor;
        this.main = main;
        mainLeft = left;
        this.top = top;
        mainWidth = width;
        maxHeight = height;
        Context context = main.getContext();
        fitsOnLeft = left - safeLeft >= dp(context, 264);
        detailsWidth = fitsOnLeft ? Math.min(dp(context, 320), left - safeLeft) : width;

        frame = new LinearLayout(context);
        frame.setBackgroundResource(R.drawable.nnyc_panel_background);
        main.setBackground(null);
        frame.addView(main);
        details = new ScrollView(context);
        details.setFocusableInTouchMode(true);
        details.setClipToPadding(false);
        details.setPadding(dp(context, 10), dp(context, 6), dp(context, 10), dp(context, 10));
        details.setVisibility(View.GONE);
        frame.addView(details);

        window = new PopupWindow(frame, width, 0, true);
        window.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        window.setOutsideTouchable(true);
        window.setElevation(dp(context, 16));
    }

    boolean isExpanded(int action) {
        return expandedAction == action;
    }

    boolean contains(View content) {
        return window.isShowing() && details.getChildAt(0) == content;
    }

    void show(int action, View content) {
        boolean opening = expandedAction != action;
        if (expandedAction != 0) main.findViewById(expandedAction).setSelected(false);
        expandedAction = action;
        Button trigger = main.findViewById(action);
        trigger.setSelected(true);
        ViewCompat.setAccessibilityPaneTitle(details, trigger.getText());
        details.removeAllViews();
        details.addView(content);
        details.setVisibility(View.VISIBLE);
        details.scrollTo(0, 0);
        refresh();
        if (opening) details.requestFocus();
    }

    void collapse() {
        if (expandedAction == 0) return;
        View trigger = main.findViewById(expandedAction);
        trigger.setSelected(false);
        if (details.hasFocus()) trigger.requestFocus();
        expandedAction = 0;
        details.setVisibility(View.GONE);
        details.removeAllViews();
        refresh();
    }

    int detailsWidth() {
        return detailsWidth - details.getPaddingLeft() - details.getPaddingRight();
    }

    void refresh() {
        boolean expanded = expandedAction != 0;
        boolean onLeft = expanded && fitsOnLeft;
        frame.setOrientation(onLeft ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);
        if (onLeft && frame.indexOfChild(details) != 0) frame.bringChildToFront(main);
        if (!onLeft && frame.indexOfChild(main) != 0) frame.bringChildToFront(details);

        int mainHeight = measuredHeight(main, mainWidth, maxHeight);
        int detailsHeight = expanded ? measuredHeight(details, detailsWidth, maxHeight) : 0;
        if (expanded && !onLeft && mainHeight + detailsHeight > maxHeight) {
            mainHeight = Math.min(mainHeight, maxHeight / 2);
            detailsHeight = Math.min(detailsHeight, maxHeight - mainHeight);
        }
        main.setLayoutParams(new LinearLayout.LayoutParams(mainWidth, mainHeight));
        details.setLayoutParams(new LinearLayout.LayoutParams(detailsWidth, detailsHeight));
        int width = mainWidth + (onLeft ? detailsWidth : 0);
        int height = onLeft ? Math.max(mainHeight, detailsHeight) : mainHeight + detailsHeight;
        if (window.isShowing()) {
            window.update(anchor, mainLeft - (onLeft ? detailsWidth : 0),
                    top - anchor.getHeight(), width, height);
        } else {
            window.setWidth(width);
            window.setHeight(height);
        }
    }

    void open() {
        // Anchor inside the streaming content, including Android freeform windows.
        window.showAsDropDown(anchor, mainLeft, top - anchor.getHeight(), Gravity.LEFT);
    }

    private static int measuredHeight(View view, int width, int limit) {
        view.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(limit, View.MeasureSpec.AT_MOST));
        return view.getMeasuredHeight();
    }

    static int dp(Context context, int value) {
        return Math.round(value * context.getResources().getDisplayMetrics().density);
    }

    static TextView caption(Context context, int text) {
        TextView view = new TextView(context, null, 0, R.style.NnycPanelSection);
        view.setText(text);
        return view;
    }

    static Button button(Context context, int text) {
        Button view = new Button(context, null, 0, R.style.NnycPanelAction);
        view.setText(text);
        return view;
    }
}
