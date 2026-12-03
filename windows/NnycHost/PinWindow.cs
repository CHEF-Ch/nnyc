namespace NnycHost;

internal sealed class PinWindow : Form
{
    private readonly SunshinePairingApi api;
    private readonly ComboBox devices = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox pin = new() { Dock = DockStyle.Fill, MaxLength = 4, AccessibleName = "四位 PIN", UseSystemPasswordChar = true };
    private readonly Button confirm = new() { Text = "确认配对", AutoSize = true, Enabled = false };
    private readonly Button refresh = new() { Text = "刷新请求", AutoSize = true };
    private readonly Label status = new() { Dock = DockStyle.Fill, AutoSize = true };
    private readonly CancellationTokenSource lifetime = new();
    private bool busy;

    private sealed record Choice(PendingPairing Request)
    {
        public override string ToString() => $"{Request.Name}  ·  {Request.Address}";
    }

    internal PinWindow(SunshinePairingApi api)
    {
        this.api = api;
        Text = "nnyc · 输入控制端 PIN";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 11);
        ClientSize = new Size(460, 316);
        MinimumSize = SizeFromClientSize(new Size(430, 300));
        StartPosition = FormStartPosition.CenterParent;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 6 };
        foreach (int h in new[] { 32, 42, 32, 42, 50 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Text = "待配对设备", Dock = DockStyle.Fill }, 0, 0);
        layout.Controls.Add(devices, 0, 1);
        layout.Controls.Add(new Label { Text = "控制端屏幕上的四位数字", Dock = DockStyle.Fill }, 0, 2);
        layout.Controls.Add(pin, 0, 3);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
        actions.Controls.AddRange([confirm, refresh]);
        layout.Controls.Add(actions, 0, 4);
        layout.Controls.Add(status, 0, 5);
        Controls.Add(layout);
        WindowActions.StyleButtons(this, confirm);
        AcceptButton = confirm;
        devices.AccessibleName = "待配对设备";
        status.AccessibleRole = AccessibleRole.StatusBar;
        pin.TextChanged += (_, _) => UpdateButton();
        devices.SelectedIndexChanged += (_, _) => { pin.Clear(); UpdateButton(); };
        refresh.Click += async (_, _) => await RunAsync(false);
        confirm.Click += async (_, _) => await RunAsync(true);
        Shown += async (_, _) => await RunAsync(false);
        FormClosed += (_, _) => lifetime.Cancel();
    }

    private void UpdateButton() => confirm.Enabled = !busy && devices.SelectedItem is Choice
        && pin.Text.Length == 4 && pin.Text.All(char.IsAsciiDigit);

    private async Task RunAsync(bool submit)
    {
        if (busy) return;
        var choice = devices.SelectedItem as Choice;
        string digits = pin.Text;
        busy = true;
        devices.Enabled = pin.Enabled = refresh.Enabled = confirm.Enabled = false;
        try
        {
            var requests = await api.ReadPendingAsync(lifetime.Token);
            if (IsDisposed) return;
            if (submit && choice != null && requests.Count(p => p == choice.Request) == 1)
            {
                bool accepted = await api.DecideAsync(choice.Request.Id, digits, lifetime.Token, choice.Request.Name);
                if (IsDisposed) return;
                pin.Clear();
                if (accepted) { DialogResult = DialogResult.OK; return; }
                status.Text = "确认未成功。请核对控制端 PIN，必要时重新发起配对。";
            }
            else status.Text = submit ? "请求已变更，请重新核对设备。"
                : requests.Length == 0 ? "请在控制端发起配对，然后点「刷新请求」。" : "核对设备名称和来源地址后输入 PIN。";
            devices.Items.Clear();
            devices.Items.AddRange(requests.Select(p => new Choice(p)).ToArray());
            if (devices.Items.Count == 1) devices.SelectedIndex = 0;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (!IsDisposed) status.Text = "无法确认请求，请检查 Sunshine 服务和本机登录后重试。";
        }
        finally
        {
            busy = false;
            if (!IsDisposed) { devices.Enabled = pin.Enabled = refresh.Enabled = true; UpdateButton(); }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) { lifetime.Cancel(); lifetime.Dispose(); }
        base.Dispose(disposing);
    }
}
