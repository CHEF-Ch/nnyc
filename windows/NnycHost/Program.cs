using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using QRCoder;

namespace NnycHost;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--export-qr" &&
            IPAddress.TryParse(args[1], out IPAddress? address))
        {
            File.WriteAllBytes(args[2], HostCode.Render(address));
            return 0;
        }

        if (args is ["--setup-service", var sid, var network])
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            if (!SetupInstall.BundlePresent || identity.User?.Value != sid ||
                network is not ("private-lan" or "no-firewall"))
                return 5;
            try { return SetupInstall.RunMsiAsync(network == "private-lan").GetAwaiter().GetResult(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException
                or System.Runtime.InteropServices.COMException or OperationCanceledException)
            {
                return 1603;
            }
        }

        if (args is ["--verify-bundle"]) return SetupInstall.VerifyBundle() && DesktopEngine.VerifyBundle() ? 0 : 3;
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
}

internal static class HostCode
{
    internal static string Format(IPAddress address) =>
        $"nnyc://{(address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString())}:47989/v1";

    internal static string Pairing(IPAddress address, string pin, string request, string fingerprint, long expiry) =>
        FormattableString.Invariant($"{Format(address)[..^2]}v2?pin={pin}&request={request}&cert={fingerprint}&expires={expiry}");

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
    private readonly StatusLabel hostStatus = new() { Text = "正在检查 Sunshine…" };
    private readonly Button copy = new() { Text = "复制地址码", AutoSize = true, Enabled = false };
    private readonly Button pairing = new() { Text = "开始扫码配对", AutoSize = true, Enabled = false, MinimumSize = new Size(144, 44) };
    private readonly Button manualPairing = new() { Text = "输入控制端 PIN", AutoSize = true, Enabled = false };
    private readonly Button refresh = new() { Text = "刷新地址", AutoSize = true, MinimumSize = new Size(82, 44) };
    private readonly Button forget = new() { Text = "清除已保存登录", AutoSize = true };
    private bool showingAddressCode;

    private readonly CancellationTokenSource closed = new();
    private bool refreshing;
    private bool streamPortReady;
    private bool pairingPortReady;
    private bool pairingActive;
    private AddressOption? manualSelection;
    private SunshinePairingApi? pairingApi;
    private readonly SunshineLoginStore savedLogin = new();

    internal HostWindow()
    {
        Text = "nnyc · 允许控制本机";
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
            Text = "nnyc  主机连接", Font = new Font(Font.FontFamily, 20, FontStyle.Bold), AutoSize = true
        };
        var controls = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var toggleCode = new Button { Text = "显示手动地址码", AutoSize = true, MinimumSize = new Size(126, 44) };
        controls.Controls.AddRange([pairing, toggleCode, refresh]);

