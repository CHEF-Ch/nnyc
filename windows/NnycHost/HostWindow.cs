using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace NnycHost;

internal sealed partial class HostWindow : Form
{
    private readonly Icon? windowIcon;
    private readonly ComboBox addresses = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly PictureBox picture = new QrPicture() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly TextBox code = new() { Dock = DockStyle.Fill, ReadOnly = true };
    private readonly StatusLabel hostStatus = new() { Text = HostText.Get("CheckingSunshine") };
    private readonly Button copy = new() { Text = HostText.Get("CopyAddressCode"), AutoSize = true, Enabled = false };
    private readonly Button pairing = new() { Text = HostText.Get("StartQrPairing"), AutoSize = true, Enabled = false, MinimumSize = new Size(144, 44) };
    private readonly Button manualPairing = new() { Text = HostText.Get("EnterControllerPin"), AutoSize = true, Enabled = false };
    private readonly Button refresh = new() { Text = HostText.Get("RefreshAddress"), AutoSize = true, MinimumSize = new Size(82, 44) };
    private readonly Button forget = new() { Text = HostText.Get("ForgetLogin"), AutoSize = true };
    private bool showingAddressCode;
    private readonly CheckBox includeNetwork = new()
        { Text = "同时授权跨网连接", AutoSize = true, Margin = new Padding(6, 13, 8, 3) };

    private readonly CancellationTokenSource closed = new();
    private bool refreshing;
    private bool streamPortReady;
    private bool pairingPortReady;
    private bool pairingActive;
    private readonly bool existingLogin;
    private AddressOption? manualSelection;
    private HostServices? services;
    private SunshinePairingApi? pairingApi;
    private readonly SunshineLoginStore savedLogin = new();

