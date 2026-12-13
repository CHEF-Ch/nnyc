using System.Runtime.InteropServices;

namespace NnycHost;

internal readonly record struct HostStatus(bool Sunshine, bool Tools, bool Loopback, bool Network, bool Privacy)
{
    internal string Summary =>
        $"串流服务 {(Sunshine ? "可用" : "未就绪")}    设备工具 {(Tools ? "运行中" : "未运行")}    " +
        $"EasyTier {(Network ? Loopback ? "运行中" : "运行中，工具不可用" : "未运行")}    隐私屏 {(Privacy ? "已开启" : "未开启")}";
}

internal sealed partial class HostWindow
{
    private readonly TabControl pages = new() { Dock = DockStyle.Fill };
    private readonly StatusLabel summary = new() { Margin = new Padding(6, 4, 6, 12) };
    private readonly StatusLabel toolsStatus = new();
    private readonly Button toggleTools = new() { AutoSize = true };
    private readonly Button folderButton = new() { Text = HostText.Get("ToolsChangeFolder"), AutoSize = true };
    private readonly System.Windows.Forms.Timer monitor = new() { Interval = 1000 };
    private readonly ContextMenuStrip trayMenu = new();
    private readonly NotifyIcon tray = new();
    private NetworkPanel networkPanel = null!;
    private bool observesLock, exiting, probing;
    private int seconds;
    private int probeVersion;