        var codePane = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        var codeHint = new Label
        {
            Text = "首次连接请在这里开始扫码配对。已有配对的设备可直接连接，或显示手动地址码。",
            Dock = DockStyle.Fill, Padding = new Padding(18), TextAlign = ContentAlignment.MiddleCenter
        };
        picture.Visible = false;
        codePane.Controls.Add(codeHint);
        codePane.Controls.Add(picture);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var tools = new Button { Text = "Pad 设备工具", AutoSize = true };
        actions.Controls.AddRange([copy, manualPairing, forget, tools]);
        DeviceToolsWindow? toolWindow = null;
        DeviceToolsWindow? GetDeviceTools()
        {
            if (toolWindow is { IsDisposed: false }) return toolWindow;
            if (addresses.SelectedItem is not AddressOption selected) return null;
            toolWindow = new DeviceToolsWindow(selected.Address);
            AddOwnedForm(toolWindow);
            return toolWindow;
        }
        tools.Click += (_, _) =>
        {
            var window = GetDeviceTools();
            if (window == null)
            {
                hostStatus.Text = "请先选择 Pad 可访问的主机地址。";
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
            toggleCode.Text = showingAddressCode ? "收起手动地址码" : "显示手动地址码";
            codeHint.Visible = !showingAddressCode;
            picture.Visible = code.Visible = copy.Visible = showingAddressCode;
            UpdateCode();
        };

        addresses.AccessibleName = "主机连接地址";
        code.AccessibleName = "nnyc 连接码";
        addresses.SelectedIndexChanged += (_, _) => UpdateCode();
        addresses.SelectionChangeCommitted += (_, _) => manualSelection = addresses.SelectedItem as AddressOption;
        refresh.Click += async (_, _) => await RefreshAddressesAsync();
        copy.Click += (_, _) => {
            try { Clipboard.SetText(code.Text); hostStatus.Text = "地址码已复制，可粘贴到控制端。"; }
            catch (System.Runtime.InteropServices.ExternalException) { hostStatus.Text = "剪贴板正被占用，请重试。"; }
        };
        async Task PairAsync(bool useInvitation)
        {
            var selected = addresses.SelectedItem as AddressOption;
            if (useInvitation ? !pairing.Enabled || selected == null : !manualPairing.Enabled) return;
            pairingActive = true;
            UpdateActions();
            try { await OpenPairingAsync(useInvitation ? selected!.Address : null); }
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
                string message = savedLogin.Forget() ? "已清除。下次扫码时会重新登录。" : "没有已保存的登录。";
                MessageBox.Show(this, message, "Sunshine 登录");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, "无法清除登录，请在 Windows 凭据管理器中删除 nnyc 的条目。", "Sunshine 登录");
            }
        };
        pairing.Click += async (_, _) => await PairAsync(true);
        AcceptButton = pairing;
        FormClosed += (_, _) => closed.Cancel();
        code.Visible = copy.Visible = false;
        Shown += async (_, _) =>
        {
            await RefreshAddressesAsync();
            if (!IsDisposed) _ = GetDeviceTools();
        };
    }

    private async Task OpenPairingAsync(IPAddress? address)
    {
        try
        {
            hostStatus.Text = "正在连接本机 Sunshine…";
            string fingerprint = await Task.Run(SunshinePairingApi.GetFingerprint, closed.Token);
            if (closed.IsCancellationRequested) return;
            if (pairingApi?.Fingerprint != fingerprint)
            {
                pairingApi?.Dispose();
                pairingApi = null;
            }

            if (pairingApi == null)
            {
                NetworkCredential? remembered = null;
                try { remembered = await Task.Run(() => savedLogin.Read(fingerprint), closed.Token); }
                catch (System.ComponentModel.Win32Exception) { }

                if (remembered != null)
                {
                    try { pairingApi = await ConnectAsync(remembered, fingerprint); }
                    catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized)
                    {
                        if (!IsDisposed)
                            MessageBox.Show(this, "已保存的 Sunshine 登录已失效，请重新登录。", "Sunshine 登录");
                    }
                }

                if (IsDisposed) return;
                if (pairingApi == null)
                {
                    using var login = new LoginWindow();
                    if (login.ShowDialog(this) != DialogResult.OK) {
                        hostStatus.Text = "已取消本次配对登录。";
                        return;
                    }

                    var entered = new NetworkCredential(login.Username, login.TakePassword());
                    pairingApi = await ConnectAsync(entered, fingerprint);
                    if (IsDisposed || pairingApi == null) return;
                    if (login.RememberLogin)
                    {
                        try { savedLogin.Save(fingerprint, entered); }
                        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException)
                        {
                            MessageBox.Show(this, "本次登录成功，Windows 未能保存此次凭据。", "Sunshine 登录");
                        }
                    }
                }
            }

            if (IsDisposed || pairingApi == null) return;
            hostStatus.Text = "本机 Sunshine 已连接。";
            DialogResult result;
            do {
                using Form window = address == null ? new PinWindow(pairingApi) : new PairingWindow(address, pairingApi);
                result = window.ShowDialog(this);
            } while (result == DialogResult.Retry && !closed.IsCancellationRequested);
            if (result == DialogResult.OK && !IsDisposed)
                hostStatus.Text = "Sunshine 已接受配对，请在控制端确认连接。";
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (!IsDisposed) hostStatus.Text = $"无法完成配对。{e.Message}";
        }
    }

    private async Task<SunshinePairingApi?> ConnectAsync(NetworkCredential login, string fingerprint)
    {
        SunshinePairingApi? candidate = new(login, fingerprint);
        try
        {
            await candidate.ReadPendingAsync(closed.Token);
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
        hostStatus.Text = "正在检查网络地址和本机 Sunshine 端口…";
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
            hostStatus.Text = !streamPortReady ? "本机串流端口未响应。请检查 Sunshine 是否运行，然后刷新。"
                : !pairingPortReady ? "本机串流端口已监听，但管理端口未响应。请检查 Sunshine 后刷新。"
                : options.Length == 0 ? "Sunshine 已响应。请连接网络后刷新，以获取扫码地址。"
                : "本机 Sunshine 已响应。控制端是否可达还取决于网络和防火墙。";
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or System.Net.NetworkInformation.NetworkInformationException
                or IOException or UnauthorizedAccessException)
        {
            streamPortReady = pairingPortReady = false;
            if (!closed.IsCancellationRequested) hostStatus.Text = "无法完成本机检查。请确认网络和 Sunshine 服务，再刷新地址。";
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
        addresses.Enabled = idle && addresses.Items.Count != 0;
        copy.Enabled = idle && addresses.SelectedItem is AddressOption;
        forget.Enabled = !pairingActive;
        manualPairing.Enabled = idle && pairingPortReady;
        pairing.Enabled = manualPairing.Enabled && streamPortReady && addresses.SelectedItem is AddressOption;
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
