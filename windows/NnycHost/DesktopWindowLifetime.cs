using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace NnycHost;

internal static class DesktopWindowLifetime
{
    private const int ShowWindowNormal = 1;

    // How long a duplicate launch waits for the running instance to confirm that its window is back on screen.
    internal static readonly TimeSpan RestoreTimeout = TimeSpan.FromSeconds(2);

    // The running instance kept its window off screen, so this process has nothing to show and no way to fix it.
    internal const int RestoreFailedExitCode = 3;

    internal static int Run(string mode, Func<Form> create) =>
        Lifetime(mode, create, Application.Run) ? 0 : RestoreFailedExitCode;

    // False when another instance owns the window and could not put it back on screen.
    internal static bool ShowDialog(string mode, IWin32Window? owner, Func<Form> create) =>
        Lifetime(mode, create, window => window.ShowDialog(owner));

    // True when this process owns the window, or the running instance confirmed it is back on screen.
    private static bool Lifetime(string mode, Func<Form> create, Action<Form> show)
    {
        using var identity = WindowsIdentity.GetCurrent();
        string scope = $@"Local\nnyc-{mode}-{identity.User?.Value}";
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, scope + "-activate");
        using var restored = new EventWaitHandle(false, EventResetMode.AutoReset, scope + "-restored");
        using var mutex = new Mutex(false, scope + "-instance");
        if (!TryOwn(mutex))
        {
            activate.Set();
            // The running instance confirms only after its window is really on screen. A missing confirmation
            // means it holds an invisible window or is an older build, so the caller must report the failure.
            return restored.WaitOne(RestoreTimeout);
        }

        try
        {
            using Form window = create();
            RegisteredWaitHandle? registration = null;
            window.Shown += (_, _) => registration = ThreadPool.RegisterWaitForSingleObject(
                activate, (_, _) =>
                {
                    try
                    {
                        window.BeginInvoke(() =>
                        {
                            try { if (RestoreAndActivate(window)) restored.Set(); }
                            catch (ObjectDisposedException) { }
                        });
                    }
                    catch (InvalidOperationException) { }
                }, null, Timeout.Infinite, executeOnlyOnce: false);
            try { show(window); }
            finally { registration?.Unregister(null); }
        }
        finally { mutex.ReleaseMutex(); }
        return true;
    }

    private static bool TryOwn(Mutex mutex)
    {
        try { return mutex.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

    internal static void BringBack(Form window) => RestoreAndActivate(window);

    // Reveals the window and its visible owner chain, activates the innermost one, and reports whether the
    // target really is on screen. WinForms' Visible flag stays true for a handle that the launching process
    // created hidden, so only the native visibility of the handle can confirm a usable restore.
    private static bool RestoreAndActivate(Form window)
    {
        if (window.IsDisposed) return false;
        var chain = new List<Form> { window };
        while (chain[^1].OwnedForms.LastOrDefault(child => child.Visible) is { } child)
            chain.Add(child);
        // Reveal the owner chain first: a hidden owner keeps its owned windows off screen too.
        foreach (Form form in chain) Reveal(form);
        Form target = chain[^1];
        if (target.IsDisposed || !target.IsHandleCreated) return false;
        target.Activate();
        SetForegroundWindow(target.Handle);
        return IsWindowVisible(target.Handle);
    }

    private static void Reveal(Form form)
    {
        if (form.IsDisposed) return;
        if (!form.Visible) form.Show();
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        // Repair a handle the launching process created hidden; a hidden background launch stays hidden
        // because this runs only for an explicit BringBack.
        if (form.IsHandleCreated && !IsWindowVisible(form.Handle)) ShowWindow(form.Handle, ShowWindowNormal);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    internal static void RememberPlacement(Form window, string name)
    {
        const string key = @"HKEY_CURRENT_USER\Software\nnyc\Windows";
        try
        {
            if (Registry.GetValue(key, name, null) is string saved)
            {
                string[] parts = saved.Split(',');
                if (parts.Length == 4 && int.TryParse(parts[0], out int x) && int.TryParse(parts[1], out int y) &&
                    int.TryParse(parts[2], out int width) && int.TryParse(parts[3], out int height) &&
                    width is > 0 and <= 32768 && height is > 0 and <= 32768 &&
                    x is >= -32768 and <= 32768 && y is >= -32768 and <= 32768)
                {
                    var bounds = new Rectangle(x, y, width, height);
                    window.StartPosition = FormStartPosition.Manual;
                    window.Location = Screen.FromRectangle(bounds).WorkingArea.Location;
                    window.Load += (_, _) => window.Bounds =
                        Fit(bounds, Screen.FromRectangle(bounds).WorkingArea, window.MinimumSize);
                }
            }
        }
        catch (Exception e) when (IsPreferenceError(e)) { }

        window.FormClosed += (_, _) =>
        {
            Rectangle bounds = window.WindowState == FormWindowState.Normal ? window.Bounds : window.RestoreBounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            try { Registry.SetValue(key, name, string.Create(CultureInfo.InvariantCulture, $"{bounds.X},{bounds.Y},{bounds.Width},{bounds.Height}")); }
            catch (Exception e) when (IsPreferenceError(e)) { }
        };
    }

    internal static Rectangle Fit(Rectangle bounds, Rectangle workArea, Size minimum)
    {
        int width = Math.Min(Math.Max(bounds.Width, minimum.Width), workArea.Width);
        int height = Math.Min(Math.Max(bounds.Height, minimum.Height), workArea.Height);
        return new Rectangle(Math.Clamp(bounds.X, workArea.Left, workArea.Right - width),
            Math.Clamp(bounds.Y, workArea.Top, workArea.Bottom - height), width, height);
    }

    private static bool IsPreferenceError(Exception e) =>
        e is UnauthorizedAccessException or System.Security.SecurityException or IOException;
}
