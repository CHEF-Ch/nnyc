using System.Globalization;
using System.Net;
using System.Security.Cryptography;

namespace NnycHost;

internal sealed class PairingWindow : Form
{
    private readonly SunshinePairingApi api;
    private readonly string request = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
    private readonly string pin = RandomNumberGenerator.GetInt32(10000).ToString("D4", CultureInfo.InvariantCulture);
    private readonly DateTimeOffset expires = DateTimeOffset.UtcNow.AddMinutes(2);
    private readonly CancellationTokenSource close = new();
    private readonly System.Windows.Forms.Timer poll = new() { Interval = 1000 };
    private readonly Label status = new() { Dock = DockStyle.Fill, Text = "请在安卓 nnyc 扫码，或粘贴邀请并点「添加设备」。" };
    private readonly Button allow = new() { Text = "允许", Enabled = false, AutoSize = true };
    private readonly Button deny = new() { Text = "拒绝", Enabled = false, AutoSize = true };
    private readonly PictureBox qr = new() { Dock = DockStyle.Fill, BackColor = Color.White, SizeMode = PictureBoxSizeMode.Zoom };
    private PendingPairing? current;
    private bool deciding;

    public PairingWindow(IPAddress address, SunshinePairingApi api)
    {
        this.api = api;
        Text = "nnyc 扫码配对";
        ClientSize = new Size(460, 520);
        MinimumSize = new Size(380, 440);
        StartPosition = FormStartPosition.CenterParent;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(18) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var done = new Button { Text = "关闭", AutoSize = true, DialogResult = DialogResult.Cancel };
        var copy = new Button { Text = "复制邀请", AutoSize = true };
        actions.Controls.AddRange([done, allow, deny, copy]);
        CancelButton = done;
        layout.Controls.Add(status, 0, 0);
        layout.Controls.Add(qr, 0, 1);
        layout.Controls.Add(actions, 0, 2);
        Controls.Add(layout);
        string code = HostCode.Pairing(address, pin, request, api.Fingerprint, expires.ToUnixTimeSeconds());
        copy.Click += (_, _) => {
            if (DateTimeOffset.UtcNow >= expires || qr.Image == null) return;
            try { Clipboard.SetText(code); }
            catch (System.Runtime.InteropServices.ExternalException) { status.Text = "剪贴板忙，请重试。"; }
        };
        WindowActions.StyleButtons(this, allow);
        using var imageBytes = new MemoryStream(HostCode.Render(code));
        using var image = Image.FromStream(imageBytes);
        qr.Image = new Bitmap(image);

        poll.Tick += async (_, _) => await PollAsync();
        allow.Click += async (_, _) => await DecideAsync(true);
        deny.Click += async (_, _) => await DecideAsync(false);
        Shown += (_, _) => poll.Start();
        FormClosed += (_, _) => { poll.Stop(); close.Cancel(); };
    }

    private async Task PollAsync()
    {
        poll.Stop();
        if (close.IsCancellationRequested || deciding) return;
        if (DateTimeOffset.UtcNow >= expires)
        {
            Finish("配对码已过期。关闭窗口后可重新生成。");
            return;
        }
        try
        {
            var pending = await api.ReadPendingAsync(close.Token);
            if (close.IsCancellationRequested || IsDisposed) return;
            var matching = pending.Where(p => string.Equals(p.Name, "nnyc-" + request, StringComparison.Ordinal)).ToArray();
            current = matching.Length == 1 ? matching[0] : null;
            allow.Enabled = deny.Enabled = current != null;
            status.Text = matching.Length > 1 ? "检测到重复请求，请关闭后重新生成配对码。"
                : current != null ? $"收到来自 {current.Address} 的配对请求。确认后点「允许」。"
                : "请在安卓 nnyc 扫码，或粘贴邀请并点「添加设备」。";
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            if (!close.IsCancellationRequested) Finish("无法读取 Sunshine 的待配对请求。可改用手动配对。");
            return;
        }
        if (!close.IsCancellationRequested) poll.Start();
    }

    private async Task DecideAsync(bool accept)
    {
        if (deciding || current == null) return;
        if (DateTimeOffset.UtcNow >= expires)
        {
            Finish("配对码已过期。关闭窗口后可重新生成。");
            return;
        }
        deciding = true;
        poll.Stop();
        allow.Enabled = deny.Enabled = false;
        try
        {
            var approved = await api.DecideAsync(current.Id, accept ? pin : null, close.Token);
            if (!close.IsCancellationRequested)
                Finish(approved ? (accept ? "配对确认已提交，请在控制端查看结果。" : "已拒绝配对。")
                    : "Sunshine 未能完成配对。请重新生成配对码。");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (!close.IsCancellationRequested) Finish("配对请求未完成。请检查平板连接或使用手动配对。");
        }
    }

    private void Finish(string message)
    {
        poll.Stop();
        current = null;
        allow.Enabled = deny.Enabled = false;
        status.Text = message;
        var old = qr.Image;
        qr.Image = null;
        old?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            poll.Dispose();
            qr.Image?.Dispose();
            close.Cancel();
            close.Dispose();
        }
        base.Dispose(disposing);
    }
}
