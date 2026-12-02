package com.limelight.grid;

import android.content.Context;
import android.view.View;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.ProgressBar;
import android.widget.TextView;

import com.limelight.PcView;
import com.limelight.R;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.PairingManager;
import com.limelight.preferences.PreferenceConfiguration;

import java.util.Collections;
import java.util.Comparator;
import java.util.function.Consumer;

public class PcGridAdapter extends GenericGridAdapter<PcView.ComputerObject> {

    private final Consumer<PcView.ComputerObject> openDesktop;
    private final Consumer<PcView.ComputerObject> pair;

    public PcGridAdapter(Context context, PreferenceConfiguration prefs,
                         Consumer<PcView.ComputerObject> openDesktop, Consumer<PcView.ComputerObject> pair) {
        super(context, getLayoutIdForPreferences(prefs));
        this.openDesktop = openDesktop;
        this.pair = pair;
    }

    private static int getLayoutIdForPreferences(PreferenceConfiguration prefs) {
        return R.layout.pc_grid_item;
    }

    public void updateLayoutWithPreferences(Context context, PreferenceConfiguration prefs) {
        // This will trigger the view to reload with the new layout
        setLayoutId(getLayoutIdForPreferences(prefs));
    }

    public void addComputer(PcView.ComputerObject computer) {
        itemList.add(computer);
        sortList();
    }

    private void sortList() {
        Collections.sort(itemList, new Comparator<PcView.ComputerObject>() {
            @Override
            public int compare(PcView.ComputerObject lhs, PcView.ComputerObject rhs) {
                return lhs.details.name.toLowerCase().compareTo(rhs.details.name.toLowerCase());
            }
        });
    }

    public boolean removeComputer(PcView.ComputerObject computer) {
        return itemList.remove(computer);
    }

    @Override
    public void populateView(View parentView, ImageView imgView, ProgressBar prgView, TextView txtView, ImageView overlayView, PcView.ComputerObject obj) {
        var details = obj.details;
        boolean online = details.state == ComputerDetails.State.ONLINE;
        boolean paired = details.pairState == PairingManager.PairState.PAIRED;
        TextView statusView = parentView.findViewById(R.id.nnyc_pc_status);
        int status = online ? (paired ? R.string.nnyc_status_connected : R.string.nnyc_status_needs_pairing)
                : (details.state == ComputerDetails.State.OFFLINE ? R.string.pcview_menu_header_offline
                : R.string.pcview_menu_header_unknown);
        statusView.setText(status);
        int color = online ? (paired ? R.color.nnyc_home_online : R.color.nnyc_home_attention) : R.color.nnyc_home_secondary;
        statusView.setTextColor(androidx.core.content.ContextCompat.getColor(context, color));

        TextView address = parentView.findViewById(R.id.nnyc_pc_address);
        boolean showsAddress = online && details.activeAddress != null;
        address.setVisibility(showsAddress ? View.VISIBLE : View.GONE);
        address.setText(showsAddress ? details.activeAddress.address : "");

        Button primary = parentView.findViewById(R.id.nnyc_open_desktop);
        primary.setVisibility(online ? View.VISIBLE : View.GONE);
        primary.setText(paired ? R.string.nnyc_open_desktop : R.string.nnyc_pair_device);
        primary.setOnClickListener(!online ? null : v -> (paired ? openDesktop : pair).accept(obj));
        parentView.findViewById(R.id.nnyc_pc_manage).setOnClickListener(v -> parentView.showContextMenu());

        imgView.setImageResource(R.drawable.ic_computer);
        if (obj.details.state == ComputerDetails.State.ONLINE) {
            imgView.setAlpha(1.0f);
        }
        else {
            imgView.setAlpha(0.4f);
        }

        if (obj.details.state == ComputerDetails.State.UNKNOWN) {
            prgView.setVisibility(View.VISIBLE);
        }
        else {
            prgView.setVisibility(View.INVISIBLE);
        }

        txtView.setText(obj.details.name);
        if (obj.details.state == ComputerDetails.State.ONLINE) {
            txtView.setAlpha(1.0f);
        }
        else {
            txtView.setAlpha(0.4f);
        }

        if (obj.details.state == ComputerDetails.State.OFFLINE) {
            overlayView.setImageResource(R.drawable.ic_pc_offline);
            overlayView.setAlpha(0.4f);
            overlayView.setVisibility(View.VISIBLE);
        }
        // We must check if the status is exactly online and unpaired
        // to avoid colliding with the loading spinner when status is unknown
        else if (obj.details.state == ComputerDetails.State.ONLINE &&
                obj.details.pairState == PairingManager.PairState.NOT_PAIRED) {
            overlayView.setImageResource(R.drawable.ic_lock);
            overlayView.setAlpha(1.0f);
            overlayView.setVisibility(View.VISIBLE);
        }
        else {
            overlayView.setVisibility(View.GONE);
        }
    }
}
