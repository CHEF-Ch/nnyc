using System.Runtime.InteropServices;

namespace NnycHost;

internal sealed class PrivacyCurtain(Form owner, PrivacyScreensavers screensavers) : IDisposable
{
    internal const int HotkeyId = 862;
    private const uint ExcludeFromCapture = 0x11;
    private const uint NoRepeat = 0x4000, AltCtrl = 0x0003, Shift = 0x0004;
    private static readonly (uint Modifiers, Keys Key, string Name)[] RecoveryKeys =
    [
        (AltCtrl, Keys.P, "Ctrl + Alt + P"),
        (AltCtrl | Shift, Keys.P, "Ctrl + Alt + Shift + P"),
        (AltCtrl | Shift, Keys.F9, "Ctrl + Alt + Shift + F9")
    ];
    private readonly List<CurtainWindow> windows = [];
    private DateTimeOffset expires;
    private bool preview;
    private bool streamLease;
    private Bitmap? picture;
    private static readonly TimeSpan StreamTimeout = TimeSpan.FromSeconds(60);

    internal string Dispatch(string operation)
    {
        CheckLease();
        switch (operation)
        {
            case "privacy-on":
                if (windows.Count == 0) StartCover();
                preview = false;
                streamLease = true;
                expires = DateTimeOffset.UtcNow.Add(StreamTimeout);
                break;
            case "privacy-renew":
                if (windows.Count != 0 && streamLease) expires = DateTimeOffset.UtcNow.Add(StreamTimeout);
                break;
            case "privacy-refresh":
                if (windows.Count != 0) ReloadPicture();
                break;
            case "privacy-test":
                if (windows.Count == 0)
                {
                    StartCover();
                    preview = true;
                    expires = DateTimeOffset.UtcNow.AddSeconds(20);
                }
                break;
            case "privacy-keep":
                if (windows.Count == 0) throw new InvalidOperationException("预览已结束，请重新开始。");
                preview = false;
                streamLease = false;
                expires = DateTimeOffset.UtcNow.AddMinutes(15);
                break;
            case "privacy-off":
                Dispose();
                break;
        }
        return windows.Count == 0 ? "off" : preview ? "trial" : "on";
    }

    private void StartCover()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            throw new InvalidOperationException("隐私屏保需要 Windows 10 2004 或更新版本。");
        string recovery = RegisterRecoveryKey();
        try
        {
            picture = screensavers.LoadSelected();
            foreach (Screen screen in Screen.AllScreens)
            {
                var curtain = new CurtainWindow(screen.Bounds, recovery);
                windows.Add(curtain);
                curtain.SetPicture(picture);
                curtain.ShowCover();
            }
            if (windows.Count == 0) throw new InvalidOperationException("没有可用的显示输出。");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private string RegisterRecoveryKey()
    {
        foreach (var (modifiers, key, name) in RecoveryKeys)
            if (RegisterHotKey(owner.Handle, HotkeyId, modifiers | NoRepeat, (uint)key))
                return name;
        throw new InvalidOperationException("本机屏保恢复快捷键都被占用，无法开启屏保。");
    }

    private void ReloadPicture()
    {
        Bitmap? next = screensavers.LoadSelected();
        foreach (CurtainWindow window in windows) window.SetPicture(next);
        picture?.Dispose();
        picture = next;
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
        using var fixture = new CurtainWindow(new Rectangle(-10000, -10000, 64, 64), "");
        return fixture.ApplyCaptureExclusion();
    }

    public void Dispose()
    {
        if (owner.IsHandleCreated) UnregisterHotKey(owner.Handle, HotkeyId);
        foreach (CurtainWindow window in windows) window.Dispose();
        windows.Clear();
        picture?.Dispose();
        picture = null;
        streamLease = preview = false;
    }

    private sealed class CurtainWindow : Form
    {
        private readonly Label hint;

        internal CurtainWindow(Rectangle bounds, string recovery)
        {
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = PrivacyScreensavers.Background;
            BackgroundImageLayout = ImageLayout.Zoom;
            Bounds = bounds;
            hint = new Label
            {
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
                Text = $"{PrivacyScreensavers.DefaultTitle}\r\n按 {recovery} 恢复显示", ForeColor = Color.White,
                Font = new Font("Segoe UI", 20)
            };
            Controls.Add(hint);
        }

        internal void SetPicture(Image? picture)
        {
            BackgroundImage = picture;
            hint.Dock = picture == null ? DockStyle.Fill : DockStyle.Bottom;
            if (picture != null) hint.Height = 74;
            hint.BackColor = BackColor;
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
                throw new InvalidOperationException("当前显示环境无法从捕获中排除屏保，已恢复本机画面。");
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
