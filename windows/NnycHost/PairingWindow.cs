using System.Globalization;
using System.Net;
using System.Security.Cryptography;

namespace NnycHost;

internal sealed class PairingWindow : Form
{
    private readonly SunshinePairingApi api;
    private readonly string scanPrompt;
    private readonly string request;
    private readonly string pin;
    private readonly DateTimeOffset expires;
    private readonly EasyTierPairingInvitation? easyTier;
    private readonly CancellationTokenSource close = new();
    private readonly System.Windows.Forms.Timer poll = new() { Interval = 1000 };
    private readonly StatusLabel status = new() { Text = HostText.Get("PairingScanPrompt") };
    private readonly Button allow = new() { Text = HostText.Get("Allow"), Enabled = false, AutoSize = true };
    private readonly Button deny = new() { Text = HostText.Get("Deny"), Enabled = false, AutoSize = true };
    private readonly Button copy = new() { Text = HostText.Get("CopyInvitation"), AutoSize = true };
    private readonly Button renew = new() { Text = HostText.Get("Regenerate"), Visible = false, AutoSize = true, DialogResult = DialogResult.Retry };
    private readonly Button done = new() { Text = HostText.Get("Close"), AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly Label remaining = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AccessibleName = HostText.Get("InvitationTimeRemaining") };
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 250 };
    private readonly PictureBox qr = new QrPicture() { Dock = DockStyle.Fill, BackColor = Color.White, SizeMode = PictureBoxSizeMode.Zoom };
    private PendingPairing? current;
    private bool deciding;

    public PairingWindow(IPAddress address, SunshinePairingApi api, IPAddress? backup = null)
        : this(api, address, backup, null)
    {
    }

    internal PairingWindow(SunshinePairingApi api, EasyTierPairingInvitation invitation)
        : this(api, null, null, invitation)
    {
    }

    private PairingWindow(SunshinePairingApi api, IPAddress? address, IPAddress? backup, EasyTierPairingInvitation? invitation)
    {
        this.api = api;
        easyTier = invitation;
        request = invitation?.Request ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        pin = invitation?.Pin ?? RandomNumberGenerator.GetInt32(10000).ToString("D4", CultureInfo.InvariantCulture);
        expires = invitation?.Expires ?? DateTimeOffset.UtcNow.AddMinutes(2);
        scanPrompt = invitation == null
            ? HostText.Get(backup == null ? "PairingScanPrompt" : "PairingScanEasyTierPrompt")
            : "允许后，此设备将获得一年的跨网连接授权。请核对设备。";
        status.Text = scanPrompt;
        Text = HostText.Get("ScanPairingTitle");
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
        string code = invitation?.Code
            ?? HostCode.Pairing(address!, pin, request, api.Fingerprint, expires.ToUnixTimeSeconds(), backup);
        copy.Click += (_, _) => {
            if (DateTimeOffset.UtcNow >= expires || qr.Image == null) return;
            try { Clipboard.SetText(code); copy.Text = HostText.Get("Copied"); }
            catch (System.Runtime.InteropServices.ExternalException) { status.Text = HostText.Get("ClipboardBusy"); }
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
            if (seconds == 0 && !deciding) { Finish(HostText.Get("InvitationExpired"), retryable: true); return; }
            remaining.Text = HostText.Format("InvitationCountdown", seconds / 60, seconds % 60);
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
            Finish(HostText.Get("InvitationExpired"), retryable: true);
            return;
        }
        try
        {
            var pending = await api.ReadPendingAsync(close.Token);
            if (close.IsCancellationRequested || IsDisposed || qr.Image == null || deciding) return;
            var matching = pending.Where(p => string.Equals(p.Name, "nnyc-" + request, StringComparison.Ordinal)).ToArray();
            if (matching.Length > 1)
            {
                Finish(HostText.Get("DuplicatePairing"), retryable: true);
                return;
            }
            string? member = easyTier == null ? null : ManagedNetwork.Current.Waiting(easyTier);
            current = matching.Length == 1 ? matching[0] : member == null ? null :
                new PendingPairing("", "nnyc-network", "已配对设备 " + member);
            allow.Enabled = deny.Enabled = current != null;
            status.Text = current != null ? HostText.Format("PairingRequestFrom", current.Address)
                : scanPrompt;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            if (!close.IsCancellationRequested) Finish(HostText.Get("PendingRequestsUnavailable"));
            return;
        }
        if (!close.IsCancellationRequested) poll.Start();
    }

    private async Task DecideAsync(bool accept)
    {
        if (deciding || current == null) return;
        if (DateTimeOffset.UtcNow >= expires)
        {
            Finish(HostText.Get("InvitationExpired"), retryable: true);
            return;
        }
        deciding = true;
        poll.Stop();
        clock.Stop();
        remaining.Text = HostText.Get("SubmittingDecision");
        allow.Enabled = deny.Enabled = false;
        try
        {
            var approved = easyTier != null && current.Id.Length==0 ||
                await api.DecideAsync(current.Id, accept ? pin : null, close.Token);
            if (close.IsCancellationRequested) return;
            if (!approved)
                Finish(HostText.Get("PairingDecisionFailed"), retryable: true);
            else if (accept)
            {
                easyTier?.MarkApproved();
                Finish(HostText.Get("PairingAllowed"), result: DialogResult.OK);
            }
            else
                Finish(HostText.Get("PairingDenied"));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (!close.IsCancellationRequested) Finish(HostText.Get("PairingRequestFailed"));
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
