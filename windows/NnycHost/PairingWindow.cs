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
    private readonly StatusLabel status = new() { Text = "请在安卓 nnyc 扫码，或粘贴邀请并点「添加设备」。" };
    private readonly Button allow = new() { Text = "允许", Enabled = false, AutoSize = true };
    private readonly Button deny = new() { Text = "拒绝", Enabled = false, AutoSize = true };
    private readonly Button copy = new() { Text = "复制邀请", AutoSize = true };
    private readonly Button renew = new() { Text = "重新生成", Visible = false, AutoSize = true, DialogResult = DialogResult.Retry };
    private readonly Button done = new() { Text = "关闭", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly Label remaining = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AccessibleName = "邀请剩余时间" };
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 250 };
    private readonly PictureBox qr = new QrPicture() { Dock = DockStyle.Fill, BackColor = Color.White, SizeMode = PictureBoxSizeMode.Zoom };
    private PendingPairing? current;
    private bool deciding;

    public PairingWindow(IPAddress address, SunshinePairingApi api)
    {
        this.api = api;
        Text = "nnyc 扫码配对";
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        WindowSizing.UseLogicalClientSize(this, new Size(510, 525), new Size(475, 405));
        StartPosition = FormStartPosition.CenterParent;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(18) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        remaining.AutoSize = true;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        actions.Controls.AddRange([done, allow, deny, copy, renew]);
        CancelButton = done;
        layout.Controls.Add(status, 0, 0);
        layout.Controls.Add(qr, 0, 1);
        layout.Controls.Add(remaining, 0, 2);
        layout.Controls.Add(actions, 0, 3);
        Controls.Add(layout);
        string code = HostCode.Pairing(address, pin, request, api.Fingerprint, expires.ToUnixTimeSeconds());
        copy.Click += (_, _) => {
            if (DateTimeOffset.UtcNow >= expires || qr.Image == null) return;
            try { Clipboard.SetText(code); copy.Text = "已复制"; }
            catch (System.Runtime.InteropServices.ExternalException) { status.Text = "剪贴板忙，请重试。"; }
        };
        WindowTheme.Apply(this, allow);
        using var imageBytes = new MemoryStream(HostCode.Render(code, 1));
        using var image = Image.FromStream(imageBytes);
        qr.Image = new Bitmap(image);

        poll.Tick += async (_, _) => await PollAsync();
        allow.Click += async (_, _) => await DecideAsync(true);
        deny.Click += async (_, _) => await DecideAsync(false);
        void UpdateClock()
        {
            int seconds = Math.Max(0, (int)Math.Ceiling((expires - DateTimeOffset.UtcNow).TotalSeconds));
            if (seconds == 0 && !deciding) { Finish("配对邀请已过期。", retryable: true); return; }
            remaining.Text = $"邀请剩余 {seconds / 60:D2}:{seconds % 60:D2}";
        }
        clock.Tick += (_, _) => UpdateClock();
        Shown += (_, _) => { UpdateClock(); clock.Start(); poll.Start(); };
        FormClosed += (_, _) => { poll.Stop(); clock.Stop(); close.Cancel(); };
    }

    private async Task PollAsync()
    {
        poll.Stop();
        if (close.IsCancellationRequested || deciding) return;
        if (DateTimeOffset.UtcNow >= expires)
        {
            Finish("配对邀请已过期。", retryable: true);
            return;
        }
        try
        {
            var pending = await api.ReadPendingAsync(close.Token);
            if (close.IsCancellationRequested || IsDisposed || qr.Image == null || deciding) return;
            var matching = pending.Where(p => string.Equals(p.Name, "nnyc-" + request, StringComparison.Ordinal)).ToArray();
            if (matching.Length > 1)
            {
                Finish("检测到重复请求，请重新生成配对邀请。", retryable: true);
                return;
            }
            current = matching.Length == 1 ? matching[0] : null;
            allow.Enabled = deny.Enabled = current != null;
            status.Text = current != null ? $"收到来自 {current.Address} 的配对请求。确认后点「允许」。"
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
            Finish("配对邀请已过期。", retryable: true);
            return;
        }
        deciding = true;
        poll.Stop();
        clock.Stop();
        remaining.Text = "正在提交决定…";
        allow.Enabled = deny.Enabled = false;
        try
        {
            var approved = await api.DecideAsync(current.Id, accept ? pin : null, close.Token);
            if (close.IsCancellationRequested) return;
            if (!approved)
                Finish("Sunshine 未能处理配对请求。请重新生成配对邀请。", retryable: true);
            else if (accept)
                Finish("配对已获准，请在控制端查看结果。", result: DialogResult.OK);
            else
                Finish("已拒绝配对。");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (!close.IsCancellationRequested) Finish("配对请求未完成。请检查平板连接或使用手动配对。");
        }
    }

    private void Finish(string message, bool retryable = false, DialogResult? result = null)
    {
        poll.Stop();
        clock.Stop();
        copy.Visible = false;
        renew.Visible = retryable;
        remaining.Text = "";
        current = null;
        allow.Enabled = deny.Enabled = false;
        status.Text = message;
        var old = qr.Image;
        qr.Image = null;
        old?.Dispose();
        if (result is { } outcome) DialogResult = outcome;
        else {
            AcceptButton = retryable ? renew : done;
            ActiveControl = retryable ? renew : done;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            poll.Dispose();
            clock.Dispose();
            qr.Image?.Dispose();
            close.Cancel();
            close.Dispose();
        }
        base.Dispose(disposing);
    }
}
