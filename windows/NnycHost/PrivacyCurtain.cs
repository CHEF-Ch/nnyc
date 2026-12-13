using System.Runtime.InteropServices;

namespace NnycHost;

internal sealed class PrivacyCurtain(PrivacyScreensavers screensavers,
    TimeProvider? timeProvider = null, Func<Rectangle[]>? virtualDisplays = null) : IDisposable
{
    private const uint ExcludeFromCapture = 0x11;
    private readonly List<CurtainWindow> windows = [];
    private readonly SemaphoreSlim operations = new(1);
    private int revision;
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private long renewedAt;
    private TimeSpan lifetime;

    private void Extend(TimeSpan duration)
    {
        renewedAt = clock.GetTimestamp();
        lifetime = duration;
    }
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
                Extend(StreamTimeout);
                break;
            case "privacy-renew":
                if (windows.Count == 0 || !streamLease || lockPending) return "off";
                Extend(StreamTimeout);
                break;
            case "privacy-refresh":
                if (windows.Count != 0) ReplacePicture(await ReadPictureAsync(token));
                break;
            case "privacy-test":
                if (windows.Count == 0)
                {
                    StartCover(await ReadPictureAsync(token));
                    preview = true;
                    Extend(TimeSpan.FromSeconds(20));
                }
                break;
            case "privacy-keep":
                if (windows.Count == 0) throw new InvalidOperationException(HostText.Get("PrivacyPreviewExpired"));
                preview = false;
                streamLease = false;
                Extend(TimeSpan.FromMinutes(15));
                break;
            case "privacy-off":
                if (lockPending) throw new InvalidOperationException(HostText.Get("WindowsLockPending"));
                Dispose();
                break;
            case "privacy-end":
                if (streamLease)
                {
                    Extend(TimeSpan.Zero);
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
            RebuildCovers(Displays());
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

    private Rectangle[] Displays() => virtualDisplays?.Invoke() ??
        Screen.AllScreens.Select(screen => screen.Bounds).Distinct().ToArray();

    private void RebuildCovers(Rectangle[] displays)
    {
        if (displays.Length == 0) throw new InvalidOperationException(HostText.Get("NoDisplayOutput"));
        // Establish capture exclusion on every replacement before retiring the old covers.
        var replacements = new List<CurtainWindow>();
        try
        {
            foreach (Rectangle bounds in displays)
            {
                var curtain = new CurtainWindow(bounds);
                replacements.Add(curtain);
                curtain.SetPicture(picture);
                curtain.ShowCover();
            }
        }
        catch
        {
            foreach (var curtain in replacements) curtain.Dispose();
            throw;
        }
        cursor?.Dispose();
        foreach (var window in windows) window.Dispose();
        windows.Clear();
        windows.AddRange(replacements);
        // Virtual displays are isolated from the user's desktop and cursor.
        if (virtualDisplays == null)
            cursor = PrivacyCursor.TryHide(windows.Select(window => window.Handle).ToArray());
    }

    internal void CheckLease()
    {
        if (windows.Count == 0 || lockPending) return;
        if (clock.GetElapsedTime(renewedAt) >= lifetime)
        {
            EndLease();
            return;
        }
        var current = Displays();
        if (current.Length == 0) return; // Windows is switching outputs.
        if (windows.Count == current.Length && windows.All(window =>
            current.Contains(window.Bounds) && window.EnsureVisible())) return;
        try { RebuildCovers(current); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Keep the existing protection and retry on the next tick.
            System.Diagnostics.Trace.WriteLine(e.Message);
        }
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

        internal bool EnsureVisible()
        {
            if (IsDisposed || !IsHandleCreated || !IsWindowVisible(Handle) || WindowState != FormWindowState.Normal)
                return false;
            if (!GetWindowDisplayAffinity(Handle, out uint affinity) || affinity != ExcludeFromCapture)
                return false;
            // Another topmost window can move ahead of us without changing TopMost.
            const uint noMoveSizeOrActivation = 0x0002 | 0x0001 | 0x0010;
            return SetWindowPos(Handle, -1, 0, 0, 0, 0, noMoveSizeOrActivation);
        }

        internal bool ApplyCaptureExclusion() =>
            SetLayeredWindowAttributes(Handle, 0, 255, 2) &&
            SetWindowDisplayAffinity(Handle, ExcludeFromCapture) &&
            GetWindowDisplayAffinity(Handle, out uint affinity) && affinity == ExcludeFromCapture;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint handle, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint handle);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte alpha, uint flags);
}
