using System.Runtime.InteropServices;

namespace NnycHost;

internal sealed class PrivacyCurtain(PrivacyScreensavers screensavers) : IDisposable
{
    private const uint ExcludeFromCapture = 0x11;
    private readonly List<CurtainWindow> windows = [];
    private DateTimeOffset expires;
    private bool preview;
    private bool streamLease;
    private string? controller;
    private bool lockOnDisconnect;
    private bool lockPending;
    private DateTimeOffset retryLockAfter;
    private Bitmap? picture;
    private static readonly TimeSpan StreamTimeout = TimeSpan.FromSeconds(60);

    internal bool CanObserveLock { get; set; }

    internal string Dispatch(string operation, string? session)
    {
        CheckLease();
        if (controller != null && controller != session && operation is not ("status" or "privacy-refresh"))
            throw new InvalidOperationException("隐私屏由另一个连接控制。");
        switch (operation)
        {
            case "privacy-on":
            case "privacy-on-lock":
                bool willLock = operation == "privacy-on-lock";
                if (willLock && (!CanObserveLock || !Guid.TryParse(session, out _)))
                    throw new InvalidOperationException("Windows 锁屏状态不可用，请关闭断开锁屏后重试。");
                if (lockPending) throw new InvalidOperationException("Windows 正在锁屏，请稍后重试。");
                if (windows.Count == 0) StartCover();
                preview = false;
                streamLease = true;
                controller = session;
                lockOnDisconnect = willLock;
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
                if (lockPending) throw new InvalidOperationException("Windows 正在锁屏，请稍后重试。");
                Dispose();
                break;
            case "privacy-end":
                if (streamLease)
                {
                    expires = DateTimeOffset.UtcNow;
                    EndLease();
                }
                break;
            case "privacy-lock-on":
            case "privacy-lock-off":
                if (!streamLease || controller == null || lockPending)
                    throw new InvalidOperationException("当前连接没有开启隐私屏。");
                if (!CanObserveLock) throw new InvalidOperationException("Windows 锁屏状态不可用。");
                lockOnDisconnect = operation == "privacy-lock-on";
                break;
        }
        return windows.Count == 0 ? "off" : preview ? "trial" : "on";
    }

    private void StartCover()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            throw new InvalidOperationException("隐私屏保需要 Windows 10 2004 或更新版本。");
        try
        {
            picture = screensavers.LoadSelected();
            foreach (Screen screen in Screen.AllScreens)
            {
                var curtain = new CurtainWindow(screen.Bounds);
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

    private void ReloadPicture()
    {
        Bitmap? next = screensavers.LoadSelected();
        foreach (CurtainWindow window in windows) window.SetPicture(next);
        picture?.Dispose();
        picture = next;
    }

    internal void CheckLease()
    {
        if (windows.Count == 0 || lockPending) return;
        var current = Screen.AllScreens.Select(screen => screen.Bounds).ToHashSet();
        if (DateTimeOffset.UtcNow >= expires || windows.Count != current.Count ||
            windows.Any(window => !current.Contains(window.Bounds)))
            EndLease();
    }

    private void EndLease()
    {
        if (!lockOnDisconnect)
        {
            Dispose();
            return;
        }
        if (lockPending || DateTimeOffset.UtcNow < retryLockAfter) return;
        if (LockWorkStation()) lockPending = true;
        else retryLockAfter = DateTimeOffset.UtcNow.AddSeconds(5);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    internal static bool VerifyCaptureExclusion()
    {
        using var fixture = new CurtainWindow(new Rectangle(-10000, -10000, 64, 64));
        return fixture.ApplyCaptureExclusion();
    }

    public void Dispose()
    {
        foreach (CurtainWindow window in windows) window.Dispose();
        windows.Clear();
        picture?.Dispose();
        picture = null;
        streamLease = preview = false;
        controller = null;
        lockOnDisconnect = lockPending = false;
        retryLockAfter = default;
    }

    private sealed class CurtainWindow : Form
    {
        internal CurtainWindow(Rectangle bounds)
        {
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = PrivacyScreensavers.Background;
            BackgroundImageLayout = ImageLayout.Zoom;
            Bounds = bounds;
        }

        internal void SetPicture(Image? picture) => BackgroundImage = picture;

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
