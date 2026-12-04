namespace NnycHost;

internal sealed class PinWindow : Form
{
    private readonly Func<IWin32Window, CancellationToken, Task<SunshinePairingApi?>> connect;
    private SunshinePairingApi? api;
    private readonly ComboBox devices = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox pin = new() { Dock = DockStyle.Fill, MaxLength = 4, AccessibleName = HostText.Get("FourDigitPin"), UseSystemPasswordChar = true };
    private readonly Button confirm = new() { Text = HostText.Get("ConfirmPairing"), AutoSize = true, Enabled = false };
    private readonly Button refresh = new() { Text = HostText.Get("RefreshRequests"), AutoSize = true };
    private readonly StatusLabel status = new() { Text = HostText.Get("ConnectingLocalSunshine") };
    private readonly CancellationTokenSource lifetime = new();
    private readonly System.Windows.Forms.Timer watch = new() { Interval = 1200 };
    private bool busy;

    private sealed record Choice(PendingPairing Request)
    {
        public override string ToString() => $"{Request.Name}  ·  {Request.Address}";
    }

    internal PinWindow(Func<IWin32Window, CancellationToken, Task<SunshinePairingApi?>> connect)
    {
        this.connect = connect;
        Text = HostText.Get("PinWindowTitle");
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 11);
        WindowSizing.UseLogicalClientSize(this, new Size(460, 316), new Size(430, 300));
        StartPosition = FormStartPosition.CenterParent;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 6 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < layout.RowCount; row++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = HostText.Get("PendingDevices"), AutoSize = true }, 0, 0);
        layout.Controls.Add(devices, 0, 1);
        layout.Controls.Add(new Label { Text = HostText.Get("PinInputHint"), AutoSize = true }, 0, 2);
        layout.Controls.Add(pin, 0, 3);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        actions.Controls.AddRange([confirm, refresh]);
        layout.Controls.Add(actions, 0, 4);
        layout.Controls.Add(status, 0, 5);
        Controls.Add(layout);
        WindowTheme.Apply(this, confirm);
        AcceptButton = confirm;
        devices.AccessibleName = HostText.Get("PendingDevices");
        pin.TextChanged += (_, _) => UpdateButton();
        devices.SelectedIndexChanged += (_, _) => { pin.Clear(); UpdateButton(); };
        refresh.Click += async (_, _) => await RunAsync(false);
        confirm.Click += async (_, _) => await RunAsync(true);
        Shown += async (_, _) => await RunAsync(false);
        watch.Tick += async (_, _) => await RunAsync(false);
        FormClosed += (_, _) => { watch.Stop(); lifetime.Cancel(); };
    }

    private void UpdateButton() => confirm.Enabled = !busy && devices.SelectedItem is Choice
        && pin.Text.Length == 4 && pin.Text.All(char.IsAsciiDigit);

    private async Task RunAsync(bool submit)
    {
        if (busy) return;
        watch.Stop();
        var choice = devices.SelectedItem as Choice;
        string digits = pin.Text;
        busy = true;
        devices.Enabled = pin.Enabled = refresh.Enabled = confirm.Enabled = false;
        try
        {
            if (api == null)
            {
                status.Text = HostText.Get("ConnectingLocalSunshine");
                api = await connect(this, lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                if (api == null)
                {
                    status.Text = HostText.Get("PairingLoginCancelled");
                    return;
                }
            }

            var requests = await api.ReadPendingAsync(lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            if (submit && choice != null && requests.Count(p => p == choice.Request) == 1)
            {
                bool accepted = await api.DecideAsync(choice.Request.Id, digits, lifetime.Token, choice.Request.Name);
                if (IsDisposed) return;
                pin.Clear();
                if (accepted) { DialogResult = DialogResult.OK; return; }
                status.Text = HostText.Get("PinRejected");
            }
            else status.Text = submit ? HostText.Get("PairingRequestChanged")
                : requests.Length == 0 ? HostText.Get("StartPairingFirst") : HostText.Get("VerifyDeviceForPin");
            devices.Items.Clear();
            devices.Items.AddRange(requests.Select(p => new Choice(p)).ToArray());
            if (devices.Items.Count == 1) devices.SelectedIndex = 0;
            else if (devices.Items.Count == 0) watch.Start();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (!lifetime.IsCancellationRequested) status.Text = HostText.Format("PairingFailedWithDetails", e.Message);
        }
        finally
        {
            busy = false;
            if (!IsDisposed) { devices.Enabled = pin.Enabled = refresh.Enabled = true; UpdateButton(); }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            watch.Dispose();
            lifetime.Cancel();
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
