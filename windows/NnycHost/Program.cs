using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using QRCoder;

namespace NnycHost;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is [PrivacyCursor.RecoveryArgument]) return PrivacyCursor.RecoverOnParentExit();

        if (args.Length == 3 && args[0] == "--export-qr" &&
            IPAddress.TryParse(args[1], out IPAddress? address))
        {
            File.WriteAllBytes(args[2], HostCode.Render(address));
            return 0;
        }

        if (args is ["--setup-service", var sid, var firewall])
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            if (!SetupInstall.BundlePresent || identity.User?.Value != sid ||
                firewall != "no-firewall" && !Path.IsPathFullyQualified(firewall))
                return 5;
            string? helper = firewall == "no-firewall" ? null : firewall;
            try { return SetupInstall.RunMsiAsync(helper).GetAwaiter().GetResult(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException
                or System.Runtime.InteropServices.COMException or OperationCanceledException)
            {
                return 1603;
            }
        }

        if (args is ["--repair-firewall", var account, var mode, var local, var peers])
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            string? helper = Environment.ProcessPath;
            if (identity.User?.Value != account || helper == null || mode is not ("private-lan" or "peers" or "easytier")) return 5;
            try
            {
                if (mode == "private-lan") FirewallAccess.ApplyPrivateLan(helper);
                else if (!IPAddress.TryParse(local, out IPAddress? localAddress)) return 87;
                else if (mode == "easytier") FirewallAccess.ApplyEasyTier(helper, localAddress);
                else FirewallAccess.ApplyPeers(helper, localAddress, peers);
                return 0;
            }
            catch (ArgumentException) { return 87; }
            catch (Exception error) when (error is System.Runtime.InteropServices.COMException or
                IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
            { return error.HResult; }
        }

        if (args is ["--setup-easytier", var easytierUser, var easytierFolder])
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            if (!EasyTierSetup.BundlePresent || identity.User?.Value != easytierUser) return 5;
            try { return EasyTierSetup.InstallAsync(easytierFolder).GetAwaiter().GetResult(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException)
            { return 1603; }
        }

        if (args is ["--prepare-easytier-core", var easytierCoreRoot])
        {
            if (!Path.IsPathFullyQualified(easytierCoreRoot) || easytierCoreRoot.Contains('"')) return 87;
            try { EasyTierCoreBundle.Prepare(easytierCoreRoot); return 0; }
            catch (ArgumentException) { return 87; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
                or System.Security.Cryptography.CryptographicException or System.ComponentModel.Win32Exception)
            { return 1603; }
        }

        if (args is ["--verify-easytier-bundle"])
            return EasyTierSetup.BundlePresent && EasyTierSetup.VerifyBundle() ? 0 : 3;
        if (args is ["--verify-easytier-core-bundle"])
            return EasyTierCoreBundle.VerifyBundle() ? 0 : 3;
        if (args is ["--verify-campus-bundle"])
            return FirewallAccess.ReadCampusPreset() != null && StarterScreensaverCount() == 2 ? 0 : 3;
        if (args is ["--verify-bundle"])
            return SetupInstall.VerifyBundle() && DesktopEngine.VerifyBundle() && EasyTierSetup.VerifyBundle() ? 0 : 3;
        if (args is ["--check-existing-service"]) return SetupInstall.ServicePresent ? 0 : 3;
        if (args is ["--host"])
        {
            ApplicationConfiguration.Initialize();
            return DesktopWindowLifetime.Run("host", () => new HostWindow());
        }

        bool isSetup = SetupInstall.BundlePresent && (args is ["--install"] || (args.Length == 0 &&
            !string.Equals(Path.GetFileName(Environment.ProcessPath), "nnyc-host.exe", StringComparison.OrdinalIgnoreCase)));
        if (args.Length != 0 && !isSetup) return 2;

        ApplicationConfiguration.Initialize();
        return isSetup ? DesktopWindowLifetime.Run("setup", () => new SetupWindow())
            : DesktopWindowLifetime.Run("app", () => new RoleWindow());
    }

    private static int StarterScreensaverCount() => typeof(PrivacyScreensavers).Assembly.GetManifestResourceNames()
        .Count(name => name.StartsWith(PrivacyScreensavers.StarterPrefix, StringComparison.Ordinal));
}

internal static partial class HostCode
{
    private const string Ipv4Octet = @"(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])";
    private const string DnsLabel = @"[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?";

