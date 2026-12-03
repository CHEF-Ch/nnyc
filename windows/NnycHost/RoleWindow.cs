using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;

namespace NnycHost;

internal sealed class RoleWindow : Form
{
    internal RoleWindow()
    {
        Text = "nnyc";
        AccessibleDescription = "选择控制其他电脑或允许控制本机。";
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
        var client = new Button { Text = "控制其他电脑", Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 8) };
        var host = new Button { Text = "允许控制本机", Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 8) };
        grid.Controls.Add(client, 0, 1);
        grid.Controls.Add(host, 0, 2);
        string ready = $"选择这次要使用的身份。  ·  {Application.ProductVersion?.Split('+')[0]}";
        var state = new StatusLabel { Text = ready };
        grid.Controls.Add(state, 0, 3);
        var toTray = new Button { Text = "收起到系统托盘", AutoSize = true, Anchor = AnchorStyles.Right };
        toTray.AccessibleDescription = "可从任务栏通知区域重新打开 nnyc。";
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
                trayMenu.Items.Add("打开 nnyc", null, (_, _) => DesktopWindowLifetime.BringBack(this));
                trayMenu.Items.Add("退出 nnyc 助手", null, (_, _) => Close());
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
            state.Text = "正在准备 PC 控制端…";
            try {
                string exe = await Task.Run(() => DesktopEngine.Prepare(AppContext.BaseDirectory));
                if (IsDisposed) return;
                using var window = new ControllerWindow(exe);
                window.ShowDialog(this);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
            { if (!IsDisposed) MessageBox.Show(this, e.Message, "无法打开控制端"); }
            finally { if (!IsDisposed) { client.Enabled = host.Enabled = toTray.Enabled = true; state.Text = ready; } }
        };
        host.Click += async (_, _) => {
            client.Enabled = host.Enabled = toTray.Enabled = false;
            try {
                if (!SetupInstall.ServicePresent && MessageBox.Show(this, "允许安装并启动 Sunshine 被控服务？", "启用被控端",
                        MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                state.Text = "正在检查 Sunshine 服务…";
                int result = await SetupInstall.EnsureServiceAsync(false, () => {
                    state.Text = "请在 Windows 权限窗口确认，授权后请等待 Sunshine 准备完成。";
                    Update();
                });
                if (IsDisposed) return;
                if (result is SetupInstall.ElevationCancelled or SetupInstall.MsiCancelled)
                {
                    state.Text = result == SetupInstall.ElevationCancelled ? "已取消管理员授权。" : "已取消 Sunshine 安装。";
                    return;
                }
                if (result != 0) { MessageBox.Show(this, result == 3010 ? "请重启电脑后再打开被控端。" : $"服务安装返回 {result}。"); return; }
                state.Text = "正在检查 Sunshine 本机登录…";
                await SetupInstall.FinishFirstLoginAsync();
                if (IsDisposed) return;
                using var window = new HostWindow();
                window.ShowDialog(this);
                state.Text = ready;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                or InvalidOperationException or HttpRequestException or CryptographicException or OperationCanceledException or System.Text.Json.JsonException)
            { if (!IsDisposed) MessageBox.Show(this, e.Message, "无法打开被控端"); }
            finally { if (!IsDisposed) client.Enabled = host.Enabled = toTray.Enabled = true; }
        };
    }
}

internal sealed class ControllerWindow : Form
{
    private readonly TextBox address = new() { Dock = DockStyle.Fill, AccessibleName = "被控电脑地址" };
    private readonly StatusLabel status = new();
    private readonly Button pair = new() { Text = "配对电脑", AutoSize = true };
    private readonly Button desktop = new() { Text = "打开桌面", AutoSize = true };
    private readonly Button browse = new() { Text = "设备与游戏列表", AutoSize = true };
    private readonly string exe;

    internal ControllerWindow(string exe)
    {
        this.exe = exe;
        Text = "nnyc · 控制其他电脑";
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        WindowSizing.UseLogicalClientSize(this, new Size(530, 255), new Size(500, 242));
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22), ColumnCount = 1, RowCount = 4, AutoScroll = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < grid.RowCount; row++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(new Label { Text = "被控电脑的 IP 地址或主机名", AutoSize = true }, 0, 0);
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
            status.Text = "请输入有效的主机名、IPv4 或 IPv6 地址。";
            address.Focus();
            return;
        }
        pair.Enabled = desktop.Enabled = browse.Enabled = false;
        try {
            string[] args;
            if (action == "pair") {
                string digits = RandomNumberGenerator.GetInt32(10000).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
                args = ["pair", target, "--pin", digits];
                status.Text = $"在被控电脑的 nnyc 中选择「输入控制端 PIN」，输入 {digits}。";
            }
            else {
                args = action == "stream" ? ["stream", target, "Desktop", "--no-quit-after"] : [];
                status.Text = action == "stream" ? "正在打开远程桌面…" : "正在打开设备与游戏列表…";
            }
            using Process process = DesktopEngine.Launch(exe, args);
            await process.WaitForExitAsync();
            if (!IsDisposed) status.Text = process.ExitCode != 0 ? $"PC 控制组件返回 {process.ExitCode}。请核对主机地址、网络和配对状态。"
                : action == "pair" ? "配对流程已结束。可打开桌面验证连接。" : "已返回控制端。";
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        { if (!IsDisposed) status.Text = e.Message; }
        finally { if (!IsDisposed) pair.Enabled = desktop.Enabled = browse.Enabled = true; }
    }
}