    internal HostWindow(bool existingLogin = false, bool startServices = true)
    {
        ManagedNetwork.BeginHostSession();
        this.existingLogin = existingLogin;
        Text = HostText.Get("HostWindowTitle");
        windowIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Icon = windowIcon;
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        WindowSizing.UseLogicalClientSize(this, new Size(728, 630), new Size(572, 480));
        StartPosition = FormStartPosition.CenterScreen;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(14), AutoScroll = true
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < layout.RowCount; row++)
            layout.RowStyles.Add(row == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

        var controls = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var toggleCode = new Button { Text = HostText.Get("ShowAddressCode"), AutoSize = true, MinimumSize = new Size(126, 44) };
        controls.Controls.AddRange([pairing, includeNetwork, refresh]);
        var easytier = new Button { Text = HostText.Get("EasyTierOpen"), AutoSize = true, MinimumSize = new Size(100, 44) };
        easytier.Click += async (_, _) =>
        {
            easytier.Enabled = false;
            try
            {
                string folder = AppContext.BaseDirectory;
                if (!EasyTierSetup.IsInstalled(folder) && EasyTierSetup.BundlePresent)
                {
                    hostStatus.Text = HostText.Get("EasyTierInstalling");
                    int result = await EasyTierSetup.EnsureInstalledAsync(folder);
                    if (IsDisposed) return;
                    if (result != 0)
                    {
                        hostStatus.Text = HostText.Format("EasyTierInstallFailed", result);
                        return;
                    }
                }
                EasyTierSetup.Open(folder);
                hostStatus.Text = HostText.Get("EasyTierHostHint");
            }
            catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
            { if (!IsDisposed) hostStatus.Text = HostText.Format("EasyTierOpenFailed", e.Message); }
            finally { if (!IsDisposed) easytier.Enabled = true; }
        };

        var more = new Button { Text = "高级选项", AutoSize = true, MinimumSize = new Size(100,44) };
        controls.Controls.Add(more);
        var codePane = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        var codeHint = new Label
        {
            Text = HostText.Get("HostPairingHint"),
            Dock = DockStyle.Fill, Padding = new Padding(18), TextAlign = ContentAlignment.MiddleCenter
        };
        picture.Visible = false;
        codePane.Controls.Add(codeHint);
        codePane.Controls.Add(picture);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var firewall = new Button { Text = HostText.Get("FirewallTitle"), AutoSize = true };
        firewall.Click += (_, _) =>
        {
            using var dialog = new FirewallWindow((addresses.SelectedItem as AddressOption)?.Address);
            dialog.ShowDialog(this);
        };
        var diagnose = new Button { Text = "检查配对", AutoSize = true };
        diagnose.Click += async (_, _) => {
            diagnose.Enabled = false;
            string report;
            try {
                report = await Task.Run(() => DeviceToolsIdentity.PairingReport(DeviceToolsIdentity.SunshineStatePath()));
            } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                    or InvalidOperationException or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException
                    or ArgumentException) {
                report = "无法读取 Sunshine 配对记录，请检查安装状态和文件权限。";
            }
            if (!IsDisposed) {
                diagnose.Enabled = true;
                MessageBox.Show(this, report, "检查配对", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };
        actions.Controls.AddRange([diagnose, firewall, copy, manualPairing, toggleCode, easytier, forget]);
        toggleCode.Visible = manualPairing.Visible = easytier.Visible = forget.Visible = false;
        more.Click += (_, _) => {
            bool expanded = !manualPairing.Visible;
            toggleCode.Visible = manualPairing.Visible = easytier.Visible = forget.Visible = expanded;
            more.Text = expanded ? "收起高级选项" : "高级选项";
            if (!expanded && showingAddressCode) {
                showingAddressCode = false;
                toggleCode.Text = HostText.Get("ShowAddressCode");
                codeHint.Visible = true;
                picture.Visible = code.Visible = copy.Visible = false;
                UpdateCode();
            }
        };
        layout.Controls.Add(hostStatus, 0, 0);
        layout.Controls.Add(addresses, 0, 1);
        layout.Controls.Add(controls, 0, 2);
        layout.Controls.Add(codePane, 0, 3);
        layout.Controls.Add(code, 0, 4);
        layout.Controls.Add(actions, 0, 5);
        BuildDashboard(layout);
        WindowTheme.Apply(this, pairing);
        foreach (TabPage page in pages.TabPages) page.BackColor = BackColor;
        DesktopWindowLifetime.RememberPlacement(this, "Host");

        toggleCode.Click += (_, _) =>
        {
            showingAddressCode = !showingAddressCode;
            toggleCode.Text = showingAddressCode ? HostText.Get("HideAddressCode") : HostText.Get("ShowAddressCode");
            codeHint.Visible = !showingAddressCode;
            picture.Visible = code.Visible = copy.Visible = showingAddressCode;
            UpdateCode();
        };

        addresses.AccessibleName = HostText.Get("HostAddress");
        code.AccessibleName = HostText.Get("ConnectionCode");
        addresses.SelectedIndexChanged += (_, _) =>
        {
            UpdateCode();
            RebindTools();
        };
        addresses.SelectionChangeCommitted += (_, _) => manualSelection = addresses.SelectedItem as AddressOption;
        refresh.Click += async (_, _) => await RefreshAddressesAsync();
        copy.Click += (_, _) => {
            try { Clipboard.SetText(code.Text); hostStatus.Text = HostText.Get("AddressCopied"); }
            catch (System.Runtime.InteropServices.ExternalException) { hostStatus.Text = HostText.Get("ClipboardUnavailable"); }
        };
        async Task PairAsync(bool useInvitation)
        {
            var selected = addresses.SelectedItem as AddressOption;
            if (useInvitation ? !pairing.Enabled || selected == null : !manualPairing.Enabled) return;
            pairingActive = true;
            UpdateActions();
            try {
                if (useInvitation && includeNetwork.Checked && !ManagedNetwork.Current.Running)
                {
                    pages.SelectedIndex = 2;
                    networkPanel.PrepareInvitation(true);
                }
                else await OpenPairingAsync(useInvitation ? selected!.Address : null);
            }
            finally {
                pairingActive = false;
                if (!IsDisposed) UpdateActions();
            }
        }
        manualPairing.Click += async (_, _) => await PairAsync(false);
        forget.Click += (_, _) =>
        {
            try
            {
                pairingApi?.Dispose();
                pairingApi = null;
                string message = savedLogin.Forget() ? HostText.Get("LoginForgotten") : HostText.Get("NoSavedLogin");
                MessageBox.Show(this, message, HostText.Get("SunshineLoginTitle"));
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, HostText.Get("ForgetLoginFailed"), HostText.Get("SunshineLoginTitle"));
            }
        };
        pairing.Click += async (_, _) => await PairAsync(true);
        AcceptButton = pairing;
        code.Visible = copy.Visible = false;
        if (startServices) Shown += async (_, _) => await StartHostAsync();
        RenderStatus();
    }

