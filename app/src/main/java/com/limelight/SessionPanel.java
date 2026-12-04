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
    private final LinearLayout extension;
    private final Button back;
    private final ScrollView details;
    private final int mainLeft;
    private final int top;
    private final int mainWidth;
    private final int maxHeight;
    private final SessionPanelLayout expandedLayout;
    private int expandedAction;

    final PopupWindow window;

    SessionPanel(View anchor, View main, int left, int top, int width, int height, int safeLeft, int safeRight) {
        this.anchor = anchor;
        this.main = main;
        mainLeft = left;
        this.top = top;
        mainWidth = width;
        maxHeight = height;
        Context context = main.getContext();
        expandedLayout = SessionPanelLayout.expanded(left, width, safeLeft, safeRight, height,
                dp(context, 248), dp(context, 320), dp(context, 420));

        frame = new LinearLayout(context);
        frame.setBackgroundResource(R.drawable.nnyc_panel_background);
        main.setBackground(null);
        frame.addView(main);
        extension = new LinearLayout(context);
        extension.setOrientation(LinearLayout.VERTICAL);
        extension.setFocusableInTouchMode(true);
        back = button(context, R.string.nnyc_settings_back);
        back.setVisibility(View.GONE);
        back.setOnClickListener(view -> collapse());
        var backParams = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        backParams.setMargins(dp(context, 10), dp(context, 6), dp(context, 10), 0);
        extension.addView(back, backParams);
        details = new ScrollView(context);
        details.setClipToPadding(false);
        details.setPadding(dp(context, 10), dp(context, 6), dp(context, 10), dp(context, 10));
        extension.addView(details, new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT, 1));
        extension.setVisibility(View.GONE);
        frame.addView(extension);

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
        ViewCompat.setAccessibilityPaneTitle(extension, trigger.getText());
        details.removeAllViews();
        details.addView(content);
        extension.setVisibility(View.VISIBLE);
        details.scrollTo(0, 0);
        refresh();
        if (opening) extension.requestFocus();
    }

    void collapse() {
        if (expandedAction == 0) return;
        View trigger = main.findViewById(expandedAction);
        trigger.setSelected(false);
        boolean focused = extension.hasFocus();
        expandedAction = 0;
        extension.setVisibility(View.GONE);
        details.removeAllViews();
        refresh();
        if (focused) trigger.requestFocus();
    }

    int detailsWidth() {
        return expandedLayout.detailsWidth() - details.getPaddingLeft() - details.getPaddingRight();
    }

    void refresh() {
        boolean expanded = expandedAction != 0;
        boolean onLeft = expanded && expandedLayout.sideBySide();
        boolean compactDetails = expanded && expandedLayout.detailsOnly();
        int detailsWidth = expandedLayout.detailsWidth();
        main.setVisibility(compactDetails ? View.GONE : View.VISIBLE);
        back.setVisibility(compactDetails ? View.VISIBLE : View.GONE);
        frame.setOrientation(onLeft ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);
        if (onLeft && frame.indexOfChild(extension) != 0) frame.bringChildToFront(main);
        if (!onLeft && frame.indexOfChild(main) != 0) frame.bringChildToFront(extension);

        int mainHeight = compactDetails ? 0 : measuredHeight(main, mainWidth, maxHeight);
        int detailsHeight = expanded ? measuredHeight(extension, detailsWidth, maxHeight) : 0;
        if (expanded && !onLeft && mainHeight + detailsHeight > maxHeight) {
            mainHeight = Math.min(mainHeight, maxHeight / 2);
            detailsHeight = Math.min(detailsHeight, maxHeight - mainHeight);
        }
        main.setLayoutParams(new LinearLayout.LayoutParams(mainWidth, mainHeight));
        extension.setLayoutParams(new LinearLayout.LayoutParams(detailsWidth, detailsHeight));
        int width = mainWidth + (onLeft ? detailsWidth : 0);
        int height = onLeft ? Math.max(mainHeight, detailsHeight) : mainHeight + detailsHeight;
        if (window.isShowing()) {
            window.update(anchor, onLeft ? expandedLayout.mainLeft() - detailsWidth : mainLeft,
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
