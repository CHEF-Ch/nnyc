using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace NnycHost;

internal sealed class DeviceToolsWindow : Form
{
    private IPAddress address;
    private readonly PrivacyCurtain curtain;
    private readonly PrivacyScreensavers screensavers = new(Path.Combine(AppContext.BaseDirectory, "screensavers"));
    private readonly StatusLabel status = new();
    private readonly Button start = new() { Text = HostText.Get("ToolsEnable"), AutoSize = true };
    private readonly Button choose = new() { Text = HostText.Get("ToolsChangeFolder"), AutoSize = true };
    private readonly Button stop = new() { Text = HostText.Get("ToolsPause"), AutoSize = true, Enabled = false };
    private static string PausedRestartHint => HostText.Format("ToolsPausedRestartHint", HostText.Get("ToolsEnable"));
    private readonly System.Windows.Forms.Timer tick = new() { Interval = 500 };
    private DeviceToolsServer? server;
    private DeviceToolsServer? tunnel;
    internal bool TunnelAvailable => tunnel != null;
    private string folder = Path.Combine(AppContext.BaseDirectory, "shared");
    internal event Action<bool>? RunningChanged;
    internal IPAddress Address => address;
    internal string Folder => folder;

    internal DeviceToolsWindow(IPAddress address)
    {
        this.address = address;
        curtain = new PrivacyCurtain(screensavers);
        Text = HostText.Get("ToolsTitle");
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
        var hide = new Button { Text = HostText.Get("HideWindow"), AutoSize = true };
        actions.Controls.AddRange([start, choose, stop, hide]);
        layout.Controls.Add(status, 0, 0);
        layout.Controls.Add(actions, 0, 2);
        Controls.Add(layout);
        WindowTheme.Apply(this, start);
        start.Click += (_, _) => EnableTools();
        choose.Click += (_, _) => ChooseFolder();
        stop.Click += (_, _) => StopTools(PausedRestartHint);
        hide.Click += (_, _) => Hide();
        tick.Tick += (_, _) => curtain.CheckLease();
        FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            StopTools(PausedRestartHint);
            Hide();
        };
        status.Text = HostText.Get("ToolsPaused");
    }

    private void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = HostText.Get("ToolsFolderPrompt"), UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string path = dialog.SelectedPath;
        if (Path.TrimEndingDirectorySeparator(path) == Path.TrimEndingDirectorySeparator(Path.GetPathRoot(path)!))
        {
            status.Text = HostText.Get("ToolsDedicatedFolder");
            return;
        }
        bool wasRunning = server != null;
        if (wasRunning) StopTools("");
        folder = path;
        if (wasRunning) EnableTools();
        else status.Text = HostText.Format("ToolsPausedWithFolder", folder);
    }

    internal void EnableTools() => StartServer();

    /// <summary>Moves the listener to another address without losing the folder or pause state.</summary>
    internal bool TryRebind(IPAddress next, out string? reason)
    {
        reason = null;
        if (next.Equals(address)) return true;
        if (curtain.InUse)
        {
            reason = HostText.Get("ToolsAddressPrivacyActive");
            return false;
        }
        bool wasRunning = server != null;
        if (wasRunning) StopServer();
        address = next;
        if (wasRunning) StartServer();
        else status.Text = HostText.Format("ToolsPausedWithFolder", folder);
        return true;
    }

    private void StartServer()
    {
        if (server != null) return;
        try
        {
            string statePath = DeviceToolsIdentity.SunshineStatePath();
            // The share folder is created and validated per file operation, not here, so a detached
            // or unreadable folder still leaves device tools, the tunnel and privacy running.
            _ = Handle;
            var certificate = DeviceToolsIdentity.LoadHostCertificate();
            try
            {
                server = new DeviceToolsServer(address, folder, DispatchPrivacyAsync,
                    certificate, peer => DeviceToolsIdentity.IsPairedClient(statePath, peer), screensavers: screensavers);
            }
            catch { certificate.Dispose(); throw; }
            // No wildcard listener. The embedded core proxies only to loopback.
            try {
                var local = DeviceToolsIdentity.LoadHostCertificate();
                try {
                    tunnel = new DeviceToolsServer(IPAddress.Loopback, folder, DispatchPrivacyAsync,
                        local, peer => DeviceToolsIdentity.IsPairedClient(statePath, peer), screensavers: screensavers);
                } catch { local.Dispose(); throw; }
            } catch (SocketException) { tunnel = null; }
            status.Text = HostText.Format("ToolsRunningWithAddress", new IPEndPoint(address, server.Port), folder);
            ManagedNetwork.Current.DirectAddress = address;
            stop.Enabled = true;
            start.Enabled = false;
            tick.Start();
            RunningChanged?.Invoke(true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SocketException
            or System.Security.Cryptography.CryptographicException or InvalidOperationException)
        {
            StopTools(HostText.Format("ToolsEnableFailed", e.Message));
        }
    }

    private Task<string> DispatchPrivacyAsync(string operation, string? session, CancellationToken token)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        BeginInvoke(async () =>
        {
            if (token.IsCancellationRequested || server == null) { completion.TrySetCanceled(); return; }
            try { completion.TrySetResult(await curtain.DispatchAsync(operation, session, token)); }
            catch (OperationCanceledException) { completion.TrySetCanceled(token); }
            catch (Exception e) { completion.TrySetException(e); }
        });
        return completion.Task.WaitAsync(token);
    }

    private void StopServer()
    {
        ManagedNetwork.Current.DirectAddress = null;
        tunnel?.Dispose();
        tunnel = null;
        tick.Stop();
        var oldServer = server;
        server = null;
        oldServer?.Dispose();
        stop.Enabled = false;
        start.Enabled = true;
    }

    private void StopTools(string message)
    {
        StopServer();
        curtain.Dispose();
        status.Text = message;
        RunningChanged?.Invoke(false);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x02B1 && message.WParam.ToInt32() == 7) curtain.Dispose();
        base.WndProc(ref message);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        curtain.CanObserveLock = WTSRegisterSessionNotification(Handle, 0);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (curtain.CanObserveLock) WTSUnRegisterSessionNotification(Handle);
        curtain.CanObserveLock = false;
        base.OnHandleDestroyed(e);
    }

    [DllImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSRegisterSessionNotification(IntPtr window, uint flags);

    [DllImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr window);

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
