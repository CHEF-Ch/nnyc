using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;

namespace NnycHost;

internal sealed class RoleWindow : Form
{
    internal RoleWindow()
    {
        Text = "nnyc";
        AccessibleDescription = HostText.Get("RoleDescription");
        var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        if (icon != null) Icon = icon;
        Font = new Font("Segoe UI", 12);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        WindowSizing.UseLogicalClientSize(this, new Size(530, 345), new Size(455, 315));
        var grid = new TableLayoutPanel { Padding = new Padding(28), Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(new Label { Text = "nnyc", Font = new Font(Font.FontFamily, 25, FontStyle.Bold), AutoSize = true, Margin = new Padding(3, 3, 3, 12) }, 0, 0);
        var client = new Button { Text = HostText.Get("ControlOtherPc"), Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 8) };
        var host = new Button { Text = HostText.Get("AllowControl"), Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 8) };
        grid.Controls.Add(client, 0, 1);
        grid.Controls.Add(host, 0, 2);
        string ready = HostText.Format("RoleReady", Application.ProductVersion?.Split('+')[0]);
        var state = new StatusLabel { Text = ready };
        grid.Controls.Add(state, 0, 3);
        var toTray = new Button { Text = HostText.Get("MinimizeToTray"), AutoSize = true, Anchor = AnchorStyles.Right };
        toTray.AccessibleDescription = HostText.Get("TrayHint");
        grid.Controls.Add(toTray, 0, 4);
        Controls.Add(grid);
        WindowTheme.Apply(this, client);
        DesktopWindowLifetime.RememberPlacement(this, "Home");
        NotifyIcon? tray = null;
        ContextMenuStrip? trayMenu = null;
        toTray.Click += (_, _) =>
        {
            if (tray == null)
            {
                trayMenu = new ContextMenuStrip();
                trayMenu.Items.Add(HostText.Get("OpenNnyc"), null, (_, _) => DesktopWindowLifetime.BringBack(this));
                trayMenu.Items.Add(HostText.Get("ExitNnyc"), null, (_, _) => Close());
                tray = new NotifyIcon { Icon = Icon ?? SystemIcons.Application, Text = "nnyc", ContextMenuStrip = trayMenu };
                tray.MouseClick += (_, e) =>
                {
                    if (e.Button == MouseButtons.Left) DesktopWindowLifetime.BringBack(this);
                };
            }
            tray.Visible = true;
            Hide();
        };
        VisibleChanged += (_, _) => { if (Visible && tray != null) tray.Visible = false; };
        Disposed += (_, _) =>
        {
            tray?.Dispose();
            trayMenu?.Dispose();
            icon?.Dispose();
        };
        client.Click += async (_, _) => {
            client.Enabled = host.Enabled = toTray.Enabled = false;
            state.Text = HostText.Get("PreparingClient");
            try {
                string exe = await Task.Run(() => DesktopEngine.Prepare(AppContext.BaseDirectory));
                if (IsDisposed) return;
                using var window = new ControllerWindow(exe);
                window.ShowDialog(this);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
            { if (!IsDisposed) MessageBox.Show(this, e.Message, HostText.Get("CannotOpenClient")); }
            finally { if (!IsDisposed) { client.Enabled = host.Enabled = toTray.Enabled = true; state.Text = ready; } }
        };
        host.Click += async (_, _) => {
            client.Enabled = host.Enabled = toTray.Enabled = false;
            try {
                if (!SetupInstall.ServicePresent && MessageBox.Show(this, HostText.Get("InstallHostPrompt"), HostText.Get("EnableHost"),
                        MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                state.Text = HostText.Get("CheckingSunshineService");
                int result = await SetupInstall.EnsureServiceAsync(SetupInstall.ServicePresent ? null : Environment.ProcessPath, () => {
                    state.Text = HostText.Get("SunshineServiceElevation");
                    Update();
                });
                if (IsDisposed) return;
                if (result is SetupInstall.ElevationCancelled or SetupInstall.MsiCancelled)
                {
                    state.Text = result == SetupInstall.ElevationCancelled ? HostText.Get("ElevationCancelled") : HostText.Get("SunshineInstallCancelled");
                    return;
                }
                if (result != 0) { MessageBox.Show(this, result == 3010 ? HostText.Get("RestartBeforeHosting") : HostText.Format("SunshineServiceSetupResult", result)); return; }
                state.Text = HostText.Get("CheckingSunshineLogin");
                var login = await SetupInstall.FinishFirstLoginAsync();
                if (IsDisposed) return;
                // The user-facing host has its own message loop. Closing the launcher must
                // not tear down an active stream's controls or its privacy curtain.
                var start = new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = false };
                start.ArgumentList.Add("--host");
                if (login == FirstLoginOutcome.ExistingLogin) start.ArgumentList.Add("--existing-login");
                using var process = Process.Start(start) ?? throw new IOException(HostText.Get("HostWindowUnavailable"));
                state.Text = "主机独立运行，可从主机窗口或系统托盘管理。";
                var exited = process.WaitForExitAsync();
                if (await Task.WhenAny(exited, Task.Delay(2400)) == exited && !IsDisposed)
                    state.Text = process.ExitCode == 0 ? ready : HostText.Get("HostWindowUnavailable");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                or InvalidOperationException or HttpRequestException or CryptographicException or OperationCanceledException or System.Text.Json.JsonException)
            { if (!IsDisposed) MessageBox.Show(this, e.Message, HostText.Get("CannotOpenHost")); }
            finally { if (!IsDisposed) client.Enabled = host.Enabled = toTray.Enabled = true; }
        };
    }
}

internal sealed class ControllerWindow : Form
{
    private readonly TextBox address = new() { Dock = DockStyle.Fill, AccessibleName = HostText.Get("ControlledPcAddress") };
    private readonly StatusLabel status = new();
    private readonly Button pair = new() { Text = HostText.Get("PairPc"), AutoSize = true };
    private readonly Button desktop = new() { Text = HostText.Get("OpenDesktop"), AutoSize = true };
    private readonly Button browse = new() { Text = HostText.Get("DeviceAndGameList"), AutoSize = true };
    private readonly string exe;