    private void BuildDashboard(Control pairingPage)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(14) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var footer = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        var hide = new Button { Name = "ToTray", Text = "收至托盘", AutoSize = true };
        var exit = new Button { Text = "退出主机", AutoSize = true };
        hide.Click += (_, _) => ToTray();
        exit.Click += (_, _) => ExitHost();
        footer.Controls.AddRange([hide, exit, new Label {
            AutoSize = true, Margin = new Padding(10,12,0,0), Text = "关闭窗口将收至托盘，主机继续运行。"
        }]);
        layout.Controls.Add(summary, 0, 0);
        layout.Controls.Add(pages, 0, 1);
        layout.Controls.Add(footer, 0, 2);
        Controls.Add(layout);
        void AddPage(string title, Control content)
        {
            var page = new TabPage(title) { BackColor = BackColor };
            page.Controls.Add(content);
            pages.TabPages.Add(page);
        }
        AddPage("连接与配对", pairingPage);
        AddPage("设备工具与共享", BuildToolsPage());
        networkPanel = new NetworkPanel(async combined => {
            var api = await GetPairingApiAsync(this, closed.Token);
            if (!IsDisposed && api != null) await ShowNetworkInvitationAsync(this, api, combined);
        });
        AddPage("内嵌组网", networkPanel);
        pages.SelectedIndexChanged += async (_, _) =>
        {
            AcceptButton = pages.SelectedIndex == 0 ? pairing : null;
            RenderStatus();
            if (pages.SelectedIndex == 2) await networkPanel.RefreshAsync();
            else networkPanel.PrepareInvitation(false);
        };
        tray.Icon = windowIcon ?? SystemIcons.Application;
        tray.Text = "nnyc · 主机";
        tray.ContextMenuStrip = trayMenu;
        trayMenu.Items.Add("打开主机", null, (_, _) => DesktopWindowLifetime.BringBack(this));
        trayMenu.Items.Add("退出主机", null, (_, _) => ExitHost());
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) DesktopWindowLifetime.BringBack(this); };
        FormClosing += (_, e) =>
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing && tray.Visible)
            {
                e.Cancel = true;
                ToTray();
            }
        };
        monitor.Tick += async (_, _) =>
        {
            RenderStatus();
            if (++seconds % 15 == 0 && !refreshing && !probing && !pairingActive)
            {
                probing = true;
                try { await ProbeServicesAsync(); }
                catch (OperationCanceledException) { }
                finally { probing = false; }
            }
        };
    }

    private Control BuildToolsPage()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18),
            ColumnCount = 1, RowCount = 3, AutoScroll = true };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        actions.Controls.AddRange([toggleTools, folderButton]);
        panel.Controls.Add(toolsStatus, 0, 0);
        panel.Controls.Add(actions, 0, 1);
        panel.Controls.Add(new StatusLabel { Text = "共享目录按 Windows 用户保存。已配对设备可以切换目录。\n暂停设备工具会停止文件传输服务并解除隐私屏，Sunshine 串流服务独立运行。", Margin = new Padding(3,16,3,3) }, 0, 2);
        toggleTools.Name = "ToggleTools";
        toggleTools.Click += (_, _) =>
        {
            if (services == null) return;
            if (services.Running)
            {
                if (!ConfirmUncover()) return;
                services.PauseTools();
            }
            else services.EnableTools();
            RenderStatus();
        };
        folderButton.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = HostText.Get("ToolsFolderPrompt"),
                UseDescriptionForTitle = true, InitialDirectory = services?.Folder ?? "" };
            if (dialog.ShowDialog(this) == DialogResult.OK) services?.SelectFolder(dialog.SelectedPath);
            RenderStatus();
        };
        return panel;
    }

    private async Task StartHostAsync()
    {
        tray.Visible = true;
        await RefreshAddressesAsync();
        if (IsDisposed || closed.IsCancellationRequested) return;
        monitor.Start();
        if (ManagedNetwork.Current.Enabled)
        {
            try { await ManagedNetwork.Current.StartAsync(ManagedNetwork.Discovery, closed.Token); }
            catch (Exception) when (!IsDisposed) { hostStatus.Text = "内嵌组网未恢复，请在「内嵌组网」页检查连接。"; }
            catch (Exception) when (IsDisposed) { return; }
        }
        if (!IsDisposed) { networkPanel.Sync(); RenderStatus(); }
    }

    private async Task ProbeServicesAsync()
    {
        int version = ++probeVersion;
        var stream = ProbeLocalPortAsync(47989, closed.Token);
        var management = ProbeLocalPortAsync(47990, closed.Token);
        await Task.WhenAll(stream, management);
        if (version != probeVersion || IsDisposed || closed.IsCancellationRequested) return;
        streamPortReady = await stream;
        pairingPortReady = await management;
        UpdateActions();
        RenderStatus();
    }

    private void RenderStatus()
    {
        if (IsDisposed || Disposing) return;
        var state = new HostStatus(streamPortReady, services?.Running == true, services?.TunnelAvailable == true,
            ManagedNetwork.Current.Running, services?.PrivacyActive == true);
        summary.Text = state.Summary;
        tray.Text = "nnyc · " + (state.Tools ? "设备工具运行中" : "设备工具未运行") + (state.Privacy ? " · 隐私屏开启" : "");
        folderButton.Enabled = toggleTools.Enabled = services != null;
        toggleTools.Text = HostText.Get(state.Tools ? "ToolsPause" : "ToolsEnable");
        toolsStatus.Text = services?.Message ?? HostText.Get("ChoosePadReachableAddress");
    }

    private bool ConfirmUncover() => services?.PrivacyActive != true ||
        MessageBox.Show(this, "继续会解除隐私屏，电脑画面将恢复可见。是否继续？",
            "隐私屏正在运行", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private void ToTray()
    {
        tray.Visible = true;
        Hide();
    }

    internal void ExitHost()
    {
        if (!ConfirmUncover()) return;
        exiting = true;
        Close();
    }

    private void ShutDownDashboard()
    {
        monitor.Dispose();
        tray.Visible = false;
        tray.Dispose();
        trayMenu.Dispose();
        services?.Dispose();
        ManagedNetwork.Current.Dispose();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x02B1 && message.WParam.ToInt32() == 7) services?.SessionLocked();
        base.WndProc(ref message);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        observesLock = WTSRegisterSessionNotification(Handle, 0);
        if (services != null) services.CanObserveLock = observesLock;
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (observesLock) WTSUnRegisterSessionNotification(Handle);
        observesLock = false;
        if (services != null) services.CanObserveLock = false;
        base.OnHandleDestroyed(e);
    }

    [DllImport("wtsapi32.dll")]
    private static extern bool WTSRegisterSessionNotification(IntPtr window, uint flags);
    [DllImport("wtsapi32.dll")]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr window);
}
