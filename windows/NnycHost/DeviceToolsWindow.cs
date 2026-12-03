using System.Net;

namespace NnycHost;

internal sealed class DeviceToolsWindow : Form
{
    private readonly IPAddress address;
    private readonly PrivacyCurtain curtain;
    private readonly StatusLabel status = new() { Text = "选择一个专用共享目录。获准设备可下载该目录顶层文件，也可上传新文件。" };
    private readonly QrPicture qr = new() { Dock = DockStyle.Fill, BackColor = Color.White };
    private readonly Button start = new() { Text = "选择目录并启用", AutoSize = true };
    private readonly Button copy = new() { Text = "复制授权码", AutoSize = true, Enabled = false };
    private readonly Button stop = new() { Text = "停止共享并撤销", AutoSize = true, Enabled = false };
    private readonly System.Windows.Forms.Timer tick = new() { Interval = 500 };
    private DeviceToolsServer? server;

    internal DeviceToolsWindow(IPAddress address)
    {
        this.address = address;
        curtain = new PrivacyCurtain(this);
        Text = "nnyc · Pad 设备工具授权";
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        WindowSizing.UseLogicalClientSize(this, new Size(560, 510), new Size(480, 405));
        StartPosition = FormStartPosition.CenterParent;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(18) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        actions.Controls.AddRange([start, copy, stop]);
        layout.Controls.Add(status, 0, 0);
        layout.Controls.Add(qr, 0, 1);
        layout.Controls.Add(actions, 0, 2);
        Controls.Add(layout);
        WindowTheme.Apply(this, start);
        start.Click += (_, _) => EnableTools();
        stop.Click += (_, _) => StopTools("已停止共享并撤销 Pad 授权。");
        copy.Click += (_, _) =>
        {
            if (server?.HasInvite != true) return;
            try { Clipboard.SetText(server.Invitation); }
            catch (System.Runtime.InteropServices.ExternalException) { status.Text = "剪贴板忙，请直接扫码。"; }
        };
        tick.Tick += (_, _) =>
        {
            curtain.CheckLease();
            if (server == null || server.HasInvite) return;
            ClearQr();
            if (server.HasClient)
                status.Text = "Pad 已授权。它可以在「设备工具」操作。关闭本窗口会撤销授权。";
            else StopTools("授权码已过期，请重新启用。");
        };
    }

    private void EnableTools()
    {
        if (server != null) return;
        using var dialog = new FolderBrowserDialog { Description = "选择只用于 nnyc 文件交换的目录", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string path = dialog.SelectedPath;
        if (Path.TrimEndingDirectorySeparator(path) == Path.TrimEndingDirectorySeparator(Path.GetPathRoot(path)!))
        {
            status.Text = "请选一个专用文件夹。";
            return;
        }
        try
        {
            server = new DeviceToolsServer(address, path, DispatchPrivacyAsync);
            using var png = new MemoryStream(HostCode.Render(server.Invitation, 1));
            using var image = Image.FromStream(png);
            qr.Image = new Bitmap(image);
            status.Text = "在 Pad 的设备菜单打开「设备工具」扫码。授权码五分钟内有效，仅可用一次。";
            copy.Enabled = stop.Enabled = true;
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

    private void ClearQr()
    {
        copy.Enabled = false;
        var image = qr.Image;
        qr.Image = null;
        image?.Dispose();
    }

    private void StopTools(string message)
    {
        tick.Stop();
        var oldServer = server;
        server = null;
        oldServer?.Dispose();
        curtain.Dispose();
        ClearQr();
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
