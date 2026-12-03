using System.Net;

namespace NnycHost;

internal sealed class DeviceToolsWindow : Form
{
    private readonly IPAddress address;
    private readonly PrivacyCurtain curtain;
    private readonly PrivacyScreensavers screensavers = new(Path.Combine(AppContext.BaseDirectory, "screensavers"));
    private readonly StatusLabel status = new();
    private readonly Button start = new() { Text = "启用设备工具", AutoSize = true };
    private readonly Button choose = new() { Text = "更换共享文件夹", AutoSize = true };
    private readonly Button stop = new() { Text = "暂停设备工具", AutoSize = true, Enabled = false };
    private readonly System.Windows.Forms.Timer tick = new() { Interval = 500 };
    private DeviceToolsServer? server;
    private string folder = Path.Combine(AppContext.BaseDirectory, "shared");

    internal DeviceToolsWindow(IPAddress address)
    {
        this.address = address;
        curtain = new PrivacyCurtain(this, screensavers);
        Text = "nnyc · 设备工具";
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        WindowSizing.UseLogicalClientSize(this, new Size(560, 220), new Size(480, 190));
        StartPosition = FormStartPosition.CenterParent;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(18) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        actions.Controls.AddRange([start, choose, stop]);
        layout.Controls.Add(status, 0, 0);
        layout.Controls.Add(actions, 0, 2);
        Controls.Add(layout);
        WindowTheme.Apply(this, start);
        start.Click += (_, _) => EnableTools();
        choose.Click += (_, _) => ChooseFolder();
        stop.Click += (_, _) => StopTools("已暂停设备工具。");
        tick.Tick += (_, _) => curtain.CheckLease();
        FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Hide();
        };
        EnableTools();
    }

    private void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "选择只用于 nnyc 文件交换的目录", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string path = dialog.SelectedPath;
        if (Path.TrimEndingDirectorySeparator(path) == Path.TrimEndingDirectorySeparator(Path.GetPathRoot(path)!))
        {
            status.Text = "请选一个专用文件夹。";
            return;
        }
        StopTools("");
        folder = path;
        EnableTools();
    }

    private void EnableTools()
    {
        if (server != null) return;
        try
        {
            string statePath = DeviceToolsIdentity.SunshineStatePath();
            Directory.CreateDirectory(folder);
            _ = Handle;
            var certificate = DeviceToolsIdentity.LoadHostCertificate();
            try
            {
                server = new DeviceToolsServer(address, folder, DispatchPrivacyAsync,
                    certificate, peer => DeviceToolsIdentity.IsPairedClient(statePath, peer), screensavers: screensavers);
            }
            catch { certificate.Dispose(); throw; }
            status.Text = $"已配对的设备可直接使用隐私屏和文件传输。\r\n共享文件夹：{folder}";
            stop.Enabled = true;
            start.Enabled = false;
            tick.Start();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException
            or System.Security.Cryptography.CryptographicException or InvalidOperationException)
        {
            StopTools($"无法启用设备工具。{e.Message}");
        }
    }

    private Task<string> DispatchPrivacyAsync(string operation, CancellationToken token)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        BeginInvoke(() =>
        {
            if (token.IsCancellationRequested || server == null) { completion.TrySetCanceled(); return; }
            try { completion.TrySetResult(curtain.Dispatch(operation)); }
            catch (Exception e) { completion.TrySetException(e); }
        });
        return completion.Task.WaitAsync(token);
    }

    private void StopTools(string message)
    {
        tick.Stop();
        var oldServer = server;
        server = null;
        oldServer?.Dispose();
        curtain.Dispose();
        stop.Enabled = false;
        start.Enabled = true;
        status.Text = message;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0312 && message.WParam.ToInt32() == PrivacyCurtain.HotkeyId)
        {
            curtain.Dispose();
            return;
        }
        base.WndProc(ref message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            StopTools("");
            tick.Dispose();
        }
        base.Dispose(disposing);
    }
}
