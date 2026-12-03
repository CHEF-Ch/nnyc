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
import com.limelight.preferences.HostStreamPreset;

import java.util.ArrayList;
import java.util.Comparator;
import java.util.Objects;
import java.util.function.BiConsumer;
import java.util.function.Consumer;

public class PcGridAdapter extends GenericGridAdapter<PcView.ComputerObject> {

    private final Consumer<PcView.ComputerObject> openDesktop;
    private final Consumer<PcView.ComputerObject> pair;
    private final Consumer<PcView.ComputerObject> apps;
    private final BiConsumer<View, PcView.ComputerObject> manage;
    private final ArrayList<PcView.ComputerObject> visibleHosts = new ArrayList<>();
    private boolean onlineOnly;
    private boolean tabletList;
    private String selectedTabletDevice;

    public PcGridAdapter(Context context, PreferenceConfiguration prefs,
                         Consumer<PcView.ComputerObject> openDesktop, Consumer<PcView.ComputerObject> pair,
                         Consumer<PcView.ComputerObject> apps, BiConsumer<View, PcView.ComputerObject> manage) {
        super(context, getLayoutIdForPreferences(prefs));
        this.openDesktop = openDesktop;
        this.pair = pair;
        this.apps = apps;
        this.manage = manage;
    }

    private static int getLayoutIdForPreferences(PreferenceConfiguration prefs) {
        return R.layout.pc_grid_item;
    }

    public void updateLayoutWithPreferences(Context context, PreferenceConfiguration prefs) {
        // This will trigger the view to reload with the new layout
        setLayoutId(tabletList ? R.layout.pc_tablet_row : getLayoutIdForPreferences(prefs));
    }

    public void setTabletList(boolean tabletList) {
        this.tabletList = tabletList;
        setLayoutId(tabletList ? R.layout.pc_tablet_row : R.layout.pc_grid_item);
    }

    public void setSelectedTabletDevice(String uuid) {
        if (!Objects.equals(uuid, selectedTabletDevice)) {
            selectedTabletDevice = uuid;
            if (tabletList) super.notifyDataSetChanged();
        }
    }

    public void addComputer(PcView.ComputerObject computer) {
        itemList.add(computer);
    }

    private static int priority(PcView.ComputerObject host) {
        ComputerDetails d = host.details;
        if (d.state == ComputerDetails.State.UNKNOWN) return 3;
        if (d.state != ComputerDetails.State.ONLINE) return 4;
        if (d.pairState != PairingManager.PairState.PAIRED) return 2;
        return d.runningGameId != 0 ? 0 : 1;
    }

    @Override
    public void notifyDataSetChanged() {
        itemList.sort(Comparator.comparingInt(PcGridAdapter::priority)
                .thenComparing(host -> host.details.name, String.CASE_INSENSITIVE_ORDER)
                .thenComparing(host -> host.details.uuid));
        visibleHosts.clear();
        for (PcView.ComputerObject host : itemList) {
            if (!onlineOnly || host.details.state == ComputerDetails.State.ONLINE) visibleHosts.add(host);
        }
        super.notifyDataSetChanged();
    }

    @Override
    public int getCount() { return visibleHosts.size(); }

    @Override
    public PcView.ComputerObject getItem(int position) { return visibleHosts.get(position); }

    public int savedCount() { return itemList.size(); }

    public int onlineCount() {
        int count = 0;
        for (PcView.ComputerObject host : itemList) {
            if (host.details.state == ComputerDetails.State.ONLINE) count++;
        }
        return count;
    }

    public void setOnlineOnly(boolean onlineOnly) {
        this.onlineOnly = onlineOnly;
        notifyDataSetChanged();
    }

    public PcView.ComputerObject findByUuid(String uuid) {
        for (PcView.ComputerObject host : itemList) {
            if (host.details.uuid.equals(uuid)) return host;
        }
        return null;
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

        imgView.setImageResource(R.drawable.ic_computer);
        imgView.setAlpha(online ? 1f : 0.75f);
        txtView.setText(details.name);
        if (tabletList) {
            parentView.setActivated(details.uuid.equals(selectedTabletDevice));
            return;
        }

        TextView address = parentView.findViewById(R.id.nnyc_pc_address);
        boolean showsAddress = online && details.activeAddress != null;
        address.setVisibility(showsAddress ? View.VISIBLE : View.GONE);
        address.setText(showsAddress ? details.activeAddress.address : "");

        TextView quality = parentView.findViewById(R.id.nnyc_pc_quality);
        quality.setVisibility(paired ? View.VISIBLE : View.GONE);
        quality.setText(context.getString(R.string.nnyc_device_quality,
                HostStreamPreset.selectedName(context, details.uuid)));

        Button primary = parentView.findViewById(R.id.nnyc_open_desktop);
        primary.setVisibility(online ? View.VISIBLE : View.GONE);
        primary.setText(paired ? R.string.nnyc_open_desktop : R.string.nnyc_pair_device);
        primary.setOnClickListener(!online ? null : v -> (paired ? openDesktop : pair).accept(obj));
        View appsButton = parentView.findViewById(R.id.nnyc_pc_apps);
        appsButton.setVisibility(online && paired ? View.VISIBLE : View.GONE);
        appsButton.setOnClickListener(v -> apps.accept(obj));
        parentView.findViewById(R.id.nnyc_pc_manage).setOnClickListener(v -> manage.accept(v, obj));

        if (obj.details.state == ComputerDetails.State.UNKNOWN) {
            prgView.setVisibility(View.VISIBLE);
        }
        else {
            prgView.setVisibility(View.INVISIBLE);
        }

        if (obj.details.state == ComputerDetails.State.OFFLINE) {
            overlayView.setImageResource(R.drawable.ic_pc_offline);
            overlayView.setAlpha(0.85f);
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
