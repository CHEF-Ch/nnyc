using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace NnycHost;

internal sealed class FirewallWindow : Form
{
    private readonly IPAddress? local;
    private readonly StatusLabel status = new();
    private readonly Button easyTier = new() { Text = HostText.Get("EasyTierApprove"), AutoSize = true };
    private readonly EasyTierRoute? easyTierRoute;
    private readonly TextBox peers = new() { Dock = DockStyle.Top, Multiline = true, Height = 64, ScrollBars = ScrollBars.Vertical };
    private readonly Button privateLan = new() { Text = HostText.Get("FirewallRepairLan"), AutoSize = true };
    private readonly Button approve = new() { Text = HostText.Get("FirewallApprovePeers"), AutoSize = true };
    private readonly Button campus = new() { Text = HostText.Get("CampusPresetLoad"), AutoSize = true };
    private bool working;

    internal FirewallWindow(IPAddress? local)
    {
        this.local = local;
        easyTierRoute = EasyTierRoute.Find(local);
        Text = HostText.Get("FirewallTitle");
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        WindowSizing.UseLogicalClientSize(this, new Size(560, 388), new Size(504, 350));
        StartPosition = FormStartPosition.CenterParent;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 1, Padding = new Padding(18) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(new StatusLabel { Text = HostText.Get("FirewallLanHint") });
        layout.Controls.Add(privateLan);
        layout.Controls.Add(new StatusLabel { Text = HostText.Get("FirewallPeersHint"), Margin = new Padding(3, 14, 3, 3) });
        layout.Controls.Add(new StatusLabel { Text = local == null ? HostText.Get("ChoosePadReachableAddress")
            : HostText.Format("FirewallLocalAddress", local) });
        peers.AccessibleName = HostText.Get("FirewallApprovePeers");
        peers.Enabled = approve.Enabled = local != null;
        if (local != null)
        {
            try { peers.Text = FirewallAccess.ReadPeers(local); }
            catch (COMException) { status.Text = HostText.Get("FirewallReadFailed"); }
        }
        layout.Controls.Add(peers);
        string? campusPreset = FirewallAccess.ReadCampusPreset();
        if (campusPreset != null && local?.AddressFamily == AddressFamily.InterNetwork)
        {
            campus.Click += (_, _) => LoadCampusPreset(campusPreset);
            layout.Controls.Add(campus);
        }
        layout.Controls.Add(approve);
        if (easyTierRoute is { } route)
        {
            layout.Controls.Add(new StatusLabel { Text = HostText.Format("EasyTierApproveScope", route.InterfaceName, route.Subnet) });
            layout.Controls.Add(easyTier);
            easyTier.Click += async (_, _) => await RepairAsync(route.Address, easyTierScope: true);
        }
        layout.Controls.Add(status);
        Controls.Add(layout);
        WindowTheme.Apply(this, privateLan);
        privateLan.Click += async (_, _) => await RepairAsync(null);
        approve.Click += async (_, _) => await RepairAsync(this.local);
        FormClosing += (_, e) => { if (working && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
    }

    private void LoadCampusPreset(string preset)
    {
        try
        {
            peers.Text = FirewallAccess.MergeCampusPeers(peers.Text, preset);
            status.Text = HostText.Format("CampusPresetMerged", HostText.Get("FirewallApprovePeers"));
        }
        catch (ArgumentException error) { status.Text = error.Message; }
    }

    private async Task RepairAsync(IPAddress? address, bool easyTierScope = false)
    {
        working = true;
        privateLan.Enabled = approve.Enabled = peers.Enabled = easyTier.Enabled = campus.Enabled = false;
        status.Text = HostText.Get("FirewallRepairing");
        try
        {
            int result = easyTierScope ? await FirewallAccess.RepairEasyTierAsync(address!)
                : await FirewallAccess.RepairAsync(address, peers.Text);
            status.Text = result switch
            {
                0 => HostText.Get(easyTierScope ? "EasyTierScopeReady" : "FirewallReady"),
                SetupInstall.ElevationCancelled => HostText.Get("ElevationCancelled"),
                87 => HostText.Get("FirewallAddressUnavailable"),
                _ => HostText.Format("FirewallRepairCode", result)
            };
        }
        catch (Exception error) when (error is ArgumentException or IOException or Win32Exception or InvalidOperationException)
        { status.Text = error.Message; }
        finally
        {
            working = false;
            privateLan.Enabled = easyTier.Enabled = campus.Enabled = true;
            approve.Enabled = peers.Enabled = local != null;
        }
    }
}
