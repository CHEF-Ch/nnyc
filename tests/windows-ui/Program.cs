using System.Net;
using NnycHost;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        HostFeatureTests.RunAsync().GetAwaiter().GetResult();
        DeviceToolsTests.RunAsync().GetAwaiter().GetResult();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            Console.WriteLine(PrivacyCurtain.VerifyCaptureExclusion()
                ? "PASS Windows accepted capture exclusion for the privacy window."
                : "SKIP physical privacy preview: Windows rejected capture exclusion in this desktop.");
        string sample = HostCode.Pairing(IPAddress.IPv6Loopback, "1234", new string('a', 24), new string('b', 64), 2000000000);
        using var input = new MemoryStream(HostCode.Render(sample, 1));
        using var modules = new Bitmap(input);
        foreach (int width in new[] { 251, 397, 566 }) {
            using var view = new QrPicture { Width = width, Height = width + 25, Image = modules };
            using var rendered = new Bitmap(view.Width, view.Height);
            view.DrawToBitmap(rendered, view.ClientRectangle);
            int scale = width / modules.Width;
            int left = (width - modules.Width * scale) / 2;
            int top = (view.Height - modules.Height * scale) / 2;
            for (int x = 0; x < rendered.Width; x++) {
                for (int y = 0; y < rendered.Height; y++) {
                    int expected = Color.White.ToArgb();
                    if (x >= left && x < left + modules.Width * scale && y >= top && y < top + modules.Height * scale)
                        expected = modules.GetPixel((x - left) / scale, (y - top) / scale).ToArgb();
                    if (rendered.GetPixel(x, y).ToArgb() != expected)
                        throw new Exception($"Unexpected QR pixel at {x},{y} on {width}px rendering");
                }
            }
            view.Image = null;
        }
        using var api = new SunshinePairingApi(new NetworkCredential("fixture", "fixture"), new string('a', 64));
        using var pin = new PinWindow((_, _) => Task.FromResult<SunshinePairingApi?>(api));
        if (pin.AcceptButton == null) throw new Exception("No keyboard action for PIN submission");
        using var controller = new ControllerWindow("unused");
        if (controller.AcceptButton == null) throw new Exception("No keyboard action for the desktop");
        using var host = new HostWindow();
        if (host.AcceptButton is not Button scan || scan.Enabled)
            throw new Exception("QR pairing must wait until the host readiness check completes");
        using var setup = new SetupWindow();
        using var role = new RoleWindow();
        using var login = new LoginWindow();
        using var pairing = new PairingWindow(IPAddress.IPv6Loopback, api);
        foreach (Form window in new Form[] { controller, host, setup, role, pin, login, pairing })
        {
            window.ShowInTaskbar = false;
            window.Opacity = 0;
            window.Show();
            window.Size = window.MinimumSize;
            window.PerformLayout();
            var layout = window.Controls.OfType<TableLayoutPanel>().Single();
            var status = layout.Controls.OfType<StatusLabel>().Single();
            const string message = "无法完成操作。请核对控制端地址 2001:db8:abcd:1234:5678:9abc:def0:1234 和本机服务状态，然后重试。";
            status.Text = message + message;
            layout.PerformLayout();
            if (status.Height <= status.Font.Height || status.Right > layout.ClientSize.Width - layout.Padding.Right
                || status.Bottom > layout.ClientSize.Height - layout.Padding.Bottom)
                throw new Exception($"Long status clips in {window.GetType().Name}: {status.Bounds}, preferred {status.PreferredSize}, max {status.MaximumSize}, font {status.Font.Size}, DPI {window.DeviceDpi}, table {layout.ClientSize}, rows {string.Join(",", layout.GetRowHeights())}, columns {string.Join(",", layout.GetColumnWidths())}");
            if (window.BackColor.A != 255 || window.ForeColor.A != 255)
                throw new Exception($"Theme must use opaque colors in {window.GetType().Name}");
            window.Hide();
        }
        var screen = new Rectangle(-1280, 0, 1280, 720);
        var recovered = DesktopWindowLifetime.Fit(new Rectangle(5000, -200, 640, 480), screen, new Size(500, 300));
        if (recovered != new Rectangle(-640, 0, 640, 480))
            throw new Exception($"Off-screen window was not recovered: {recovered}");
        for (int i = 0; i < 20; i++) {
            using var invite = new PairingWindow(IPAddress.Loopback, api);
            invite.Dispose();
        }
        VerifyPinWindowOpensWhileConnecting();
        VerifyDuplicateLaunchRestoresWindow();
        Console.WriteLine($"PASS at {host.DeviceDpi} DPI: QR pixels, Enter actions, pairing readiness, long status layout, opaque theme, window placement, duplicate launch and invitation disposal.");
    }

    private static void VerifyPinWindowOpensWhileConnecting()
    {
        var waiting = new TaskCompletionSource<SunshinePairingApi?>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool opening = false;
        using var pin = new PinWindow((owner, cancellation) =>
        {
            opening = owner is PinWindow { Visible: true };
            return waiting.Task.WaitAsync(cancellation);
        })
        {
            ShowInTaskbar = false,
            Opacity = 0
        };
        bool displaysProgress = false;
        pin.Shown += (_, _) =>
        {
            var status = pin.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<StatusLabel>().Single();
            displaysProgress = status.Text == HostText.Get("ConnectingLocalSunshine")
                && pin.AcceptButton is Button { Enabled: false };
            pin.Close();
        };
        pin.ShowDialog();
        if (!opening || !displaysProgress)
            throw new Exception("PIN window did not show progress while the Sunshine request was pending");
    }

    private static void VerifyDuplicateLaunchRestoresWindow()
    {
        string mode = $"ui-test-{Guid.NewGuid():N}";
        TimeSpan timeout = TimeSpan.FromSeconds(5);
        var ready = new TaskCompletionSource<Form>(TaskCreationOptions.RunContinuationsAsynchronously);
        var restored = new[]
        {
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        int restores = 0;
        var thread = new Thread(() =>
        {
            try
            {
                DesktopWindowLifetime.Run(mode, () =>
                {
                    var window = new Form { Opacity = 0, ShowInTaskbar = false };
                    window.Shown += (_, _) =>
                    {
                        window.WindowState = FormWindowState.Minimized;
                        window.Resize += (_, _) =>
                        {
                            if (window.WindowState != FormWindowState.Normal) return;
                            int index = Interlocked.Increment(ref restores) - 1;
                            if (index < restored.Length) restored[index].TrySetResult();
                        };
                        ready.SetResult(window);
                    };
                    return window;
                });
            }
            catch (Exception e) { ready.TrySetException(e); foreach (var signal in restored) signal.TrySetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Form original = ready.Task.WaitAsync(timeout).GetAwaiter().GetResult();
        try
        {
            DesktopWindowLifetime.Run(mode, () => throw new Exception("A duplicate launch opened a second window"));
            restored[0].Task.WaitAsync(timeout).GetAwaiter().GetResult();
            Minimized(original).WaitAsync(timeout).GetAwaiter().GetResult();
            DesktopWindowLifetime.ShowDialog(mode, null,
                () => throw new Exception("A duplicate modal host opened a second window"));
            restored[1].Task.WaitAsync(timeout).GetAwaiter().GetResult();
        }
        finally { original.BeginInvoke(original.Close); }
        if (!thread.Join(timeout)) throw new Exception("The primary window did not exit");
    }

    private static Task Minimized(Form window)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.BeginInvoke(() =>
        {
            window.WindowState = FormWindowState.Minimized;
            done.TrySetResult();
        });
        return done.Task;
    }
}
