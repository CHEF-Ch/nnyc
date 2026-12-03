using System.Runtime.InteropServices;

namespace NnycHost;

internal sealed class PrivacyCurtain(Form owner) : IDisposable
{
    internal const int HotkeyId = 862;
    private const uint ExcludeFromCapture = 0x11;
    private readonly List<CurtainWindow> windows = [];
    private DateTimeOffset expires;
    private bool preview;

    internal string Dispatch(string operation)
    {
        CheckLease();
        switch (operation)
        {
            case "privacy-test":
                if (windows.Count == 0) StartPreview();
                break;
            case "privacy-keep":
                if (windows.Count == 0) throw new InvalidOperationException("预览已结束，请重新开始。");
                preview = false;
                expires = DateTimeOffset.UtcNow.AddMinutes(15);
                break;
            case "privacy-off":
                Dispose();
                break;
        }
        return windows.Count == 0 ? "off" : preview ? "trial" : "on";
    }

    private void StartPreview()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            throw new InvalidOperationException("隐私屏保需要 Windows 10 2004 或更新版本。");
        if (!RegisterHotKey(owner.Handle, HotkeyId, 0x4003, (uint)Keys.P))
            throw new InvalidOperationException("无法注册本机恢复键 Ctrl+Alt+P，请先退出占用该快捷键的软件。");
        try
        {
            foreach (Screen screen in Screen.AllScreens)
            {
                var curtain = new CurtainWindow(screen.Bounds);
                windows.Add(curtain);
                curtain.ShowCover();
            }
            if (windows.Count == 0) throw new InvalidOperationException("没有可用的显示输出。");
            preview = true;
            expires = DateTimeOffset.UtcNow.AddSeconds(20);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void CheckLease()
    {
        if (windows.Count == 0) return;
        var current = Screen.AllScreens.Select(screen => screen.Bounds).ToHashSet();
        if (DateTimeOffset.UtcNow >= expires || windows.Count != current.Count ||
            windows.Any(window => !current.Contains(window.Bounds)))
            Dispose();
    }

    internal static bool VerifyCaptureExclusion()
    {
        using var fixture = new CurtainWindow(new Rectangle(-10000, -10000, 64, 64));
        return fixture.ApplyCaptureExclusion();
    }

    public void Dispose()
    {
        if (owner.IsHandleCreated) UnregisterHotKey(owner.Handle, HotkeyId);
        foreach (CurtainWindow window in windows) window.Dispose();
        windows.Clear();
    }

    private sealed class CurtainWindow : Form
    {
        internal CurtainWindow(Rectangle bounds)
        {
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(19, 31, 36);
            Bounds = bounds;
            Controls.Add(new Label
            {
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
                Text = "nnyc 隐私屏保\r\n按 Ctrl + Alt + P 恢复显示", ForeColor = Color.White,
                Font = new Font("Segoe UI", 20)
            });
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var styles = base.CreateParams;
                // Layered + transparent passes mouse input through to the desktop beneath the cover.
                styles.ExStyle |= 0x08000000 | 0x00080000 | 0x00000080 | 0x00000020;
                return styles;
            }
        }

        internal void ShowCover()
        {
            if (!ApplyCaptureExclusion())
                throw new InvalidOperationException("当前显示环境无法排除屏保的捕获，已取消预览。");
            Show();
        }

        internal bool ApplyCaptureExclusion() =>
            SetLayeredWindowAttributes(Handle, 0, 255, 2) &&
            SetWindowDisplayAffinity(Handle, ExcludeFromCapture) &&
            GetWindowDisplayAffinity(Handle, out uint affinity) && affinity == ExcludeFromCapture;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte alpha, uint flags);
}
