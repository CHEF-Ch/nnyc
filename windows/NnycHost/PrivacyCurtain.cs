using System.Runtime.InteropServices;

namespace NnycHost;

internal sealed class PrivacyCurtain(PrivacyScreensavers screensavers) : IDisposable
{
    private const uint ExcludeFromCapture = 0x11;
    private readonly List<CurtainWindow> windows = [];
    private readonly SemaphoreSlim operations = new(1);
    private int revision;
    private DateTimeOffset expires;
    private bool preview;
    private bool streamLease;
    private string? controller;
    private bool lockOnDisconnect;
    private bool lockPending;
    private DateTimeOffset retryLockAfter;
    private Bitmap? picture;
    private PrivacyCursor? cursor;
    private static readonly TimeSpan StreamTimeout = TimeSpan.FromSeconds(60);

    internal bool CanObserveLock { get; set; }

    internal bool InUse => streamLease || windows.Count != 0;

    internal async Task<string> DispatchAsync(string operation, string? session, CancellationToken token)
    {
        await operations.WaitAsync(token);
        try { return await ApplyOperationAsync(operation, session, token); }
        finally { operations.Release(); }
    }

    private async Task<string> ApplyOperationAsync(string operation, string? session, CancellationToken token)
    {
        CheckLease();
        if (controller != null && controller != session && operation is not ("status" or "privacy-refresh"))
            throw new InvalidOperationException(HostText.Get("PrivacyControlledElsewhere"));
        switch (operation)
        {
            case "privacy-on":
            case "privacy-on-lock":
                bool willLock = operation == "privacy-on-lock";
                if (willLock && (!CanObserveLock || !Guid.TryParse(session, out _)))
                    throw new InvalidOperationException(HostText.Get("LockUnavailableTurnOffOption"));
                if (lockPending) throw new InvalidOperationException(HostText.Get("WindowsLockPending"));
                if (windows.Count == 0) StartCover(await ReadPictureAsync(token));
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
                if (windows.Count != 0) ReplacePicture(await ReadPictureAsync(token));
                break;
            case "privacy-test":
                if (windows.Count == 0)
                {
                    StartCover(await ReadPictureAsync(token));
                    preview = true;
                    expires = DateTimeOffset.UtcNow.AddSeconds(20);
                }
                break;
            case "privacy-keep":
                if (windows.Count == 0) throw new InvalidOperationException(HostText.Get("PrivacyPreviewExpired"));
                preview = false;
                streamLease = false;
                expires = DateTimeOffset.UtcNow.AddMinutes(15);
                break;
            case "privacy-off":
                if (lockPending) throw new InvalidOperationException(HostText.Get("WindowsLockPending"));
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
                    throw new InvalidOperationException(HostText.Get("PrivacyInactiveForSession"));
                if (!CanObserveLock) throw new InvalidOperationException(HostText.Get("WindowsLockUnavailable"));
                lockOnDisconnect = operation == "privacy-lock-on";
                break;
        }
        return windows.Count == 0 ? "off" : preview ? "trial" : "on";
    }

    private async Task<Bitmap?> ReadPictureAsync(CancellationToken token)
    {
        int currentRevision = revision;
        Bitmap? next = await Task.Run(screensavers.LoadSelected, token);
        if (!token.IsCancellationRequested && currentRevision == revision) return next;
        next?.Dispose();
        token.ThrowIfCancellationRequested();
        throw new InvalidOperationException(HostText.Get("PrivacyStateChanged"));
    }

    private void StartCover(Bitmap? image)
    {
        picture = image;
        try
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                throw new InvalidOperationException(HostText.Get("PrivacyWindowsVersion"));
            foreach (Screen screen in Screen.AllScreens)
            {
                var curtain = new CurtainWindow(screen.Bounds);
                windows.Add(curtain);
                curtain.SetPicture(picture);
                curtain.ShowCover();
            }
            if (windows.Count == 0) throw new InvalidOperationException(HostText.Get("NoDisplayOutput"));
            cursor = PrivacyCursor.TryHide(windows.Select(window => window.Handle).ToArray());
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void ReplacePicture(Bitmap? next)
    {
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
        revision++;
        cursor?.Dispose();
        cursor = null;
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
                throw new InvalidOperationException(HostText.Get("CaptureExclusionFailed"));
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
