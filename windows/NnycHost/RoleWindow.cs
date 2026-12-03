using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;

namespace NnycHost;

internal static class WindowActions
{
    internal static void StyleButtons(Control parent, Button primary)
    {
        if (SystemInformation.HighContrast && parent is Form) parent.BackColor = SystemColors.Window;
        foreach (Control child in parent.Controls)
        {
            if (child is Button button)
            {
                if (SystemInformation.HighContrast) {
                    button.FlatStyle = FlatStyle.System;
                    button.UseVisualStyleBackColor = true;
                    continue;
                }
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = Color.FromArgb(30, 98, 112);
                button.BackColor = button == primary ? Color.FromArgb(20, 89, 105) : Color.White;
                button.ForeColor = button == primary ? Color.White : Color.FromArgb(20, 64, 76);
                button.Padding = new Padding(5, 2, 5, 2);
            }
            else if (child.HasChildren) StyleButtons(child, primary);
        }
    }
}

internal sealed class RoleWindow : Form
{
    internal RoleWindow()
    {
        Text = "nnyc";
        AccessibleDescription = "选择控制其他电脑或允许控制本机。";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Segoe UI", 12);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(242, 247, 248);
        ClientSize = new Size(530, 345);
        MinimumSize = SizeFromClientSize(new Size(455, 315));
        var grid = new TableLayoutPanel { Padding = new Padding(28), Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 69));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        grid.Controls.Add(new Label { Text = "nnyc", Font = new Font(Font.FontFamily, 25, FontStyle.Bold), Dock = DockStyle.Fill }, 0, 0);
        var client = new Button { Text = "控制其他电脑", Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 8) };
        var host = new Button { Text = "允许控制本机", Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 8) };
        grid.Controls.Add(client, 0, 1);
        grid.Controls.Add(host, 0, 2);
        var state = new Label { Dock = DockStyle.Fill, Text = $"选择这次要使用的身份。  ·  {Application.ProductVersion?.Split('+')[0]}", TextAlign = ContentAlignment.MiddleLeft };
        grid.Controls.Add(state, 0, 3);
        Controls.Add(grid);
        WindowActions.StyleButtons(this, client);
        client.Click += async (_, _) => {
            client.Enabled = host.Enabled = false;
            state.Text = "正在准备 PC 控制端…";
            try {
                string exe = await Task.Run(() => DesktopEngine.Prepare(AppContext.BaseDirectory));
                if (IsDisposed) return;
                using var window = new ControllerWindow(exe);
                window.ShowDialog(this);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
            { if (!IsDisposed) MessageBox.Show(this, e.Message, "无法打开控制端"); }
            finally { if (!IsDisposed) { client.Enabled = host.Enabled = true; state.Text = "选择这次要使用的身份。"; } }
        };
        host.Click += async (_, _) => {
            client.Enabled = host.Enabled = false;
            try {
                if (!SetupInstall.ServicePresent && MessageBox.Show(this, "允许安装并启动 Sunshine 被控服务？", "启用被控端",
                        MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                int result = await SetupInstall.EnsureServiceAsync(false);
                if (IsDisposed) return;
                if (result != 0) { MessageBox.Show(this, result == 3010 ? "请重启电脑后再打开被控端。" : $"服务安装返回 {result}。"); return; }
                await SetupInstall.FinishFirstLoginAsync();
                if (IsDisposed) return;
                using var window = new HostWindow();
                window.ShowDialog(this);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                or InvalidOperationException or HttpRequestException or CryptographicException or OperationCanceledException or System.Text.Json.JsonException)
            { if (!IsDisposed) MessageBox.Show(this, e.Message, "无法打开被控端"); }
            finally { if (!IsDisposed) client.Enabled = host.Enabled = true; }
        };
    }
}

internal sealed class ControllerWindow : Form
{
    private readonly TextBox address = new() { Dock = DockStyle.Fill, AccessibleName = "被控电脑地址" };
    private readonly Label status = new() { Dock = DockStyle.Fill, AutoSize = true };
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
        ClientSize = new Size(530, 255);
        MinimumSize = SizeFromClientSize(new Size(500, 242));
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22), ColumnCount = 1, RowCount = 4 };
        foreach (int h in new[] { 38, 46, 56 }) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.Controls.Add(new Label { Text = "被控电脑的 IP 地址或主机名", Dock = DockStyle.Fill }, 0, 0);
        grid.Controls.Add(address, 0, 1);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
        actions.Controls.AddRange([desktop, pair, browse]);
        grid.Controls.Add(actions, 0, 2);
        grid.Controls.Add(status, 0, 3);
        Controls.Add(grid);
        WindowActions.StyleButtons(this, desktop);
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
                status.Text = "PC 串流窗口已打开。";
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