    private async Task<DialogResult> ShowNetworkInvitationAsync(Form owner, SunshinePairingApi api, bool combined)
    {
        if (services?.TunnelAvailable != true) {
            MessageBox.Show(owner, "请先启用设备工具并确认本机 48091 端口可用。");
            return DialogResult.Cancel;
        }
        DialogResult result;
        do {
            var network = ManagedNetwork.Current;
            await using var invitation = await network.InviteAsync(api.Fingerprint, closed.Token,
                combined ? network.DirectAddress : null);
            if (owner.IsDisposed) return DialogResult.Cancel;
            using var dialog = new PairingWindow(api, invitation);
            result = dialog.ShowDialog(owner);
        } while (result == DialogResult.Retry && !closed.IsCancellationRequested);
        return result;
    }

    private async Task OpenPairingAsync(IPAddress? address)
    {
        try
        {
            DialogResult result;
            if (address == null)
            {
                using var window = new PinWindow(GetPairingApiAsync);
                result = window.ShowDialog(this);
            }
            else
            {
                hostStatus.Text = HostText.Get("ConnectingLocalSunshine");
                var api = await GetPairingApiAsync(this, closed.Token);
                if (IsDisposed || api == null)
                {
                    if (!IsDisposed) hostStatus.Text = HostText.Get("PairingLoginCancelled");
                    return;
                }

                hostStatus.Text = HostText.Get("LocalSunshineConnected");
                if (includeNetwork.Checked)
                    result = await ShowNetworkInvitationAsync(this, api, true);
                else do
                {
                    var route = EasyTierRoute.Find(address);
                    IPAddress? backup = route != null && !route.Address.Equals(address) && FirewallAccess.IsEasyTierAllowed(route)
                        ? route.Address : null;
                    using var window = new PairingWindow(address, api, backup);
                    result = window.ShowDialog(this);
                } while (result == DialogResult.Retry && !closed.IsCancellationRequested);
            }

            if (result == DialogResult.OK && !IsDisposed)
                hostStatus.Text = HostText.Get("SunshineAcceptedPairing");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException or OperationCanceledException or System.Text.Json.JsonException
            or System.Runtime.InteropServices.COMException or InvalidOperationException or TimeoutException or ArgumentException)
        {
            if (!IsDisposed) hostStatus.Text = HostText.Format("PairingFailedWithDetails", e.Message);
        }
    }

