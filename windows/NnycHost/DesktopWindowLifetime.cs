using System.Globalization;
using System.Security.Principal;
using Microsoft.Win32;

namespace NnycHost;

internal static class DesktopWindowLifetime
{
    internal static int Run(string mode, Func<Form> create) =>
        Lifetime(mode, create, Application.Run);

    internal static void ShowDialog(string mode, IWin32Window? owner, Func<Form> create) =>
        Lifetime(mode, create, window => window.ShowDialog(owner));

    private static int Lifetime(string mode, Func<Form> create, Action<Form> show)
    {
        using var identity = WindowsIdentity.GetCurrent();
        string scope = $@"Local\nnyc-{mode}-{identity.User?.Value}";
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, scope + "-activate");
        using var mutex = new Mutex(false, scope + "-instance");
        if (!TryOwn(mutex))
        {
            activate.Set();
            return 0;
        }

        try
        {
            using Form window = create();
            RegisteredWaitHandle? registration = null;
            window.Shown += (_, _) => registration = ThreadPool.RegisterWaitForSingleObject(
                activate, (_, _) =>
                {
                    try { window.BeginInvoke(() => BringBack(window)); }
                    catch (InvalidOperationException) { }
                }, null, Timeout.Infinite, executeOnlyOnce: false);
            try { show(window); }
            finally { registration?.Unregister(null); }
        }
        finally { mutex.ReleaseMutex(); }
        return 0;
    }

    private static bool TryOwn(Mutex mutex)
    {
        try { return mutex.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

    internal static void BringBack(Form window)
    {
        if (window.IsDisposed) return;
        if (!window.Visible) window.Show();
        Form target = window;
        while (target.OwnedForms.LastOrDefault(child => child.Visible) is { } child)
            target = child;
        if (target.WindowState == FormWindowState.Minimized) target.WindowState = FormWindowState.Normal;
        target.Activate();
    }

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