    [GeneratedRegex(@"\Apin=[0-9]{4}&request=[a-f0-9]{24}&cert=[a-f0-9]{64}&expires=[1-9][0-9]{9}\z")]
    private static partial Regex PairingFields();

    [GeneratedRegex(@"\A[A-Za-z0-9-]{1,50}\z")]
    private static partial Regex EasyTierNetwork();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{42}[AEIMQUYcgkosw048]\z")]
    private static partial Regex EasyTierCredential();

    [GeneratedRegex(@"\A(?:tcp|udp)://(?:(?:" + Ipv4Octet + @"\.){3}" + Ipv4Octet +
        @"|(?:" + DnsLabel + @"\.)*[A-Za-z](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.?|\[[0-9A-Fa-f:.]+\]):[1-9][0-9]{0,4}\z")]
    private static partial Regex EasyTierPeer();

    internal static string Format(IPAddress address) =>
        $"nnyc://{(address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString())}:47989/v1";

    internal static string Pairing(IPAddress address, string pin, string request, string fingerprint, long expiry,
        IPAddress? backup = null)
    {
        string fields = FormattableString.Invariant($"pin={pin}&request={request}&cert={fingerprint}&expires={expiry}");
        return backup == null ? $"{Format(address)[..^2]}v2?{fields}"
            : $"{Format(address)[..^2]}v3?{fields}&backup={backup}:47989";
    }

    internal static string PairingWithEasyTier(IPAddress address, string pin, string request, string fingerprint,
        long expiry, string network, IPAddress client, string credential, string peer, string? relay = null, IPAddress? direct = null)
    {
        if (!VirtualHost(address) || !VirtualHost(client) || client.Equals(address) || !SameSubnet(address, client))
            throw new ArgumentException("EasyTier hosts must be usable, distinct addresses on one private /24.", nameof(client));
        if (!EasyTierNetwork().IsMatch(network))
            throw new ArgumentException("The EasyTier network is not a 1-50 character letters, digits or hyphen label.", nameof(network));
        if (!EasyTierCredential().IsMatch(credential))
            throw new ArgumentException("The EasyTier credential is not a 43 character base64url value.", nameof(credential));
        if (!ValidPeer(peer) || relay != null && !ValidPeer(relay))
            throw new ArgumentException("The EasyTier peer is not a tcp:// or udp:// host:port.", nameof(peer));
        string fields = FormattableString.Invariant($"pin={pin}&request={request}&cert={fingerprint}&expires={expiry}");
        if (!PairingFields().IsMatch(fields))
            throw new ArgumentException("Malformed PIN, request, certificate fingerprint or expiry.");
        string code = $"{Format(address)[..^2]}v4?{fields}&network={network}&client={client}&credential={credential}&peer={peer}";
        if (relay != null) code += $"&relay={relay}";
        if (direct?.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = direct.GetAddressBytes();
            if (bytes[0] is 0 or 127 or >= 224 || bytes[0] == 169 && bytes[1] == 254)
                throw new ArgumentException("Unusable direct address.", nameof(direct));
            string combined = code.Replace("/v4?", "/v5?", StringComparison.Ordinal) + $"&direct={direct}";
            if (combined.Length <= 512) code = combined;
        }
        if (code.Length > 512) throw new ArgumentException("The invitation exceeds the pairing QR payload.", nameof(peer));
        return code;
    }

    private static bool VirtualHost(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] bytes = address.GetAddressBytes();
        bool privateAddress = bytes[0] == 10 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
            bytes[0] == 192 && bytes[1] == 168;
        return privateAddress && bytes[3] is not (0 or 255);
    }

    private static bool SameSubnet(IPAddress left, IPAddress right)
    {
        byte[] a = left.GetAddressBytes(), b = right.GetAddressBytes();
        return a[0] == b[0] && a[1] == b[1] && a[2] == b[2];
    }

    internal static bool ValidPeer(string value) =>
        EasyTierPeer().IsMatch(value) && Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) &&
        uri.Host.Length != 0 && uri.Port is >= 1 and <= 65535;

    internal static byte[] Render(IPAddress address) => Render(Format(address));

    internal static byte[] Render(string content, int modulePixels = 9)
    {
        using var data = QRCodeGenerator.GenerateQrCode(content, QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(data);
        return qr.GetGraphic(modulePixels);
    }
}