    private async Task<SunshinePairingApi?> GetPairingApiAsync(IWin32Window owner, CancellationToken cancellationToken)
    {
        string fingerprint = await Task.Run(SunshinePairingApi.GetFingerprint, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (pairingApi?.Fingerprint != fingerprint)
        {
            pairingApi?.Dispose();
            pairingApi = null;
        }
        if (pairingApi != null) return pairingApi;

        NetworkCredential? remembered = null;
        try { remembered = await Task.Run(() => savedLogin.Read(fingerprint), cancellationToken); }
        catch (System.ComponentModel.Win32Exception) { }
        cancellationToken.ThrowIfCancellationRequested();

        if (remembered != null)
        {
            try { pairingApi = await ConnectAsync(remembered, fingerprint, cancellationToken); }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized)
            {
                if (!cancellationToken.IsCancellationRequested && !IsDisposed)
                    MessageBox.Show(owner, HostText.Get("SavedLoginExpired"), HostText.Get("SunshineLoginTitle"));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (IsDisposed || pairingApi != null) return pairingApi;

        using var login = new LoginWindow();
        if (login.ShowDialog(owner) != DialogResult.OK) return null;

        var entered = new NetworkCredential(login.Username, login.TakePassword());
        pairingApi = await ConnectAsync(entered, fingerprint, cancellationToken);
        if (IsDisposed || pairingApi == null || !login.RememberLogin) return pairingApi;

        try { savedLogin.Save(fingerprint, entered); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException)
        {
            MessageBox.Show(owner, HostText.Get("SaveLoginFailed"), HostText.Get("SunshineLoginTitle"));
        }
        return pairingApi;
    }

    private async Task<SunshinePairingApi?> ConnectAsync(
        NetworkCredential login, string fingerprint, CancellationToken cancellationToken)
    {
        SunshinePairingApi? candidate = new(login, fingerprint);
        try
        {
            await candidate.ReadPendingAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (IsDisposed) return null;
            var connected = candidate;
            candidate = null;
            return connected;
        }
        finally
        {
            candidate?.Dispose();
        }
    }

    private async Task RefreshAddressesAsync()
    {
        if (refreshing || pairingActive || closed.IsCancellationRequested) return;
        refreshing = true;
        UpdateActions();
        hostStatus.Text = HostText.Get("CheckingHostNetwork");
        try {
            var options = await Task.Run(HostAddresses.Read, closed.Token);
            if (closed.IsCancellationRequested) return;
            addresses.BeginUpdate();
            try {
                addresses.Items.Clear();
                addresses.Items.AddRange(options);
                addresses.SelectedIndex = HostAddresses.SelectedIndex(options, manualSelection);
                var selected = addresses.SelectedItem as AddressOption;
                if (!Equals(manualSelection?.Address, selected?.Address) || manualSelection?.InterfaceId != selected?.InterfaceId)
                    manualSelection = null;
            } finally { addresses.EndUpdate(); }
            UpdateCode();
            await ProbeServicesAsync();
            if (IsDisposed || closed.IsCancellationRequested) return;
            hostStatus.Text = !streamPortReady ? HostText.Get("StreamPortUnavailable")
                : !pairingPortReady ? HostText.Get("AdminPortUnavailable")
                : options.Length == 0 ? HostText.Get("NoHostAddress")
                : HostText.Get(existingLogin ? "ExistingSunshineLoginPreserved" : "HostReachabilityHint");
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or System.Net.NetworkInformation.NetworkInformationException
                or IOException or UnauthorizedAccessException)
        {
            streamPortReady = pairingPortReady = false;
            if (!closed.IsCancellationRequested) hostStatus.Text = HostText.Get("HostNetworkCheckFailed");
        }
        finally {
            refreshing = false;
            if (!IsDisposed) { UpdateActions(); RenderStatus(); }
        }
    }

    private static async Task<bool> ProbeLocalPortAsync(int port, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(1));
        try {
            await client.ConnectAsync("localhost", port, timeout.Token);
            return true;
        }
        catch (SocketException) { return false; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }

    private void UpdateActions()
    {
        bool idle = !refreshing && !pairingActive;
        refresh.Enabled = idle;
        includeNetwork.Enabled = idle;
        addresses.Enabled = idle && addresses.Items.Count != 0;
        copy.Enabled = idle && addresses.SelectedItem is AddressOption;
        forget.Enabled = !pairingActive;
        manualPairing.Enabled = idle;
        pairing.Enabled = idle && pairingPortReady && streamPortReady && addresses.SelectedItem is AddressOption;
    }

    private void UpdateCode()
    {
        var oldImage = picture.Image;
        picture.Image = null;
        oldImage?.Dispose();

        var option = addresses.SelectedItem as AddressOption;
        UpdateActions();
        code.Text = option == null ? string.Empty : HostCode.Format(option.Address);
        if (option != null && showingAddressCode)
        {
            using var png = new MemoryStream(HostCode.Render(HostCode.Format(option.Address), 1));
            using var image = Image.FromStream(png);
            picture.Image = new Bitmap(image);
        }
    }

    internal void StartTools(HostServices tools)
    {
        if (services != null) throw new InvalidOperationException();
        services = tools;
        tools.CanObserveLock = observesLock;
        tools.EnableTools();
        RenderStatus();
    }

    private void RebindTools()
    {
        if (addresses.SelectedItem is not AddressOption selected) return;
        if (services == null)
        {
            StartTools(new HostServices(this, selected.Address));
            return;
        }
        if (services.TryRebind(selected.Address, out string? reason)) return;
        var prior = addresses.Items.OfType<AddressOption>().FirstOrDefault(o=>o.Address.Equals(services.Address));
        if (prior != null) addresses.SelectedItem = prior;
        hostStatus.Text = reason ?? HostText.Get("ToolsAddressPrivacyActive");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (!IsDisposed)
            {
                closed.Cancel();
                ShutDownDashboard();
                closed.Dispose();
            }
            picture.Image?.Dispose();
            pairingApi?.Dispose();
        }
        base.Dispose(disposing);
        if (disposing)
        {
            windowIcon?.Dispose();
        }
    }

}