    internal ControllerWindow(string exe)
    {
        this.exe = exe;
        Text = HostText.Get("ClientTitle");
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        WindowSizing.UseLogicalClientSize(this, new Size(530, 255), new Size(500, 242));
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22), ColumnCount = 1, RowCount = 4, AutoScroll = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < grid.RowCount; row++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(new Label { Text = HostText.Get("ClientAddressHint"), AutoSize = true }, 0, 0);
        grid.Controls.Add(address, 0, 1);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        actions.Controls.AddRange([desktop, pair, browse]);
        grid.Controls.Add(actions, 0, 2);
        grid.Controls.Add(status, 0, 3);
        Controls.Add(grid);
        WindowTheme.Apply(this, desktop);
        DesktopWindowLifetime.RememberPlacement(this, "Controller");
        AcceptButton = desktop;
        pair.Click += async (_, _) => await RunAsync("pair");
        desktop.Click += async (_, _) => await RunAsync("stream");
        browse.Click += async (_, _) => await RunAsync("");
    }

    private async Task RunAsync(string action)
    {
        string target = address.Text.Trim();
        if (action.Length != 0 && (target.StartsWith('-') || target.Length == 0 ||
            (!IPAddress.TryParse(target, out _) && Uri.CheckHostName(target) != UriHostNameType.Dns))) {
            status.Text = HostText.Get("InvalidHostAddress");
            address.Focus();
            return;
        }
        pair.Enabled = desktop.Enabled = browse.Enabled = false;
        try {
            string[] args;
            if (action == "pair") {
                string digits = RandomNumberGenerator.GetInt32(10000).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
                args = ["pair", target, "--pin", digits];
                status.Text = HostText.Format("EnterPinOnHost", digits);
            }
            else {
                args = action == "stream" ? ["stream", target, "Desktop", "--no-quit-after"] : [];
                status.Text = action == "stream" ? HostText.Get("OpeningDesktop") : HostText.Get("OpeningGameList");
            }
            using Process process = DesktopEngine.Launch(exe, args);
            await process.WaitForExitAsync();
            if (!IsDisposed) status.Text = process.ExitCode != 0 ? HostText.Format("ClientEngineExitCode", process.ExitCode)
                : action == "pair" ? HostText.Get("ClientPairingDone") : HostText.Get("ReturnedToClient");
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        { if (!IsDisposed) status.Text = e.Message; }
        finally { if (!IsDisposed) pair.Enabled = desktop.Enabled = browse.Enabled = true; }
    }
}