internal sealed class HostWindow : Form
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
    private DeviceToolsWindow? toolWindow;
    private SunshinePairingApi? pairingApi;
    private readonly SunshineLoginStore savedLogin = new();

    internal HostWindow(bool existingLogin = false)
    {
        ManagedNetwork.BeginHostSession();
        this.existingLogin = existingLogin;
        Text = HostText.Get("HostWindowTitle");
        windowIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Icon = windowIcon;
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        WindowSizing.UseLogicalClientSize(this, new Size(614, 550), new Size(566, 472));
        StartPosition = FormStartPosition.CenterScreen;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(24)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < layout.RowCount; row++)
            layout.RowStyles.Add(row == 4 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

        var heading = new Label
        {
            Text = HostText.Get("HostHeading"), Font = new Font(Font.FontFamily, 20, FontStyle.Bold), AutoSize = true
        };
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

        var embedded = new Button { Text = "组网管理", AutoSize = true, MinimumSize = new Size(100,44) };
        controls.Controls.Add(embedded);
        embedded.Click += (_, _) => ShowNetwork(false);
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
        var tools = new Button { Text = HostText.Get("ToolsButtonPaused"), AutoSize = true };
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
        actions.Controls.AddRange([tools, diagnose, firewall, copy, manualPairing, toggleCode, easytier, forget]);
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
        DeviceToolsWindow? GetDeviceTools()
        {
            if (toolWindow is { IsDisposed: false }) return toolWindow;
            if (addresses.SelectedItem is not AddressOption selected) return null;
            toolWindow = new DeviceToolsWindow(selected.Address);
            toolWindow.RunningChanged += running => tools.Text = running ? HostText.Get("ToolsButtonRunning") : HostText.Get("ToolsButtonPaused");
            AddOwnedForm(toolWindow);
            return toolWindow;
        }
        tools.Click += (_, _) =>
        {
            var window = GetDeviceTools();
            if (window == null)
            {
                hostStatus.Text = HostText.Get("ChoosePadReachableAddress");
                return;
            }
            DesktopWindowLifetime.BringBack(window);
        };
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(hostStatus, 0, 1);
        layout.Controls.Add(addresses, 0, 2);
        layout.Controls.Add(controls, 0, 3);
        layout.Controls.Add(codePane, 0, 4);
        layout.Controls.Add(code, 0, 5);
        layout.Controls.Add(actions, 0, 6);
        Controls.Add(layout);
        WindowTheme.Apply(this, pairing);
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
                    ShowNetwork(true);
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
        FormClosed += (_, _) => { closed.Cancel(); ManagedNetwork.Current.Dispose(); };
        code.Visible = copy.Visible = false;
        Shown += async (_, _) =>
        {
            await RefreshAddressesAsync();
            if (!IsDisposed) GetDeviceTools()?.EnableTools();
            if (!IsDisposed && ManagedNetwork.Current.Enabled) {
                try { await ManagedNetwork.Current.StartAsync(ManagedNetwork.Discovery,closed.Token); }
                catch (Exception) { if(!IsDisposed) hostStatus.Text="内嵌组网未恢复，请打开内嵌组网检查连接。"; }
            }
        };
    }

    private void ShowNetwork(bool combined)
    {
        NetworkWindow? panel = null;
        using var dialog = new NetworkWindow(async () => {
            var api = await GetPairingApiAsync(panel!, closed.Token);
            if (api != null && !panel!.IsDisposed)
                await ShowNetworkInvitationAsync(panel, api, combined);
        });
        panel = dialog;
        dialog.ShowDialog(this);
    }

    private async Task<DialogResult> ShowNetworkInvitationAsync(Form owner, SunshinePairingApi api, bool combined)
    {
        if (toolWindow?.TunnelAvailable != true) {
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
            Task<bool> stream = ProbeLocalPortAsync(47989, closed.Token);
            Task<bool> management = ProbeLocalPortAsync(47990, closed.Token);
            await Task.WhenAll(stream, management);
            if (closed.IsCancellationRequested) return;
            streamPortReady = await stream;
            pairingPortReady = await management;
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
            if (!IsDisposed) UpdateActions();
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

    private void RebindTools()
    {
        if (toolWindow is not { IsDisposed: false } || addresses.SelectedItem is not AddressOption selected) return;
        if (toolWindow.TryRebind(selected.Address, out string? reason)) return;
        var prior = addresses.Items.OfType<AddressOption>().FirstOrDefault(o=>o.Address.Equals(toolWindow.Address));
        if (prior != null) addresses.SelectedItem = prior;
        hostStatus.Text = reason ?? HostText.Get("ToolsAddressPrivacyActive");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (!IsDisposed) { closed.Cancel(); closed.Dispose(); }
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
